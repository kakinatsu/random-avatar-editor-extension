using System;
using System.Collections.Generic;
using nadena.dev.modular_avatar.core;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace COLCOLCOLCOL.MAFloorAdjusterAuto
{
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [AddComponentMenu("")] // 古いバージョンで適用したアバター用。今は適用時に取り除く
    public sealed class AutoMAFloorAdjuster : MonoBehaviour, IEditorOnly
    {
        [Tooltip("無効なオブジェクトや Renderer のメッシュも床位置の計算に含めます")]
        public bool includeInactiveMeshes;

#if UNITY_EDITOR
        private const string AppliedObjectName = "MA Floor Adjuster Auto";
        // 1.2.0-alpha.1までの名前。適用済みのアバターを見分けるために残す
        private const string OldAppliedObjectName = "COLCOLCOLCOL Floor Adjuster";
        [NonSerialized] private bool _queued;

        private void OnEnable() => QueueRecalculate();
        private void OnTransformParentChanged() => QueueRecalculate();

        private void OnValidate() => QueueRecalculate();

        private void QueueRecalculate()
        {
            if (_queued || EditorApplication.isPlayingOrWillChangePlaymode ||
                PrefabUtility.IsPartOfPrefabAsset(gameObject)) return;

            _queued = true;
            EditorApplication.delayCall += () =>
            {
                _queued = false;
                if (this == null || EditorApplication.isPlayingOrWillChangePlaymode ||
                    PrefabUtility.IsPartOfPrefabAsset(gameObject)) return;

                var avatar = GetComponentInParent<VRCAvatarDescriptor>(true);
                if (avatar == null) return;
                if (!IsCompatible(avatar, out var incompatibility))
                {
                    var skeletalType = FindSkeletalType();
                    if (skeletalType == null || GetComponent(skeletalType) == null)
                    {
                        Debug.LogWarning("MA Floor Adjuster Auto: " + incompatibility, avatar);
                        gameObject.SetActive(false);
                        return;
                    }
                }
                if (TryGetLowestMeshY(avatar, includeInactiveMeshes, out var y, out _))
                    SetFloorY(transform, avatar, y);
            };
        }

        public static bool IsCompatible(VRCAvatarDescriptor avatar, out string reason)
        {
            var animator = avatar != null ? avatar.GetComponent<Animator>() : null;
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
            {
                reason = "Humanoid Animator is required";
                return false;
            }

            Transform hips;
            try { hips = animator.GetBoneTransform(HumanBodyBones.Hips); }
            catch (Exception) { hips = null; }
            if (hips == null)
            {
                reason = "Humanoid Hips bone is required";
                return false;
            }

            var description = animator.avatar.humanDescription;
            string hipBoneName = null;
            foreach (var bone in description.human)
            {
                if (bone.humanName == "Hips")
                {
                    hipBoneName = bone.boneName;
                    break;
                }
            }

            if (string.IsNullOrEmpty(hipBoneName))
            {
                reason = "Humanoid Hips mapping is required";
                return false;
            }

            foreach (var skeletonBone in description.skeleton)
            {
                if (skeletonBone.name != hipBoneName) continue;
                if (Vector3.Distance(skeletonBone.position, hips.localPosition) > 0.05f)
                {
                    reason = "MA Floor Adjuster \u304c\u9aa8\u306e\u5ea7\u6a19\u3092\u7834\u58ca\u3059\u308b\u53ef\u80fd\u6027\u304c\u3042\u308a\u307e\u3059 (Humanoid Hips \u306e\u5ea7\u6a19\u7cfb\u304c\u4e0d\u4e00\u81f4)";
                    return false;
                }

                reason = null;
                return true;
            }

            reason = "Humanoid Hips skeleton is required";
            return false;
        }

        private static Type FindSkeletalType()
        {
            const string fullName = "Narazaka.VRChat.FloorAdjuster.SkeletalFloorAdjuster";
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(fullName, false);
                if (type != null && typeof(MonoBehaviour).IsAssignableFrom(type))
                    return type;
            }
            return null;
        }

        public static bool TryGetLowestMeshY(VRCAvatarDescriptor avatar, bool includeInactive,
            out float lowestY, out int meshCount)
        {
            lowestY = float.PositiveInfinity;
            meshCount = 0;
            var vertices = new List<Vector3>();
            var baked = new Mesh();

            try
            {
                foreach (var renderer in avatar.GetComponentsInChildren<Renderer>(true))
                {
                    if (renderer.GetComponentInParent<VRCAvatarDescriptor>(true) != avatar) continue;
                    if (!includeInactive && (!renderer.gameObject.activeInHierarchy || !renderer.enabled)) continue;

                    Mesh mesh;
                    if (renderer is SkinnedMeshRenderer skin)
                    {
                        if (skin.sharedMesh == null) continue;
                        try
                        {
                            skin.BakeMesh(baked, true);
                            mesh = baked;
                        }
                        catch (Exception)
                        {
                            mesh = skin.sharedMesh;
                        }
                    }
                    else if (renderer is MeshRenderer)
                    {
                        var filter = renderer.GetComponent<MeshFilter>();
                        mesh = filter != null ? filter.sharedMesh : null;
                    }
                    else continue;

                    if (mesh == null || mesh.vertexCount == 0) continue;
                    meshCount++;
                    vertices.Clear();
                    try
                    {
                        mesh.GetVertices(vertices);
                        var matrix = renderer.localToWorldMatrix;
                        foreach (var vertex in vertices)
                        {
                            var y = matrix.MultiplyPoint3x4(vertex).y;
                            if (y < lowestY) lowestY = y;
                        }
                    }
                    catch (Exception)
                    {
                        // Read/Write が無効なメッシュでは Renderer の境界を使う。
                        if (renderer.bounds.min.y < lowestY) lowestY = renderer.bounds.min.y;
                    }
                }
            }
            finally
            {
                DestroyImmediate(baked);
            }

            return meshCount > 0 && !float.IsInfinity(lowestY) && !float.IsNaN(lowestY);
        }

        public static bool Apply(VRCAvatarDescriptor avatar, GameObject template,
            bool includeInactive, out string result)
        {
            if (avatar == null || template == null)
            {
                result = "アバターまたはプレハブがありません";
                return false;
            }

            var maCompatible = IsCompatible(avatar, out var incompatibility);
            var skeletalType = FindSkeletalType();
            if (!maCompatible)
            {
                var animator = avatar.GetComponent<Animator>();
                if (animator == null || animator.avatar == null || !animator.avatar.isHuman ||
                    skeletalType == null)
                {
                    result = incompatibility + " / Floor Adjuster 1.1.2+ required";
                    return false;
                }
            }

            if (!TryGetLowestMeshY(avatar, includeInactive, out var y, out var count))
            {
                result = "判定できるメッシュがありません";
                return false;
            }

            var owned = GetToolObjects(avatar, skeletalType);
            if (owned.Count > 1)
            {
                result = "このツールの Floor Adjuster が複数あります。解除してから適用してください";
                return false;
            }
            var target = owned.Count == 1 ? owned[0] : null;
            if (target != null && (target == avatar.gameObject || !HasOnlyToolComponents(target, skeletalType)))
            {
                result = "Floor Adjuster のオブジェクトに別の部品や子があります。解除してから適用してください";
                return false;
            }

            foreach (var adjuster in avatar.GetComponentsInChildren<ModularAvatarFloorAdjuster>(true))
            {
                if (adjuster.GetComponentInParent<VRCAvatarDescriptor>(true) != avatar) continue;
                if (adjuster.gameObject != target)
                {
                    result = "既存の MA Floor Adjuster があります";
                    return false;
                }
            }
            if (skeletalType != null)
            {
                foreach (var adjuster in avatar.GetComponentsInChildren(skeletalType, true))
                {
                    if (adjuster.GetComponentInParent<VRCAvatarDescriptor>(true) != avatar) continue;
                    if (adjuster.gameObject != target)
                    {
                        result = "既存の Floor Adjuster (by skeleton) があります";
                        return false;
                    }
                }
            }

            Undo.IncrementCurrentGroup();
            var undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Apply MA Floor Adjuster Auto");
            try
            {
                if (target == null)
                {
                    target = PrefabUtility.InstantiatePrefab(template, avatar.transform) as GameObject;
                    if (target == null)
                    {
                        result = "プレハブを配置できませんでした";
                        return false;
                    }
                    Undo.RegisterCreatedObjectUndo(target, "Add Floor Adjuster");
                    if (target.GetComponent<ModularAvatarFloorAdjuster>() == null ||
                        !HasOnlyToolComponents(target, skeletalType))
                    {
                        Undo.DestroyObjectImmediate(target);
                        result = "付属プレハブの構成が正しくありません";
                        return false;
                    }
                }

                var ma = target.GetComponent<ModularAvatarFloorAdjuster>();
                var skeletal = skeletalType != null ? target.GetComponent(skeletalType) : null;
                Behaviour chosen;
                if (maCompatible)
                {
                    chosen = ma != null ? ma : Undo.AddComponent<ModularAvatarFloorAdjuster>(target);
                    if (skeletal != null) Undo.DestroyObjectImmediate(skeletal);
                }
                else
                {
                    chosen = (Behaviour)(skeletal != null ? skeletal : Undo.AddComponent(target, skeletalType));
                    if (ma != null) Undo.DestroyObjectImmediate(ma);
                }

                Undo.RecordObject(target, "Set Floor Adjuster object");
                target.name = AppliedObjectName;
                target.SetActive(true);
                PrefabUtility.RecordPrefabInstancePropertyModifications(target);
                EditorUtility.SetDirty(target);
                if (!chosen.enabled)
                {
                    Undo.RecordObject(chosen, "Enable Floor Adjuster");
                    chosen.enabled = true;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(chosen);
                    EditorUtility.SetDirty(chosen);
                }
                SetFloorY(target.transform, avatar, y);

                // Convert older instances, retaining only the actual selected adjuster.
                foreach (var helper in target.GetComponents<AutoMAFloorAdjuster>())
                    Undo.DestroyObjectImmediate(helper);

                result = $"Y={y:F4} / {count} meshes / {(maCompatible ? "MA" : "by skeleton")}";
                return true;
            }
            finally
            {
                Undo.CollapseUndoOperations(undoGroup);
            }
        }

        private static List<GameObject> GetToolObjects(VRCAvatarDescriptor avatar, Type skeletalType)
        {
            var objects = new List<GameObject>();
            foreach (var candidate in avatar.GetComponentsInChildren<Transform>(true))
            {
                if (candidate.GetComponentInParent<VRCAvatarDescriptor>(true) != avatar) continue;
                var go = candidate.gameObject;
                var legacy = go.GetComponent<AutoMAFloorAdjuster>() != null;
                var namedAdjuster = candidate != avatar.transform &&
                    (go.name == AppliedObjectName || go.name == OldAppliedObjectName) &&
                    (go.GetComponent<ModularAvatarFloorAdjuster>() != null ||
                     (skeletalType != null && go.GetComponent(skeletalType) != null));
                if (legacy || namedAdjuster) objects.Add(go);
            }
            return objects;
        }

        private static bool HasOnlyToolComponents(GameObject go, Type skeletalType)
        {
            return go.transform.childCount == 0 && Array.TrueForAll(go.GetComponents<Component>(),
                component => component is Transform || component is AutoMAFloorAdjuster ||
                    component is ModularAvatarFloorAdjuster ||
                    (component != null && skeletalType != null && component.GetType() == skeletalType));
        }

        public static bool Remove(VRCAvatarDescriptor avatar, out string result)
        {
            if (avatar == null)
            {
                result = "アバターがありません";
                return false;
            }

            var skeletalType = FindSkeletalType();
            var objects = GetToolObjects(avatar, skeletalType);
            Undo.IncrementCurrentGroup();
            var undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Remove MA Floor Adjuster Auto");
            try
            {
                foreach (var go in objects)
                {
                    if (go != avatar.gameObject && HasOnlyToolComponents(go, skeletalType))
                    {
                        Undo.DestroyObjectImmediate(go);
                    }
                    else
                    {
                        foreach (var helper in go.GetComponents<AutoMAFloorAdjuster>())
                            Undo.DestroyObjectImmediate(helper);
                        foreach (var adjuster in go.GetComponents<ModularAvatarFloorAdjuster>())
                            Undo.DestroyObjectImmediate(adjuster);
                        if (skeletalType != null)
                            foreach (var adjuster in go.GetComponents(skeletalType))
                                Undo.DestroyObjectImmediate(adjuster);
                    }
                }
            }
            finally
            {
                Undo.CollapseUndoOperations(undoGroup);
            }

            result = objects.Count > 0 ? $"{objects.Count}個の自動 Floor Adjuster を解除" :
                "このツールが追加した Floor Adjuster はありません";
            return objects.Count > 0;
        }

        private static void SetFloorY(Transform floor, VRCAvatarDescriptor avatar, float y)
        {
            var target = new Vector3(avatar.transform.position.x, y, avatar.transform.position.z);
            if ((floor.position - target).sqrMagnitude < 0.00000001f) return;
            Undo.RecordObject(floor, "Position Floor Adjuster");
            floor.position = target;
            PrefabUtility.RecordPrefabInstancePropertyModifications(floor);
            EditorUtility.SetDirty(floor);
        }
#endif
    }
}
