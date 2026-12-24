using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ForKomadoTools.AvatarScale.Editor
{
    // AAO remains optional. Use its public collection API; verify serialized config before writing.
    internal static class ForKomadoPhysBoneMergeUtility
    {
        private const string MergeTypeName = "Anatawa12.AvatarOptimizer.MergePhysBone";
        private const string BoneTypeName = "VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone";
        internal sealed class Plan
        {
            internal readonly List<List<Component>> Groups = new();
            internal readonly List<string> Notes = new();
            internal int Count => Groups.Sum(g => g.Count);
        }

        private static Type FindType(string name) => AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType(name, false)).FirstOrDefault(t => t != null);

        internal static bool IsAvailable(out string error)
        {
            Type type = FindType(MergeTypeName);
            bool available = type != null && FindType(BoneTypeName) != null &&
                             type.GetMethod("Initialize", new[] { typeof(int) }) != null &&
                             type.GetProperty("PhysBones") != null;
            error = available ? null : "PhysBone統合にはAvatar Optimizer 1.9以降とVRChat SDKが必要です。";
            return available;
        }

        internal static Plan Analyze(GameObject outfit, GameObject avatar)
        {
            if (!IsAvailable(out string error)) throw new InvalidOperationException(error);
            if (outfit == null || avatar == null || outfit == avatar ||
                !outfit.transform.IsChildOf(avatar.transform) || EditorUtility.IsPersistent(outfit) ||
                !outfit.scene.IsValid() || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("編集モードでアバター配下の衣装から開いてください。");

            var plan = new Plan();
            Type boneType = FindType(BoneTypeName);
            var reserved = new HashSet<Component>();
            foreach (Component merge in avatar.GetComponentsInChildren(FindType(MergeTypeName), true))
                foreach (object bone in (IEnumerable)merge.GetType().GetProperty("PhysBones").GetValue(merge))
                    if (bone is Component component) reserved.Add(component);

            Component[] all = avatar.GetComponentsInChildren(boneType, true);
            HashSet<Transform> animated = AnimatedObjects(avatar);
            var roots = all.GroupBy(Target).ToDictionary(g => g.Key, g => g.Count());
            foreach (Component bone in outfit.GetComponentsInChildren(boneType, true))
            {
                Transform root = Target(bone);
                if (reserved.Contains(bone)) { plan.Notes.Add(bone.name + ": AAOへ登録済み"); continue; }
                using var data = new SerializedObject(bone);
                string reason = null;
                if (root == null || root.parent == null || !root.IsChildOf(outfit.transform))
                    reason = "対象Rootが衣装の外";
                else if (IsEditorOnly(bone.transform, avatar.transform) || IsEditorOnly(root, avatar.transform))
                    reason = "EditorOnly";
                else if (!bone.gameObject.activeInHierarchy || !data.FindProperty("m_Enabled").boolValue)
                    reason = "無効なPhysBone";
                else if (roots[root] != 1) reason = "同じRootを複数のPhysBoneが使用";
                else if (data.FindProperty("multiChildType")?.intValue != 0)
                    reason = "Multi Child TypeがIgnore以外（AAOの制約）";
                else if (data.FindProperty("isAnimated")?.boolValue == true)
                    reason = "Is AnimatedがON";
                else if (HasAnimatedAncestor(bone.transform, outfit.transform, animated) ||
                         HasAnimatedAncestor(root, outfit.transform, animated))
                    reason = "個別ON/OFFまたはPhysBone設定のアニメーションあり";
                if (reason != null) { plan.Notes.Add(bone.name + ": " + reason); continue; }

                List<Component> group = plan.Groups.FirstOrDefault(g =>
                    Target(g[0]).parent == root.parent && SameSettings(g[0], bone));
                if (group == null) plan.Groups.Add(new List<Component> { bone });
                else group.Add(bone);
            }
            foreach (var single in plan.Groups.Where(g => g.Count == 1))
                plan.Notes.Add(single[0].name + ": 同じ親・設定の相手なし");
            plan.Groups.RemoveAll(g => g.Count < 2);
            return plan;
        }

        private static Transform Target(Component bone)
        {
            using var data = new SerializedObject(bone);
            return data.FindProperty("rootTransform")?.objectReferenceValue as Transform ?? bone.transform;
        }

        private static bool IsEditorOnly(Transform target, Transform avatar)
        {
            for (; target != null; target = target.parent)
            {
                if (target.CompareTag("EditorOnly")) return true;
                if (target == avatar) break;
            }
            return false;
        }

        private static bool HasAnimatedAncestor(Transform target, Transform outfit, HashSet<Transform> animated)
        {
            for (; target != null && target != outfit; target = target.parent)
                if (animated.Contains(target)) return true;
            return false;
        }

        private static HashSet<Transform> AnimatedObjects(GameObject avatar)
        {
            var result = new HashSet<Transform>();
            // Controllers on the descriptor, Animator, or MA Merge Animator may use local paths.
            foreach (Component component in avatar.GetComponentsInChildren<Component>(true))
            {
                if (component == null) continue;
                foreach (string path in ForKomadoAtlasUtility.ToggleCreatorPaths(component, "ToggleObjects", "Positions", "Rotations", "Scales"))
                {
                    Transform controlled = string.IsNullOrEmpty(path) ? avatar.transform : avatar.transform.Find(path);
                    if (controlled != null) result.Add(controlled);
                }
                using var data = new SerializedObject(component);
                var property = data.GetIterator();
                while (property.Next(true))
                {
                    if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                    Object value = property.objectReferenceValue;
                    string typeName = component.GetType().Name;
                    if ((typeName == "ModularAvatarObjectToggle" || typeName == "AvatarToggleMenuCreator") &&
                        value is GameObject controlled && controlled != component.gameObject)
                        result.Add(controlled.transform);
                    IEnumerable<AnimationClip> clips = value is RuntimeAnimatorController controller
                        ? controller.animationClips : value is AnimationClip clip ? new[] { clip } : Array.Empty<AnimationClip>();
                    foreach (AnimationClip animation in clips.Where(c => c != null).Distinct())
                    foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(animation))
                    {
                        if (binding.propertyName != "m_IsActive" && binding.type?.FullName != BoneTypeName) continue;
                        Transform absolute = string.IsNullOrEmpty(binding.path) ? avatar.transform : avatar.transform.Find(binding.path);
                        Transform relative = string.IsNullOrEmpty(binding.path) ? component.transform : component.transform.Find(binding.path);
                        if (absolute != null) result.Add(absolute);
                        if (relative != null) result.Add(relative);
                    }
                }
            }
            return result;
        }

        internal static bool SameSettings(Component a, Component b)
        {
            using var left = new SerializedObject(a);
            using var right = new SerializedObject(b);
            var iterator = left.GetIterator();
            bool enter = true;
            bool hasCurve = false;
            while (iterator.Next(enter))
            {
                enter = false;
                // These identify the component, not its simulation settings.
                if (iterator.name.StartsWith("m_", StringComparison.Ordinal) || iterator.name == "rootTransform")
                    continue;
                SerializedProperty other = right.FindProperty(iterator.propertyPath);
                if (other == null || !SerializedProperty.DataEquals(iterator, other)) return false;
                if (iterator.propertyType == SerializedPropertyType.AnimationCurve &&
                    iterator.animationCurveValue != null && iterator.animationCurveValue.length > 0) hasCurve = true;
            }
            // AAO remaps curves by chain depth. Different structures must not share a copied curve.
            return !hasCurve || TreeShape(Target(a)) == TreeShape(Target(b));
        }

        private static string TreeShape(Transform root) => "(" + string.Join(",",
            root.Cast<Transform>().Select(TreeShape).OrderBy(s => s, StringComparer.Ordinal)) + ")";

        internal static void ValidateGenerated(GameObject avatar)
        {
            Type mergeType = FindType(MergeTypeName);
            if (mergeType == null) return;
            var markers = avatar.GetComponentsInChildren<ForKomadoTools.AvatarScale.ForKomadoPhysBoneMergeMarker>(true)
                .Where(m => m.GetComponent(mergeType) != null).ToArray();
            if (markers.Length == 0) return;
            var animated = AnimatedObjects(avatar);
            foreach (var marker in markers)
            {
                Component merge = marker.GetComponent(mergeType);
                if (merge == null) continue;
                if (marker.OutfitRoot == null || !marker.OutfitRoot.transform.IsChildOf(avatar.transform))
                    throw new InvalidOperationException("PhysBone統合の衣装参照が失われています。統合設定を解除して作り直してください。");
                foreach (object value in (IEnumerable)mergeType.GetProperty("PhysBones").GetValue(merge))
                {
                    if (!(value is Component bone) || bone == null) continue;
                    if (HasAnimatedAncestor(bone.transform, marker.OutfitRoot.transform, animated) ||
                        HasAnimatedAncestor(Target(bone), marker.OutfitRoot.transform, animated))
                        throw new InvalidOperationException("PhysBone統合の対象に個別ON/OFF等が追加されています: " + bone.name +
                            "。詳細設定からPhysBone統合を解除し、再判定してください。");
                }
            }
        }

        internal static string Apply(GameObject outfit, GameObject avatar)
        {
            Plan plan = Analyze(outfit, avatar); // Always rescan at the moment of applying.
            if (plan.Groups.Count == 0) return "新しく統合できるPhysBoneはありません（登録済みを除く）。";
            Undo.IncrementCurrentGroup();
            int undo = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Add AAO PhysBone Merges");
            try
            {
                foreach (List<Component> group in plan.Groups)
                {
                    // Keep the merged component under the original components' shared activation hierarchy.
                    Transform parent = group[0].transform;
                    while (group.Any(b => !b.transform.IsChildOf(parent))) parent = parent.parent;
                    var host = new GameObject("PhysBone統合 [for こまど] " + group[0].name);
                    Undo.RegisterCreatedObjectUndo(host, "Create AAO Merge PhysBone");
                    Undo.SetTransformParent(host.transform, parent, "Place AAO Merge PhysBone");
                    host.transform.localPosition = Vector3.zero;
                    host.transform.localRotation = Quaternion.identity;
                    host.transform.localScale = Vector3.one;
                    var marker = Undo.AddComponent<ForKomadoPhysBoneMergeMarker>(host);
                    marker.OutfitRoot = outfit;
                    Component merge = Undo.AddComponent(host, FindType(MergeTypeName));
                    merge.GetType().GetMethod("Initialize", new[] { typeof(int) }).Invoke(merge, new object[] { 1 });
                    Undo.RecordObject(merge, "Configure AAO Merge PhysBone");
                    object collection = merge.GetType().GetProperty("PhysBones").GetValue(merge);
                    var add = collection.GetType().GetMethod("Add");
                    foreach (Component bone in group) add.Invoke(collection, new object[] { bone });
                    using var settings = new SerializedObject(merge);
                    using var source = new SerializedObject(group[0]);
                    Required(settings, "makeParent").boolValue = false;
                    Required(settings, "endpointPositionConfig.override").intValue = 1; // Copy, never Clear.
                    Required(settings, "collidersConfig.override").intValue = 0; // Copy identical references.
                    Required(settings, "parameterConfig.value").stringValue = Required(source, "parameter").stringValue;
                    Required(settings, "isAnimatedConfig.value").boolValue = Required(source, "isAnimated").boolValue;
                    settings.ApplyModifiedProperties();
                    EditorUtility.SetDirty(merge);
                }
                EditorSceneManager.MarkSceneDirty(outfit.scene);
                Undo.CollapseUndoOperations(undo);
            }
            catch { Undo.RevertAllDownToGroup(undo); throw; }
            return $"{plan.Count}個 → {plan.Groups.Count}組のAAO統合設定を追加しました。";
        }

        private static SerializedProperty Required(SerializedObject data, string path) =>
            data.FindProperty(path) ?? throw new InvalidOperationException("このAAO/SDKの設定形式に対応していません: " + path);

        internal static int Remove(GameObject outfit)
        {
            if (outfit == null || EditorApplication.isPlayingOrWillChangePlaymode) return 0;
            int count = 0;
            Undo.IncrementCurrentGroup();
            int undo = Undo.GetCurrentGroup();
            foreach (var marker in outfit.GetComponentsInChildren<ForKomadoPhysBoneMergeMarker>(true))
            {
                if (marker.OutfitRoot != outfit) continue;
                Component merge = FindType(MergeTypeName) != null ? marker.GetComponent(FindType(MergeTypeName)) : null;
                if (merge != null) Undo.DestroyObjectImmediate(merge);
                GameObject host = marker.gameObject;
                Undo.DestroyObjectImmediate(marker);
                // User-added objects/components are retained.
                if (host.transform.childCount == 0 && host.GetComponents<Component>().Length == 1)
                    Undo.DestroyObjectImmediate(host);
                count++;
            }
            Undo.CollapseUndoOperations(undo);
            if (count > 0) EditorSceneManager.MarkSceneDirty(outfit.scene);
            return count;
        }
    }
}
