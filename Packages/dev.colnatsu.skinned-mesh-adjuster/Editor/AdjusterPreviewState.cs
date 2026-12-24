using System.Runtime.CompilerServices;
using UnityEditor;
using UnityEngine;
using Settings = Kakinatsu.SkinnedMeshAdjuster.SkinnedMeshAdjuster;

namespace Kakinatsu.SkinnedMeshAdjuster.Editor
{
    internal static class AdjusterPreviewState
    {
        private sealed class State { internal object owner; internal Matrix4x4 frame; internal string issue; internal System.Func<Adjustment, string> validate; }
        private static readonly ConditionalWeakTable<Settings, State> States = new ConditionalWeakTable<Settings, State>();
        internal static void Set(Settings settings, object owner, Matrix4x4 frame, string issue = null, System.Func<Adjustment, string> validate = null)
        {
            if (!settings) return;
            var state = States.GetValue(settings, _ => new State());
            var changed = state.issue != issue;
            state.owner = owner; state.frame = frame; state.issue = issue; state.validate = validate;
            if (changed) UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }
        internal static void Clear(Settings settings, object owner)
        {
            if (!ReferenceEquals(settings, null) && States.TryGetValue(settings, out var state) && ReferenceEquals(state.owner, owner))
            { States.Remove(settings); UnityEditorInternal.InternalEditorUtility.RepaintAllViews(); }
        }
        internal static string Issue(Settings settings) => settings && States.TryGetValue(settings, out var state) ? state.issue : null;
        internal static string Validate(Settings settings, Adjustment value) => settings && States.TryGetValue(settings, out var state) ? state.validate?.Invoke(value) : null;
        internal static Matrix4x4 Frame(Settings settings) => settings && States.TryGetValue(settings, out var state) && state.issue == null ? state.frame : settings.referenceBone.localToWorldMatrix;
        internal static Quaternion Rotation(Settings settings) => Quaternion.LookRotation(Frame(settings).GetColumn(2), Frame(settings).GetColumn(1));
    }
}
