using nadena.dev.ndmf;

[assembly: ExportsPlugin(typeof(Kakinatsu.VirtualPivot.Tests.BuildOrderProbe))]

namespace Kakinatsu.VirtualPivot.Tests
{
    // Test assembly only: observe the actual pipeline immediately before AAO.
    public sealed class BuildOrderProbe : Plugin<BuildOrderProbe>
    {
        internal static bool Enabled;
        internal static int SettingsBeforeAao;
        protected override void Configure()
        {
            InPhase(BuildPhase.Optimizing).BeforePlugin("com.anatawa12.avatar-optimizer")
                .Run("Verify Virtual Pivot cleanup order", context =>
                {
                    if (Enabled)
                        SettingsBeforeAao = context.AvatarRootObject.GetComponentsInChildren<VirtualPivot>(true).Length;
                });
        }
    }
}
