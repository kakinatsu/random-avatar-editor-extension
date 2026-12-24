using UnityEditor;
using UnityEngine;

namespace Kakinatsu.VirtualPivot.Editor
{
    // One snapshot per top-level target. Descendants selected alongside a parent follow it once.
    internal sealed class VirtualPivotDrag
    {
        private struct State
        {
            internal VirtualPivot Pivot;
            internal Vector3 Position;
            internal Quaternion Rotation;
            internal Quaternion LocalRotation;
            internal Vector3 WorldPivot;
        }

        private readonly State[] states;
        private readonly bool groupCenter;
        private readonly bool individualLocal;
        internal Vector3 MoveHandlePosition { get; }
        internal Vector3 HandlePosition { get; }
        internal Quaternion HandleRotation { get; }
        internal Object[] UndoTargets { get; }

        internal VirtualPivotDrag(VirtualPivot active, VirtualPivot[] selected, VirtualPivot[] operated)
        {
            MoveHandlePosition = VirtualPivotSelection.HandlePosition(active, selected);
            var mode = VirtualPivotProjectSettings.RotationMode;
            HandlePosition = VirtualPivotSelection.RotationHandlePosition(active, selected, mode);
            HandleRotation = VirtualPivotSelection.HandleRotation(active);
            groupCenter = selected.Length > 1 && mode == MultipleRotationMode.Group;
            individualLocal = !groupCenter && Tools.pivotRotation == PivotRotation.Local;
            states = new State[operated.Length];
            UndoTargets = new Object[operated.Length];
            for (int i = 0; i < operated.Length; i++)
            {
                var pivot = operated[i];
                states[i] = new State { Pivot = pivot, Position = pivot.transform.position,
                    Rotation = pivot.transform.rotation, LocalRotation = pivot.transform.localRotation,
                    WorldPivot = pivot.transform.TransformPoint(pivot.localPivotPosition) };
                UndoTargets[i] = pivot.transform;
            }
        }

        internal void MoveTo(Vector3 handlePosition)
        {
            var delta = handlePosition - MoveHandlePosition;
            foreach (var state in states)
            {
                state.Pivot.transform.position = state.Position + delta;
                VirtualPivotOperations.SaveChange(state.Pivot.transform);
            }
        }

        internal void RotateTo(Quaternion handleRotation)
        {
            var localDelta = Quaternion.Inverse(HandleRotation) * handleRotation;
            var worldDelta = handleRotation * Quaternion.Inverse(HandleRotation);
            localDelta.ToAngleAxis(out var angle, out var axis);
            foreach (var state in states)
            {
                var transform = state.Pivot.transform;
                transform.localRotation = state.LocalRotation;
                // Use the same native world-axis rotation as RotateTool. This also preserves
                // Unity's handling of non-uniform / negative parent scales.
                transform.Rotate(individualLocal ? state.Rotation * axis : HandleRotation * axis, angle, Space.World);
                var worldPivot = groupCenter
                    ? HandlePosition + worldDelta * (state.WorldPivot - HandlePosition)
                    : state.WorldPivot;
                transform.position += worldPivot - transform.TransformPoint(state.Pivot.localPivotPosition);
                VirtualPivotOperations.SaveChange(transform);
            }
        }
    }
}
