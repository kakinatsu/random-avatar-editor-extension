using System;
using System.Collections.Generic;
using System.Linq;
using ForKomadoTools.AvatarScale;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ForKomadoTools.AvatarScale.Editor
{
    internal static class ForKomadoOptimizationUtility
    {
        internal const string TraceType = "Anatawa12.AvatarOptimizer.TraceAndOptimize";
        internal const string SizeType = "Anatawa12.AvatarOptimizer.MaxTextureSize";
        internal const string RemoveType = "Anatawa12.AvatarOptimizer.RemoveMeshByBlendShape";
        internal static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name, false)).FirstOrDefault(t => t != null);
        internal static Type Require(string name) => Find(name) ?? throw new InvalidOperationException("対応するAAOがありません。Avatar Optimizerを導入・更新してください。\n" + name);
        private static void Editable(GameObject root)
        {
            if (root == null || !root.scene.IsValid() || EditorUtility.IsPersistent(root) || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("編集モードのScene上で設定してください。");
        }
        private static void Mark(Component component)
        {
            EditorUtility.SetDirty(component);
            PrefabUtility.RecordPrefabInstancePropertyModifications(component);
            EditorSceneManager.MarkSceneDirty(component.gameObject.scene);
        }
        private static ForKomadoOptimizationMarker Own(Component component, string kind)
        {
            var marker = Undo.AddComponent<ForKomadoOptimizationMarker>(component.gameObject);
            marker.OwnedComponent = component; marker.Kind = kind; Mark(marker); Mark(component);
            return marker;
        }
        internal static string ConfigureAutomatic(GameObject avatar)
        {
            Editable(avatar);
            Type type = Require(TraceType);
            var existing = avatar.GetComponent(type);
            if (existing != null) return "既存のAAO Trace And Optimizeを維持しました。無効化状態・詳細設定も変更しません。";
            // Only the component type is AAO's public API. Keep its tested defaults;
            // never write private Trace And Optimize fields through reflection.
            var component = Undo.AddComponent(avatar, type);
            Own(component, "automatic");
            return "AAO標準の自動最適化をアバター全体へ追加しました。";
        }
        internal static bool IsEditorOnly(Transform t)
        {
            for (; t != null; t = t.parent) if (t.CompareTag("EditorOnly")) return true;
            return false;
        }
        internal static Renderer[] Renderers(GameObject outfit) => outfit.GetComponentsInChildren<Renderer>(true)
            .Where(r => (r is MeshRenderer || r is SkinnedMeshRenderer) && !IsEditorOnly(r.transform)).ToArray();
        internal static bool SafeDefault(Renderer renderer)
        {
            // This is a suggestion only, not a visual safety guarantee. Facial/accessory/transparent
            // materials remain opt-in. The UI explicitly labels resolution reduction as lossy.
            string names = renderer.name + " " + string.Join(" ", renderer.sharedMaterials.Where(m => m != null).Select(m => m.name));
            string lower = names.ToLowerInvariant();
            if (new[] { "body", "face", "eye", "hair", "head", "text", "logo", "肌", "顔", "髪", "文字", "ロゴ" }.Any(lower.Contains)) return false;
            return renderer.sharedMaterials.Any(m => m != null) && renderer.sharedMaterials.Where(m => m != null)
                .All(m => m.renderQueue < 2450 && string.IsNullOrEmpty(m.GetTag("RenderType", false)) ||
                          m.renderQueue < 2450 && m.GetTag("RenderType", false) == "Opaque");
        }
        internal static string ConfigureTextures(GameObject outfit, GameObject avatar, IEnumerable<Material> selected, int size)
        {
            Editable(outfit);
            if (size != 4096 && size != 2048 && size != 1024) throw new InvalidOperationException("最大サイズは4096・2048・1024から選択してください。");
            Type type = Require(SizeType);
            var selection = new HashSet<Material>(selected.Where(m => m != null));
            var renderers = Renderers(outfit);
            var all = avatar.GetComponentsInChildren<Renderer>(true);
            var protectedMaterials = ForKomadoAtlasUtility.AnimatedMaterials(avatar, all);
            protectedMaterials.UnionWith(all.Where(r => !renderers.Contains(r)).SelectMany(r => r.sharedMaterials));
            // TTT can merge selected and unselected materials into a single material before AAO.
            // Leave atlas targets to TTT, rather than applying a second resolution policy to the result.
            Type atlasType = Find(ForKomadoAtlasUtility.AtlasTypeName);
            if (atlasType != null)
                foreach (Component atlas in avatar.GetComponentsInChildren(atlasType, true))
                {
                    using var data = new SerializedObject(atlas);
                    var targets = data.FindProperty("AtlasTargetMaterials");
                    if (targets == null) throw new InvalidOperationException("TTTの対象を確認できないため画像軽量化を停止しました。");
                    for (int i = 0; i < targets.arraySize; i++)
                        if (targets.GetArrayElementAtIndex(i).objectReferenceValue is Material material) protectedMaterials.Add(material);
                }
            // Validate schema before making any changes.
            var probe = new GameObject("AAO schema check") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                using var data = new SerializedObject(probe.AddComponent(type));
                if (data.FindProperty("maxTextureSize") == null) throw new InvalidOperationException("AAOのテクスチャ設定形式が非対応です。");
            }
            finally { Object.DestroyImmediate(probe); }
            int added = 0, skipped = 0;
            RemoveOwned(outfit, "texture");
            foreach (Renderer renderer in renderers)
            {
                Material[] materials = renderer.sharedMaterials.Where(m => m != null).ToArray();
                if (materials.Length == 0 || !materials.Any(selection.Contains)) continue;
                // AAO's component is renderer-scoped. Never resize an unselected material.
                // Avoid children as MaxTextureSize also applies to descendants.
                if (!materials.All(selection.Contains) || materials.Any(protectedMaterials.Contains) || renderer.GetComponentsInChildren<Renderer>(true).Length != 1 ||
                    renderer.GetComponentsInParent(type, true).Length > 0 || renderer.HasPropertyBlock()) { skipped++; continue; }
                var component = Undo.AddComponent(renderer.gameObject, type);
                using var serialized = new SerializedObject(component);
                serialized.FindProperty("maxTextureSize").intValue = size;
                serialized.ApplyModifiedProperties();
                var marker = Own(component, "texture"); marker.ScopeRoot = outfit; marker.ApprovedMaterials = materials; Mark(marker); added++;
            }
            return $"テクスチャ軽量化：{added}メッシュに最大{size}pxを設定、混在・アニメーション・TTT・共有・既存設定等で{skipped}メッシュ除外。画質は変わる可能性があります。";
        }
        internal static int RemoveOwned(GameObject root, string kind)
        {
            Editable(root);
            int count = 0;
            foreach (var marker in root.GetComponentsInChildren<ForKomadoOptimizationMarker>(true).Where(m => m.Kind == kind).ToArray())
            {
                Component component = marker.OwnedComponent;
                // Corrupt references must never permit deleting a foreign component or GameObject.
                string expected = kind == "automatic" ? TraceType : kind == "texture" ? SizeType : RemoveType;
                if (component != null && component.gameObject == marker.gameObject && component.GetType().FullName == expected)
                { Undo.DestroyObjectImmediate(component); count++; }
                Undo.DestroyObjectImmediate(marker);
            }
            return count;
        }
        // This is called on the NDMF build copy, never on the scene/prefab.
        internal static void ValidateTexturesForBuild(GameObject avatar)
        {
            var markers = avatar.GetComponentsInChildren<ForKomadoOptimizationMarker>(true)
                .Where(m => m.Kind == "texture" && m.OwnedComponent != null).ToArray();
            if (markers.Length == 0) return;

            Renderer[] all = avatar.GetComponentsInChildren<Renderer>(true);
            HashSet<Material> protectedMaterials = ForKomadoAtlasUtility.AnimatedMaterials(avatar, all);
            bool atlasTargetsKnown = true;
            Type atlasType = Find(ForKomadoAtlasUtility.AtlasTypeName);
            if (atlasType != null)
                foreach (Component atlas in avatar.GetComponentsInChildren(atlasType, true))
                {
                    using var data = new SerializedObject(atlas);
                    var targets = data.FindProperty("AtlasTargetMaterials");
                    if (targets == null || !targets.isArray) { atlasTargetsKnown = false; break; }
                    for (int i = 0; i < targets.arraySize; i++)
                        if (targets.GetArrayElementAtIndex(i).objectReferenceValue is Material material) protectedMaterials.Add(material);
                }

            const string reapply = "詳細設定の「テクスチャ軽量化」で対象を確認し、必要なら軽量化を再適用してください。";
            var skipped = new List<string>();
            foreach (var marker in markers)
            {
                var component = marker.OwnedComponent;
                if (!component) continue;
                if (component.gameObject != marker.gameObject || component.GetType().FullName != SizeType)
                {
                    skipped.Add(marker.name + "（所有参照が不正。別の設定には触れていません）");
                    continue;
                }
                if (component is Behaviour behaviour && !behaviour.enabled)
                {
                    // AAO may discover disabled components when scanning renderer ancestors.
                    Object.DestroyImmediate(component);
                    continue;
                }

                var renderer = marker.GetComponent<Renderer>();
                var expected = new HashSet<Material>(marker.ApprovedMaterials ?? Array.Empty<Material>());
                bool unsafeTarget = !atlasTargetsKnown || expected.Count == 0 || expected.Contains(null) ||
                    renderer == null || marker.ScopeRoot == null || !marker.transform.IsChildOf(marker.ScopeRoot.transform) ||
                    !marker.ScopeRoot.transform.IsChildOf(avatar.transform);
                if (!unsafeTarget)
                    unsafeTarget = !expected.SetEquals(renderer.sharedMaterials.Where(m => m != null)) ||
                        expected.Any(protectedMaterials.Contains) || renderer.HasPropertyBlock() ||
                        renderer.GetComponentsInChildren<Renderer>(true).Length != 1 ||
                        all.Where(r => !r.transform.IsChildOf(marker.ScopeRoot.transform)).Any(r => r.sharedMaterials.Any(expected.Contains));

                if (!unsafeTarget) continue;
                // Only remove the verified, tool-owned AAO component on the build copy.
                // Never retarget a new material, edit the stored approval, or remove a user-owned AAO component.
                skipped.Add(marker.name + (atlasTargetsKnown ? "（対象変更・共有・アニメーション・アトラス化等）" : "（TTTの対象を確認できません）"));
                Object.DestroyImmediate(component);
            }
            if (skipped.Count != 0)
                Debug.LogWarning("[こまど お着替えアシスト] テクスチャ軽量化の要確認対象: " +
                    string.Join("、", skipped) + "。安全を確認できない当ツールの軽量化だけを今回スキップします。" + reapply, avatar);
        }
        internal static string ConfigureBody(SkinnedMeshRenderer body, IEnumerable<string> names, double tolerance)
        {
            Editable(body == null ? null : body.gameObject);
            Type type = Require(RemoveType);
            if (body.sharedMesh == null) throw new InvalidOperationException("Bodyメッシュがありません。");
            string[] selected = names.Distinct().ToArray();
            if (selected.Length == 0 || selected.Any(n => body.sharedMesh.GetBlendShapeIndex(n) < 0)) throw new InvalidOperationException("削除に使用するBlendShapeを選択してください。");
            if (double.IsNaN(tolerance) || double.IsInfinity(tolerance) || tolerance < 0) throw new InvalidOperationException("許容値は0以上にしてください。");
            if (type.GetMethod("Initialize") == null || type.GetProperty("ShapeKeys") == null || type.GetProperty("Tolerance") == null)
                throw new InvalidOperationException("AAOの素体削除APIが非対応です。");
            RemoveOwned(body.gameObject, "body");
            var component = Undo.AddComponent(body.gameObject, type);
            // Set public versioned AAO API, keeping the original mesh and blendshape weights intact.
            type.GetMethod("Initialize").Invoke(component, new object[] { 1 });
            type.GetProperty("Tolerance").SetValue(component, tolerance);
            var keys = type.GetProperty("ShapeKeys").GetValue(component) as ICollection<string>;
            if (keys == null) throw new InvalidOperationException("AAOのShapeKeys APIが非対応です。");
            foreach (string name in selected) keys.Add(name);
            Own(component, "body");
            return $"{selected.Length}個のBlendShapeに基づく削除を設定しました。AAOのプレビューと着替え・各ポーズで確認してください。";
        }
        internal static void ConfigureReport(GameObject avatar)
        {
            Editable(avatar);
            var component = avatar.GetComponent<ForKomadoOptimizationReportSettings>();
            if (component == null) component = Undo.AddComponent<ForKomadoOptimizationReportSettings>(avatar);
            Undo.RecordObject(component, "Enable optimization report"); component.enabled = true; Mark(component);
        }
    }
}
