using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Kakinatsu.UnityTools.AnimationClipReferenceSwapper
{
    internal static class ClipRemapWriter
    {
        public static AnimationClip Save(ClipSnapshot snapshot, TargetHierarchy target,
            IDictionary<string, PathMapping> paths, IDictionary<string, string> shapes, string assetPath,
            Func<RemapPlan, bool> confirmUnresolved, ISet<string> intentional = null)
        {
            ValidatePath(assetPath);
            CheckFresh(snapshot, target);
            var plan = RemapPlanner.Build(snapshot, target, paths, shapes, intentional);
            if (!plan.CanSave) throw new InvalidOperationException("空の Clip、無効な入力、失効した対応、衝突があるため保存できません。\n" + string.Join("\n", plan.Errors));
            string plannedKeys = PlanKeys(plan);
            if (plan.UnresolvedCount > 0 && (confirmUnresolved == null || !confirmUnresolved(plan))) return null;
            // Dialogs can dispatch editor events. Never reuse validation performed before a dialog.
            CheckFresh(snapshot, target);
            var final = RemapPlanner.Build(snapshot, target, paths, shapes, intentional);
            if (!final.CanSave || plannedKeys != PlanKeys(final)) throw new InvalidOperationException("確認中に変更計画が変わりました。再確認してください。");
            ValidatePath(assetPath);
            AnimationClip copy = null;
            string createdGuid = null;
            bool creating = false;
            try
            {
                copy = UnityEngine.Object.Instantiate(snapshot.Source);
                copy.name = Path.GetFileNameWithoutExtension(assetPath);
                copy.hideFlags = HideFlags.None;
                var floats = final.Curves.Where(x => x.Changed && !x.Source.IsObject).ToArray();
                var objects = final.Curves.Where(x => x.Changed && x.Source.IsObject).ToArray();
                // Delete all old destinations before inserting, so swaps/chains cannot lose curves.
                AnimationUtility.SetEditorCurves(copy, floats.Select(x => x.Source.Binding).ToArray(), new AnimationCurve[floats.Length]);
                foreach (var curve in objects) AnimationUtility.SetObjectReferenceCurve(copy, curve.Source.Binding, null);
                AnimationUtility.SetEditorCurves(copy, floats.Select(x => x.Destination).ToArray(), floats.Select(x => x.Source.FloatCurve).ToArray());
                foreach (var curve in objects) AnimationUtility.SetObjectReferenceCurve(copy, curve.Destination, curve.Source.ObjectKeys);
                AnimationUtility.SetAnimationClipSettings(copy, snapshot.Settings);
                AnimationUtility.SetAnimationEvents(copy, snapshot.Events);
                Verify(snapshot, final, copy);
                ValidatePath(assetPath);
                creating = true;
                AssetDatabase.CreateAsset(copy, assetPath);
                createdGuid = AssetDatabase.AssetPathToGUID(assetPath);
                EditorUtility.SetDirty(copy);
                AssetDatabase.SaveAssetIfDirty(copy);
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
                var saved = AssetDatabase.LoadAssetAtPath<AnimationClip>(assetPath);
                if (!saved) throw new IOException("出力 AnimationClip を再読込できません。");
                Verify(snapshot, final, saved);
                string sourcePath = AssetDatabase.GetAssetPath(snapshot.Source);
                if (createdGuid.Length == 0 || (sourcePath.Length > 0 && createdGuid == AssetDatabase.AssetPathToGUID(sourcePath)))
                    throw new IOException("独立した GUID の出力を作成できません。");
                if (ClipSnapshot.Hash(snapshot.Source) != snapshot.Fingerprint) throw new IOException("元 Clip の変更を検出しました。");
                return saved;
            }
            catch (Exception ex)
            {
                // Only remove a file whose ownership can be attributed to this invocation.
                var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(assetPath);
                bool owns = creating && ((createdGuid != null && AssetDatabase.AssetPathToGUID(assetPath) == createdGuid) || (copy && existing == copy));
                if (owns && !AssetDatabase.DeleteAsset(assetPath))
                    throw new IOException("保存の検証に失敗しました。未検証の出力が残っています: " + assetPath, ex);
                throw;
            }
            finally { if (copy && !EditorUtility.IsPersistent(copy)) UnityEngine.Object.DestroyImmediate(copy); }
        }
        private static string PlanKeys(RemapPlan plan) => string.Join("\n", plan.Curves.Select(x => ClipSnapshot.Key(x.Destination) + "\0" + x.Intentional));
        private static void CheckFresh(ClipSnapshot snapshot, TargetHierarchy target)
        {
            if (!snapshot.Source || ClipSnapshot.Hash(snapshot.Source) != snapshot.Fingerprint || !target.MatchesCurrent())
                throw new InvalidOperationException("元 Clip または移植先が解析後に変わりました。再解析してください。");
        }
        internal static void ValidatePath(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath) || !assetPath.StartsWith("Assets/", StringComparison.Ordinal) ||
                !assetPath.EndsWith(".anim", StringComparison.OrdinalIgnoreCase) || assetPath.Contains('\\') ||
                assetPath.Split('/').Any(x => x.Length == 0 || x == "." || x == ".."))
                throw new ArgumentException("Assets 内の新しい .anim ファイルを指定してください。");
            string[] parts = assetPath.Split('/');
            if (parts.Skip(1).Any(x => x.Length > 255 || x != x.Trim() || x.EndsWith(".", StringComparison.Ordinal) ||
                x.StartsWith(".", StringComparison.Ordinal) || x.EndsWith("~", StringComparison.Ordinal) ||
                x.Equals("cvs", StringComparison.OrdinalIgnoreCase) || x.Any(c => char.IsControl(c) || "<>:\"|?*".IndexOf(c) >= 0) || ReservedName(x)))
                throw new ArgumentException("保存先には Unity が無視する名前、Windows の予約名・禁止文字、前後の空白を使用できません。");
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string absolute = Path.GetFullPath(Path.Combine(projectRoot, assetPath));
            string assets = Path.GetFullPath(Application.dataPath);
            if (!absolute.StartsWith(assets + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("保存先が Assets の外です。");
            if (File.Exists(absolute) || Directory.Exists(absolute) || File.Exists(absolute + ".meta") || AssetDatabase.LoadMainAssetAtPath(assetPath))
                throw new IOException("既存のファイルは上書きしません。別の名前を指定してください: " + assetPath);
            string parent = Path.GetDirectoryName(absolute);
            if (!Directory.Exists(parent)) throw new DirectoryNotFoundException("保存先フォルダがありません。");
            if (!AssetDatabase.IsValidFolder(assetPath.Substring(0, assetPath.LastIndexOf('/'))))
                throw new DirectoryNotFoundException("Unity が認識している Assets 内のフォルダを指定してください。");
            for (string path = parent; path != null; path = Path.GetDirectoryName(path))
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("リンク経由の保存先は使用できません: " + path);
                if (string.Equals(path, assets, StringComparison.OrdinalIgnoreCase)) break;
            }
        }
        private static bool ReservedName(string name)
        {
            string stem = name.Split('.')[0].ToUpperInvariant();
            return stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL" ||
                (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) && stem[3] >= '1' && stem[3] <= '9');
        }
        internal static void Verify(ClipSnapshot snapshot, RemapPlan plan, AnimationClip output)
        {
            var actual = new ClipSnapshot(output);
            if (actual.Curves.Count != plan.Curves.Count) throw new IOException("カーブ件数が計画と一致しません。");
            var byKey = actual.Curves.ToDictionary(x => ClipSnapshot.Key(x.Binding), StringComparer.Ordinal);
            foreach (var curve in plan.Curves)
            {
                if (!byKey.TryGetValue(ClipSnapshot.Key(curve.Destination), out var saved) ||
                    saved.IsObject != curve.Source.IsObject || saved.Binding.isDiscreteCurve != curve.Destination.isDiscreteCurve ||
                    saved.Binding.isPPtrCurve != curve.Destination.isPPtrCurve)
                    throw new IOException("Binding または種別が一致しません: " + curve.Destination.path + " / " + curve.Destination.propertyName);
                if (saved.IsObject)
                {
                    var expected = curve.Source.ObjectKeys;
                    if (saved.ObjectKeys.Length != expected.Length || saved.ObjectKeys.Where((x, i) => x.time != expected[i].time || x.value != expected[i].value).Any())
                        throw new IOException("参照カーブのキーが一致しません。");
                }
                else CompareCurve(curve.Source.FloatCurve, saved.FloatCurve, curve.Destination.propertyName);
            }
            if (snapshot.Source.frameRate != output.frameRate || snapshot.Source.legacy != output.legacy || snapshot.Source.wrapMode != output.wrapMode ||
                JsonUtility.ToJson(snapshot.Settings) != JsonUtility.ToJson(actual.Settings)) throw new IOException("Clip 設定が一致しません。");
            if (snapshot.Events.Length != actual.Events.Length) throw new IOException("イベント件数が一致しません。");
            for (int i = 0; i < snapshot.Events.Length; i++)
            {
                var a = snapshot.Events[i]; var b = actual.Events[i];
                if (a.time != b.time || a.functionName != b.functionName || a.stringParameter != b.stringParameter || a.floatParameter != b.floatParameter ||
                    a.intParameter != b.intParameter || a.objectReferenceParameter != b.objectReferenceParameter || a.messageOptions != b.messageOptions)
                    throw new IOException("AnimationEvent が一致しません。");
            }
        }
        private static void CompareCurve(AnimationCurve expected, AnimationCurve actual, string property)
        {
            if (expected.length != actual.length || expected.preWrapMode != actual.preWrapMode || expected.postWrapMode != actual.postWrapMode)
                throw new IOException("数値カーブの件数・wrapMode が一致しません: " + property);
            var a = expected.keys; var b = actual.keys;
            for (int i = 0; i < a.Length; i++)
                if (!a[i].Equals(b[i]) || AnimationUtility.GetKeyBroken(expected, i) != AnimationUtility.GetKeyBroken(actual, i) ||
                    AnimationUtility.GetKeyLeftTangentMode(expected, i) != AnimationUtility.GetKeyLeftTangentMode(actual, i) ||
                    AnimationUtility.GetKeyRightTangentMode(expected, i) != AnimationUtility.GetKeyRightTangentMode(actual, i))
                    throw new IOException("数値カーブの値・補間が一致しません: " + property + " キー " + i);
        }
    }
}
