using UnityEditor;
using UnityEngine;
using Settings = Kakinatsu.SkinnedMeshAdjuster.SkinnedMeshAdjuster;

namespace Kakinatsu.SkinnedMeshAdjuster.Editor
{
    [CustomEditor(typeof(Settings))]
    internal sealed class AdjusterInspector : UnityEditor.Editor
    {
        private string inputError;
        private bool relock;
        private float uniformValue = 1;
        private void OnEnable() => AdjusterSession.StateChanged += Repaint;
        private void OnDisable() => AdjusterSession.StateChanged -= Repaint;

        public override void OnInspectorGUI()
        {
            var settings = (Settings)target;
            EditorGUILayout.LabelField("衣装の小物だけ動かすくん", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("共有ボーンの小物・専用支線の複数ボーンに対応", EditorStyles.miniLabel);
            using (new EditorGUI.DisabledScope(true)) EditorGUILayout.ObjectField("対象", settings.target, typeof(SkinnedMeshRenderer), true);
            if (!settings.target && settings.GetComponents<SkinnedMeshRenderer>().Length == 1 && GUILayout.Button("このGameObjectのSMRを設定"))
            {
                Undo.RecordObject(settings, "小物の対象を設定");
                settings.target = settings.GetComponent<SkinnedMeshRenderer>();
                AdjusterOperations.Changed(settings);
            }
            var analysis = AdjustmentAnalysis.EvaluateCached(settings);
            if (!analysis.supported) EditorGUILayout.HelpBox(analysis.reason, MessageType.Info);
            else EditorGUILayout.LabelField("適用方式", analysis.reason);
            var previewIssue = AdjusterPreviewState.Issue(settings);
            if (!string.IsNullOrEmpty(previewIssue)) EditorGUILayout.HelpBox(previewIssue, MessageType.Warning);
            var active = AdjusterSession.Target == settings;
            using (new EditorGUI.DisabledScope(!settings.enabled || !analysis.supported || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                var color = GUI.backgroundColor;
                if (active) GUI.backgroundColor = new Color(1, 0.35f, 0.35f);
                if (GUILayout.Button(active ? "編集終了" : "編集", GUILayout.Height(32)))
                { if (active) AdjusterSession.Exit(); else AdjusterSession.Start(settings); }
                GUI.backgroundColor = color;
                if (active)
                {
                    EditorGUILayout.LabelField("W：移動　E：回転　R：拡縮", EditorStyles.miniLabel);
                    if (GUILayout.Button("編集キャンセル", EditorStyles.miniButton)) AdjusterSession.CancelEdit();
                }
                EditorGUILayout.Space();
                EditorGUI.BeginChangeCheck();
                var value = settings.adjustment;
                value.position = EditorGUILayout.Vector3Field("Position（補正）", value.position);
                value.rotation = EditorGUILayout.Vector3Field("Rotation（補正）", value.rotation);
                value.scale = settings.uniformScale ? Vector3.one * EditorGUILayout.FloatField("Scale（均等倍率）", value.scale.x) :
                    EditorGUILayout.Vector3Field("Scale（補正倍率）", value.scale);
                if (EditorGUI.EndChangeCheck())
                {
                    AdjusterSession.FinishDrag();
                    if (AdjusterOperations.Set(settings, value, out var reason)) inputError = null;
                    else inputError = reason;
                }
                var locked = EditorGUILayout.Toggle("1:1:1ロック", settings.uniformScale);
                if (locked != settings.uniformScale)
                {
                    if (locked && !AdjustmentMath.Uniform(settings.adjustment.scale)) { relock = true; uniformValue = settings.adjustment.scale.x; }
                    else
                    {
                        Undo.RecordObject(settings, "Scaleロックを変更");
                        settings.uniformScale = locked;
                        AdjusterOperations.Changed(settings);
                    }
                }
                if (relock)
                {
                    EditorGUILayout.HelpBox("均等倍率を選んで確定してください。確定まで元の倍率を維持します。", MessageType.Info);
                    uniformValue = EditorGUILayout.FloatField("揃える倍率", uniformValue);
                    if (GUILayout.Button("この倍率でロック"))
                    {
                        value = settings.adjustment;
                        value.scale = Vector3.one * uniformValue;
                        if (AdjusterOperations.Set(settings, value, out var reason))
                        {
                            Undo.RecordObject(settings, "Scaleを均等にロック");
                            settings.uniformScale = true;
                            AdjusterOperations.Changed(settings);
                            relock = false; inputError = null;
                        }
                        else inputError = reason;
                    }
                    if (GUILayout.Button("倍率の変更をキャンセル")) relock = false;
                }
                if (GUILayout.Button("補正をリセット（0 / 0 / 1）"))
                {
                    AdjusterSession.FinishDrag();
                    if (!AdjusterOperations.Set(settings, Adjustment.Identity, out inputError)) Repaint();
                }
            }
            var error = inputError ?? (active ? AdjusterSession.LastError : null);
            if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Info);
        }
    }
}
