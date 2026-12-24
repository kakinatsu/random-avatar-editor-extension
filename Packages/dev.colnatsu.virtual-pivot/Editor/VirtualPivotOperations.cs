using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Kakinatsu.VirtualPivot.Editor
{
    internal static class VirtualPivotOperations
    {
        internal static bool CanEdit(GameObject go, out string reason)
        {
            reason = null;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                reason = "Virtual Pivot is available in Edit Mode only.";
            else if (!go || !go.scene.IsValid() || !go.scene.isLoaded || EditorUtility.IsPersistent(go))
                reason = "Select GameObjects in a loaded scene. Prefab Assets are not supported.";
            else if (PrefabStageUtility.GetPrefabStage(go) != null)
                reason = "Prefab Mode is not supported. Select an instance in the scene.";
            else if ((go.hideFlags & HideFlags.NotEditable) != 0 || (go.transform.hideFlags & HideFlags.NotEditable) != 0)
                reason = "This object is not editable.";
            else if (Mathf.Abs(go.transform.localToWorldMatrix.determinant) < 1e-12f)
                reason = "The Transform has a zero or near-zero scale. Restore its scale before editing the Pivot.";
            return reason == null;
        }

        internal static Vector3 InitialLocalPivot(Transform target)
        {
            var renderers = target.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return Vector3.zero;
            var bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            return target.InverseTransformPoint(bounds.center);
        }

        internal static VirtualPivot Add(GameObject go)
        {
            if (!CanEdit(go, out var reason)) throw new System.InvalidOperationException(reason);
            var existing = go.GetComponent<VirtualPivot>();
            if (existing) return existing;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Add Virtual Pivot");
            var pivot = AddSettings(go);
            Undo.CollapseUndoOperations(group);
            return pivot;
        }

        internal static VirtualPivot[] AddMany(GameObject[] objects, out string[] skipped)
        {
            var pending = new List<GameObject>();
            var reasons = new List<string>();
            var seen = new HashSet<GameObject>();
            foreach (var go in objects)
            {
                if (!go || !seen.Add(go)) continue;
                if (!CanEdit(go, out var reason)) reasons.Add(go.name + ": " + reason);
                else if (!go.GetComponent<VirtualPivot>()) pending.Add(go);
            }
            skipped = reasons.ToArray();
            if (pending.Count == 0) return System.Array.Empty<VirtualPivot>();

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Add Virtual Pivots");
            var added = new List<VirtualPivot>();
            try
            {
                foreach (var go in pending) added.Add(AddSettings(go));
            }
            finally { Undo.CollapseUndoOperations(group); }
            return added.ToArray();
        }

        private static VirtualPivot AddSettings(GameObject go)
        {
            var pivot = Undo.AddComponent<VirtualPivot>(go);
            Undo.RecordObject(pivot, "Initialize Virtual Pivot");
            pivot.localPivotPosition = InitialLocalPivot(go.transform);
            SaveChange(pivot);
            return pivot;
        }

        internal static void SetPivotWorldPosition(VirtualPivot pivot, Vector3 worldPosition)
        {
            pivot.localPivotPosition = pivot.transform.InverseTransformPoint(worldPosition);
        }

        internal static void MovePivotTo(VirtualPivot pivot, Vector3 worldPosition)
        {
            pivot.transform.position += worldPosition - pivot.transform.TransformPoint(pivot.localPivotPosition);
        }

        internal static void RotateAroundPivot(VirtualPivot pivot, Quaternion rotation, Vector3 fixedWorldPivot)
        {
            var transform = pivot.transform;
            transform.rotation = rotation;
            // Recompute through TransformPoint: includes parent transforms and non-uniform scale.
            transform.position += fixedWorldPivot - transform.TransformPoint(pivot.localPivotPosition);
        }

        internal static void SaveChange(Object obj)
        {
            if (PrefabUtility.IsPartOfPrefabInstance(obj))
                PrefabUtility.RecordPrefabInstancePropertyModifications(obj);
            EditorUtility.SetDirty(obj);
        }
    }
}
