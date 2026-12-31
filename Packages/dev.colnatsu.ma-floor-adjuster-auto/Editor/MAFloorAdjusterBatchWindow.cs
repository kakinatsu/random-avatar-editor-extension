using System;
using System.Collections.Generic;
using System.Linq;
using COLCOLCOLCOL.MAFloorAdjusterAuto;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace COLCOLCOLCOL.MAFloorAdjusterAuto.Editor
{
    public sealed class MAFloorAdjusterBatchWindow : EditorWindow
    {
        private const string TemplateGuid = "3d42ba35d9ff1284ab2067facd65e037";
        private static string TemplatePath => AssetDatabase.GUIDToAssetPath(TemplateGuid);
        private const string OutputPath =
            "Assets/アバター改変ツール詰め合わせ/MA Floor Adjuster Auto/Generated";

        private bool _includeInactive;
        private Vector2 _avatarScroll;
        private Vector2 _scroll;
        private string _report = "Hierarchy または Project でアバターを選択してください。";

        [MenuItem("Tools/アバター改変ツール詰め合わせ/MA Floor Adjuster 一括設定")]
        private static void Open() => GetWindow<MAFloorAdjusterBatchWindow>("MA Floor Adjuster 一括設定");

        [MenuItem("GameObject/アバター改変ツール詰め合わせ/MA Floor Adjuster 自動設定", false, 40)]
        private static void OpenFromAvatar(MenuCommand command)
        {
            var root = command.context as GameObject ?? Selection.activeGameObject;
            if (root == null || root.GetComponent<VRCAvatarDescriptor>() == null) return;

            // 右クリックしたルートが複数選択に含まれていれば、その選択を維持する。
            if (!Selection.gameObjects.Contains(root)) Selection.activeGameObject = root;
            Open();
        }

        [MenuItem("GameObject/アバター改変ツール詰め合わせ/MA Floor Adjuster 自動設定", true)]
        private static bool ValidateOpenFromAvatar(MenuCommand command)
        {
            var root = command.context as GameObject ?? Selection.activeGameObject;
            return root != null && root.GetComponent<VRCAvatarDescriptor>() != null;
        }

        private void OnEnable() => Selection.selectionChanged += Repaint;
        private void OnDisable() => Selection.selectionChanged -= Repaint;

        private void OnGUI()
        {
            EditorGUILayout.LabelField("MA Floor Adjuster 自動設定", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("選択したアバターの最下部に床を合わせます。", EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField("骨格に応じて MA / by skeleton を自動選択します。", EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space();

            var selected = Selection.gameObjects;
            var names = GetSelectedAvatarNames(selected);
            EditorGUILayout.LabelField($"選択中のアバター ({names.Count})", EditorStyles.boldLabel);
            if (names.Count == 0)
            {
                EditorGUILayout.HelpBox("Hierarchy でアバターのルートを選択してください。複数選択もできます。", MessageType.Info);
            }
            else
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    var listHeight = Mathf.Min(140f, names.Count * EditorGUIUtility.singleLineHeight + 8f);
                    _avatarScroll = EditorGUILayout.BeginScrollView(_avatarScroll, GUILayout.Height(listHeight));
                    foreach (var name in names)
                        EditorGUILayout.LabelField("・" + name);
                    EditorGUILayout.EndScrollView();
                }
            }

            EditorGUILayout.Space();
            _includeInactive = EditorGUILayout.ToggleLeft("非表示のメッシュも含める", _includeInactive);
            using (new EditorGUI.DisabledScope(names.Count == 0))
            {
                if (GUILayout.Button($"{names.Count}体のアバターに適用", GUILayout.Height(32)))
                    ApplySelected(selected);
                if (GUILayout.Button("このツールの Floor Adjuster を解除", GUILayout.Height(26)))
                    RemoveSelected(selected);
            }
            EditorGUILayout.LabelField("プレハブは適用時にコピーを作成し、解除時は選択中のプレハブを更新します。",
                EditorStyles.wordWrappedMiniLabel);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("結果", EditorStyles.boldLabel);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.TextArea(_report, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
        }

        private static List<string> GetSelectedAvatarNames(GameObject[] selected)
        {
            var names = new List<string>();
            var seen = new HashSet<VRCAvatarDescriptor>();
            foreach (var go in selected)
            {
                if (EditorUtility.IsPersistent(go))
                {
                    var path = AssetDatabase.GetAssetPath(go);
                    if (!path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (var avatar in go.GetComponentsInChildren<VRCAvatarDescriptor>(true))
                        if (seen.Add(avatar)) names.Add(avatar.name + " (プレハブ)");
                    continue;
                }

                var parentAvatar = go.GetComponentInParent<VRCAvatarDescriptor>(true);
                if (parentAvatar != null)
                {
                    if (seen.Add(parentAvatar)) names.Add(parentAvatar.name);
                }
                else
                {
                    foreach (var avatar in go.GetComponentsInChildren<VRCAvatarDescriptor>(true))
                        if (seen.Add(avatar)) names.Add(avatar.name);
                }
            }
            return names;
        }

        private void ApplySelected(GameObject[] selected)
        {
            var template = AssetDatabase.LoadAssetAtPath<GameObject>(TemplatePath);
            if (template == null)
            {
                _report = "プレハブが見つかりません: " + TemplatePath;
                ShowNotification(new GUIContent("適用失敗: プレハブが見つかりません"), 4f);
                return;
            }

            var reports = new List<string>();
            var appliedCount = 0;
            var skippedCount = 0;
            var sceneAvatars = new HashSet<VRCAvatarDescriptor>();
            var prefabPaths = new HashSet<string>();
            foreach (var go in selected)
            {
                if (EditorUtility.IsPersistent(go))
                {
                    var path = AssetDatabase.GetAssetPath(go);
                    if (path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) prefabPaths.Add(path);
                    else reports.Add($"スキップ: {go.name} はプレハブではありません");
                    continue;
                }

                var parentAvatar = go.GetComponentInParent<VRCAvatarDescriptor>(true);
                if (parentAvatar != null) sceneAvatars.Add(parentAvatar);
                else
                {
                    foreach (var avatar in go.GetComponentsInChildren<VRCAvatarDescriptor>(true))
                        sceneAvatars.Add(avatar);
                }
            }

            foreach (var avatar in sceneAvatars)
            {
                if (AutoMAFloorAdjuster.Apply(avatar, template, _includeInactive, out var result))
                {
                    appliedCount++;
                    EditorSceneManager.MarkSceneDirty(avatar.gameObject.scene);
                    reports.Add($"適用: {avatar.name} — {result}");
                }
                else
                {
                    skippedCount++;
                    reports.Add($"スキップ: {avatar.name} — {result}");
                }
            }

            if (prefabPaths.Count > 0) EnsureOutputFolder();

            foreach (var sourcePath in prefabPaths)
            {
                GameObject root = null;
                try
                {
                    root = PrefabUtility.LoadPrefabContents(sourcePath);
                    var avatars = root.GetComponentsInChildren<VRCAvatarDescriptor>(true);
                    if (avatars.Length == 0)
                    {
                        reports.Add($"スキップ: {sourcePath} — アバターがありません");
                        continue;
                    }

                    var applied = 0;
                    foreach (var avatar in avatars)
                    {
                        if (AutoMAFloorAdjuster.Apply(avatar, template, _includeInactive, out var result))
                        {
                            applied++;
                            reports.Add($"適用: {sourcePath} / {avatar.name} — {result}");
                        }
                        else
                        {
                            skippedCount++;
                            reports.Add($"スキップ: {sourcePath} / {avatar.name} — {result}");
                        }
                    }

                    if (applied == 0) continue;
                    var baseName = System.IO.Path.GetFileNameWithoutExtension(sourcePath);
                    var output = AssetDatabase.GenerateUniqueAssetPath(
                        $"{OutputPath}/{baseName}_MAFloorAdjusted.prefab");
                    PrefabUtility.SaveAsPrefabAsset(root, output, out var saved);
                    if (!saved) throw new InvalidOperationException("プレハブを保存できませんでした: " + output);
                    appliedCount += applied;
                    reports.Add("保存: " + output);
                }
                catch (Exception ex)
                {
                    skippedCount++;
                    reports.Add($"失敗: {sourcePath} — {ex.Message}");
                }
                finally
                {
                    if (root != null) PrefabUtility.UnloadPrefabContents(root);
                }
            }

            AssetDatabase.SaveAssets();
            Complete("適用", appliedCount, skippedCount, reports);
        }

        private void RemoveSelected(GameObject[] selected)
        {
            var reports = new List<string>();
            var removedCount = 0;
            var skippedCount = 0;
            var sceneAvatars = new HashSet<VRCAvatarDescriptor>();
            var prefabPaths = new HashSet<string>();

            foreach (var go in selected)
            {
                if (EditorUtility.IsPersistent(go))
                {
                    var path = AssetDatabase.GetAssetPath(go);
                    if (path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) prefabPaths.Add(path);
                    continue;
                }

                var parentAvatar = go.GetComponentInParent<VRCAvatarDescriptor>(true);
                if (parentAvatar != null) sceneAvatars.Add(parentAvatar);
                else
                    foreach (var avatar in go.GetComponentsInChildren<VRCAvatarDescriptor>(true))
                        sceneAvatars.Add(avatar);
            }

            foreach (var avatar in sceneAvatars)
            {
                if (AutoMAFloorAdjuster.Remove(avatar, out var result))
                {
                    removedCount++;
                    EditorSceneManager.MarkSceneDirty(avatar.gameObject.scene);
                    reports.Add($"解除: {avatar.name} — {result}");
                }
                else
                {
                    skippedCount++;
                    reports.Add($"スキップ: {avatar.name} — {result}");
                }
            }

            foreach (var sourcePath in prefabPaths)
            {
                GameObject root = null;
                try
                {
                    root = PrefabUtility.LoadPrefabContents(sourcePath);
                    var removedInPrefab = 0;
                    foreach (var avatar in root.GetComponentsInChildren<VRCAvatarDescriptor>(true))
                    {
                        if (AutoMAFloorAdjuster.Remove(avatar, out var result))
                        {
                            removedInPrefab++;
                            reports.Add($"解除: {sourcePath} / {avatar.name} — {result}");
                        }
                        else
                        {
                            skippedCount++;
                            reports.Add($"スキップ: {sourcePath} / {avatar.name} — {result}");
                        }
                    }

                    if (removedInPrefab == 0) continue;
                    PrefabUtility.SaveAsPrefabAsset(root, sourcePath, out var saved);
                        if (!saved) throw new InvalidOperationException("プレハブを更新できませんでした: " + sourcePath);
                    removedCount += removedInPrefab;
                    reports.Add("更新: " + sourcePath);
                }
                catch (Exception ex)
                {
                    skippedCount++;
                    reports.Add($"失敗: {sourcePath} — {ex.Message}");
                }
                finally
                {
                    if (root != null) PrefabUtility.UnloadPrefabContents(root);
                }
            }

            AssetDatabase.SaveAssets();
            Complete("解除", removedCount, skippedCount, reports);
        }

        private void Complete(string action, int successCount, int skippedCount, List<string> reports)
        {
            var summary = $"{action}完了: {successCount}体 / スキップ {skippedCount}体";
            _report = summary + (reports.Count > 0 ? "\n" + string.Join("\n", reports) : "");
            ShowNotification(new GUIContent(summary), 5f);
            Repaint();
            Debug.Log("MA Floor Adjuster " + _report);
        }

        private static void EnsureOutputFolder()
        {
            var parent = "Assets";
            foreach (var folder in OutputPath.Substring("Assets/".Length).Split('/'))
            {
                var path = parent + "/" + folder;
                if (!AssetDatabase.IsValidFolder(path)) AssetDatabase.CreateFolder(parent, folder);
                parent = path;
            }
        }
    }
}
