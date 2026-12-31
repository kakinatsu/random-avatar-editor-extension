using System.Collections.Generic;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Kakinatsu.VirtualPivot.Editor
{
    internal static class VirtualPivotSelection
    {
        internal static bool TryGet(out VirtualPivot[] pivots, out VirtualPivot active, out string reason)
        {
            pivots = System.Array.Empty<VirtualPivot>();
            active = null;
            reason = null;
            var selected = Selection.gameObjects;
            if (selected.Length == 0 || Selection.objects.Length != selected.Length)
            {
                reason = "Hierarchyで操作するGameObjectを選択してください。";
                return false;
            }
            var list = new List<VirtualPivot>();
            foreach (var go in selected)
            {
                if (!VirtualPivotOperations.CanEdit(go, out reason))
                {
                    reason = go.name + ": " + reason;
                    return false;
                }
                var pivot = go.GetComponent<VirtualPivot>();
                if (!pivot || !pivot.enabled)
                {
                    reason = go.name + (pivot ? "：Virtual Pivotを有効にしてください。" : "：右クリックの「アバター改変ツール詰め合わせ → 小物を動かす」で追加してください。");
                    return false;
                }
                list.Add(pivot);
                if (go == Selection.activeGameObject) active = pivot;
            }
            if (!active)
            {
                reason = "操作対象のGameObjectをアクティブにしてください。";
                return false;
            }
            pivots = list.ToArray();
            return true;
        }

        internal static VirtualPivot[] TopLevelTargets()
        {
            var transforms = Selection.transforms;
            var pivots = new VirtualPivot[transforms.Length];
            for (int i = 0; i < transforms.Length; i++) pivots[i] = transforms[i].GetComponent<VirtualPivot>();
            return pivots;
        }

        internal static Vector3 HandlePosition(VirtualPivot active, VirtualPivot[] selected)
        {
            if (selected.Length == 1 || Tools.pivotMode == PivotMode.Pivot)
                return active.transform.TransformPoint(active.localPivotPosition);
            return SelectionCenter(selected);
        }

        internal static Vector3 RotationHandlePosition(VirtualPivot active, VirtualPivot[] selected, MultipleRotationMode mode)
        {
            if (selected.Length > 1 && mode == MultipleRotationMode.Group) return SelectionCenter(selected);
            return active.transform.TransformPoint(active.localPivotPosition);
        }

        internal static Quaternion HandleRotation(VirtualPivot active)
        {
            return Tools.pivotRotation == PivotRotation.Local ? active.transform.rotation : Quaternion.identity;
        }

        internal static Vector3 SelectionCenter(VirtualPivot[] selected)
        {
            // Geometry stays in place when its virtual origin changes. Keep Unity's native
            // bounds calculation; substitute the virtual origins only for its empty selection fallback.
            foreach (var pivot in selected)
            {
                foreach (var t in pivot.GetComponentsInChildren<Transform>())
                {
                    if (!t.gameObject.activeInHierarchy) continue;
                    if (t.GetComponent<Renderer>() || t.GetComponent<Collider>() || t.GetComponent<Collider2D>() ||
                        t.GetComponent<MeshFilter>() || t.GetComponent<Terrain>() || t is RectTransform)
                        return InternalEditorUtility.CalculateSelectionBounds(true, false).center;
                }
            }
            var bounds = new Bounds(selected[0].transform.TransformPoint(selected[0].localPivotPosition), Vector3.zero);
            for (int i = 1; i < selected.Length; i++)
                bounds.Encapsulate(selected[i].transform.TransformPoint(selected[i].localPivotPosition));
            return bounds.center;
        }
    }
}
