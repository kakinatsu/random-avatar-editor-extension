using nadena.dev.ndmf;
using UnityEngine;

[assembly: ExportsPlugin(typeof(Kakinatsu.VirtualPivot.Build.VirtualPivotPlugin))]

namespace Kakinatsu.VirtualPivot.Build
{
    public sealed class VirtualPivotPlugin : Plugin<VirtualPivotPlugin>
    {
        public override string QualifiedName => "com.kakinatsu.virtual-pivot";
        public override string DisplayName => "Virtual Pivot";

        protected override void Configure()
        {
            InPhase(BuildPhase.Generating).Run("Remove Virtual Pivot settings", context =>
            {
                // The framework supplies the build avatar, never search the editing scene.
                RemoveSettings(context.AvatarRootObject);
            });
        }

        internal static void RemoveSettings(GameObject buildAvatar)
        {
            foreach (var pivot in buildAvatar.GetComponentsInChildren<VirtualPivot>(true))
                Object.DestroyImmediate(pivot);
        }
    }
}
