using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Settings = Kakinatsu.SkinnedMeshAdjuster.SkinnedMeshAdjuster;
using Object = UnityEngine.Object;

namespace Kakinatsu.SkinnedMeshAdjuster.Editor
{
    internal static class AdjusterOperations
    {
        internal static Settings[] AddMany(IEnumerable<GameObject> selection, out string reason)
        {
            reason = null;
            var objects = selection.Where(o => o).Distinct().ToArray();
            foreach (var obj in objects)
            {
                if (!AdjustmentAnalysis.SceneObject(obj) || UnityEditor.SceneManagement.PrefabStageUtility.GetPrefabStage(obj) != null)
                { reason = "シーン上のPrefabインスタンスまたはGameObjectを選択してください。"; return Array.Empty<Settings>(); }
                if (obj.GetComponents<SkinnedMeshRenderer>().Length != 1)
                { reason = "選択対象にSMRがない、または複数のSMRを持つGameObjectがあります。何も追加していません。"; return Array.Empty<Settings>(); }
            }
            var missing = objects.Where(o => !o.GetComponent<Settings>()).ToArray();
            if (missing.Length == 0) return Array.Empty<Settings>();
            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("衣装の小物だけ動かすくんを追加");
            var added = new List<Settings>();
            try
            {
                foreach (var obj in missing)
                {
                    var settings = Undo.AddComponent<Settings>(obj);
                    Undo.RecordObject(settings, "小物の対象を設定");
                    settings.target = obj.GetComponent<SkinnedMeshRenderer>();
                    PrefabUtility.RecordPrefabInstancePropertyModifications(settings);
                    added.Add(settings);
                }
                Undo.FlushUndoRecordObjects();
                Undo.CollapseUndoOperations(group);
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
            return added.ToArray();
        }

        internal static bool InitializePivot(Settings settings, out string reason)
        {
            var analysis = AdjustmentAnalysis.EvaluateCached(settings, validateAdjustment: false);
            reason = analysis.reason;
            if (!analysis.supported) return false;
            if (settings.pivotInitialized) return true;
            var baked = new Mesh();
            try
            {
                settings.target.BakeMesh(baked, true);
                var vertices = baked.vertices;
                if (vertices.Length == 0) { reason = "表示頂点を取得できません。"; return false; }
                var bounds = new Bounds(settings.target.transform.TransformPoint(vertices[0]), Vector3.zero);
                foreach (var vertex in vertices) bounds.Encapsulate(settings.target.transform.TransformPoint(vertex));
                var pivot = analysis.bone.InverseTransformPoint(bounds.center);
                if (!AdjustmentMath.Finite(pivot)) { reason = "中心座標を計算できません。"; return false; }
                Undo.RecordObject(settings, "小物の中心を初期化");
                settings.boneLocalPivot = pivot;
                settings.referenceBone = analysis.bone;
                settings.pivotInitialized = true;
                Changed(settings);
                return true;
            }
            catch (Exception e) { reason = "表示形状を取得できません。" + e.GetType().Name; return false; }
            finally { Object.DestroyImmediate(baked); }
        }

        internal static bool Validate(Settings settings, Adjustment value, out string reason)
        {
            reason = null;
            if (!AdjustmentMath.Valid(value)) { reason = "Position・Rotationは有限値、Scaleは0より大きい有限値にしてください。"; return false; }
            if (settings.uniformScale && !AdjustmentMath.Uniform(value.scale)) { reason = "1:1:1ロック中は均等倍率にしてください。"; return false; }
            var analysis = AdjustmentAnalysis.EvaluateCached(settings, candidate: value);
            if (!analysis.supported) { reason = analysis.reason; return false; }
            reason = AdjusterPreviewState.Validate(settings, value);
            if (reason != null) return false;
            // A valid correction may require independent mesh baking when the original
            // bone's TRS cannot represent the composed matrix. No source transform is changed.
            return true;
        }

        internal static bool Set(Settings settings, Adjustment value, out string reason)
        {
            reason = null;
            if (!settings) { reason = "対象設定がありません。"; return false; }
            if ((!settings.pivotInitialized && !InitializePivot(settings, out reason)) || !Validate(settings, value, out reason)) return false;
            Undo.RecordObject(settings, "小物を調整");
            settings.adjustment = value;
            Changed(settings);
            return true;
        }

        internal static void Changed(Settings settings)
        {
            EditorUtility.SetDirty(settings);
            PrefabUtility.RecordPrefabInstancePropertyModifications(settings);
            nadena.dev.ndmf.preview.ChangeNotifier.NotifyObjectUpdate(settings);
            SceneView.RepaintAll();
            EditorApplication.QueuePlayerLoopUpdate();
        }
    }

    internal static class AdjusterMenu
    {
        private const string Label = "kakinatsu/Skinned Mesh Adjuster/衣装の小物だけ動かすくんを追加";
        [MenuItem("GameObject/" + Label, false, 12)]
        private static void AddSelected() => Add(Selection.gameObjects);
        [MenuItem("GameObject/" + Label, true)]
        private static bool CanAddSelected() => Selection.gameObjects.Length > 0 && !EditorApplication.isPlayingOrWillChangePlaymode;
        [MenuItem("CONTEXT/SkinnedMeshRenderer/" + Label)]
        private static void AddContext(MenuCommand command)
        {
            if (command.context is SkinnedMeshRenderer renderer) Add(new[] { renderer.gameObject });
        }
        [MenuItem("CONTEXT/SkinnedMeshRenderer/" + Label, true)]
        private static bool CanAddContext(MenuCommand command) => command.context is SkinnedMeshRenderer && !EditorApplication.isPlayingOrWillChangePlaymode;
        private static void Add(GameObject[] objects)
        {
            AdjusterOperations.AddMany(objects, out var reason);
            if (reason != null) EditorUtility.DisplayDialog("衣装の小物だけ動かすくん", reason, "閉じる");
        }
    }
}
