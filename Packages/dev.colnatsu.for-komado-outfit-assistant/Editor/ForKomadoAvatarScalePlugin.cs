using System.Collections.Generic;
using System.Linq;
using ForKomadoTools.AvatarScale;
using nadena.dev.ndmf;
using UnityEngine;

[assembly: ExportsPlugin(typeof(ForKomadoTools.AvatarScale.Editor.ForKomadoAvatarScalePlugin))]

namespace ForKomadoTools.AvatarScale.Editor
{
    public sealed class ForKomadoAvatarScalePlugin : Plugin<ForKomadoAvatarScalePlugin>
    {
        public override string DisplayName => "for こまど お着替えアシスト";

        protected override void Configure()
        {
            InPhase(BuildPhase.Generating)
                .BeforePlugin("nadena.dev.modular-avatar")
                // Avatar Menu Creator reads the icons, so they have to be ready before it runs.
                .Run("Render outfit menu icons",
                    context => ForKomadoOutfitMenuUtility.RenderIconsForBuild(context.AvatarRootObject))
                .BeforePlugin("net.narazaka.vrchat.avatar-menu-creater-for-ma")
                .Then.Run("Apply non-destructive outfit settings", ApplySettings)
                .PreviewingWith(
                    new ForKomadoAvatarScalePreview(),
                    new ForKomadoMaterialSettingsPreview());

            // Deduplicate only after tools which bake or mutate textures have finished.
            InPhase(BuildPhase.Optimizing)
                .AfterPlugin("nadena.dev.modular-avatar")
                .AfterPlugin("com.anatawa12.avatar-optimizer")
                .AfterPlugin("net.rs64.tex-trans-tool")
                .AfterPlugin("net.rs64.reina-s-liltoon-ndmf-utility")
                .Run("Share identical imported textures", ForKomadoTextureShareUtility.Apply)
                .Then.Run("Measure optimized avatar", ForKomadoOptimizationReport.Finish);
        }

        private static void ApplySettings(BuildContext context)
        {
            ForKomadoOptimizationReport.Capture(context);
            ForKomadoOptimizationUtility.ValidateTexturesForBuild(context.AvatarRootObject);
            ForKomadoTextureShareUtility.Capture(context);
            ForKomadoPhysBoneMergeUtility.ValidateGenerated(context.AvatarRootObject);
            ForKomadoAtlasUtility.ValidateGenerated(context.AvatarRootObject);
            ApplyScaleSettings(context);
            ApplyMaterialSettings(context);
            // Validation needs the ownership markers. Remove them from the build clone only afterwards,
            // before AAO's Optimizing phase inspects unknown components and their references.
            RemoveEditorOnlyMarkers(context.AvatarRootObject);
        }

        internal static void RemoveEditorOnlyMarkers(GameObject buildAvatarRoot)
        {
            // INDMFEditorOnly strips these eventually, but that is too late for AAO's analysis.
            // Never remove their GameObjects, native AAO/TTT settings, or another tool's editor-only tags.
            MonoBehaviour[] markers = buildAvatarRoot.GetComponentsInChildren<MonoBehaviour>(true)
                .Where(component => component is ForKomadoOutfitMenuMarker ||
                                    component is ForKomadoPhysBoneMergeMarker ||
                                    component is ForKomadoAtlasMarker ||
                                    component is ForKomadoOptimizationMarker)
                .ToArray();
            foreach (MonoBehaviour marker in markers)
            {
                if (marker != null)
                {
                    Object.DestroyImmediate(marker);
                }
            }
        }

        private static void ApplyScaleSettings(BuildContext context)
        {
            ForKomadoAvatarScaleSettings[] settings =
                context.AvatarRootObject.GetComponentsInChildren<ForKomadoAvatarScaleSettings>(true);

            foreach (ForKomadoAvatarScaleSettings setting in settings)
            {
                // Inactive outfit objects can be enabled by an avatar menu later, so they
                // still need build-time conversion. A disabled settings component opts out
                // of conversion, but it must still be removed from the build avatar.
                if (setting == null)
                {
                    continue;
                }

                if (!setting.enabled)
                {
                    Object.DestroyImmediate(setting);
                    continue;
                }

                Transform target = setting.transform;
                float multiplier = setting.Multiplier;

                target.localScale *= multiplier;
                Object.DestroyImmediate(setting);
            }
        }

        private static void ApplyMaterialSettings(BuildContext context)
        {
            ForKomadoMaterialMatchSettings[] settingsComponents =
                context.AvatarRootObject
                    .GetComponentsInChildren<ForKomadoMaterialMatchSettings>(true)
                    .OrderBy(settings => GetHierarchyDepth(settings.transform))
                    .ToArray();
            var globalReplacements =
                new Dictionary<(Material, Material, bool, bool), Material>();

            foreach (ForKomadoMaterialMatchSettings settings in settingsComponents)
            {
                if (settings == null)
                {
                    continue;
                }

                if (!settings.enabled)
                {
                    Object.DestroyImmediate(settings);
                    continue;
                }

                Material source = settings.SourceMaterial;
                var selected = new HashSet<Material>(
                    settings.TargetMaterials.Where(material => material != null));
                if (source == null || selected.Count == 0 ||
                    (!settings.CopyShadow && !settings.CopyOutline))
                {
                    Object.DestroyImmediate(settings);
                    continue;
                }

                Renderer[] renderers = settings.GetComponentsInChildren<Renderer>(true)
                    .Where(renderer => renderer is MeshRenderer || renderer is SkinnedMeshRenderer)
                    .Where(renderer => ForKomadoMaterialSettingsUtility.IsOwnedBySettings(renderer, settings))
                    .ToArray();
                foreach (Renderer renderer in renderers)
                {
                    Material[] materials = renderer.sharedMaterials;
                    bool changed = false;
                    for (int index = 0; index < materials.Length; index++)
                    {
                        Material original = materials[index];
                        if (original == null || !selected.Contains(original))
                        {
                            continue;
                        }

                        var replacementKey = (
                            original,
                            source,
                            settings.CopyShadow,
                            settings.CopyOutline);
                        if (!globalReplacements.TryGetValue(replacementKey, out Material replacement))
                        {
                            replacement = ForKomadoMaterialSettingsUtility.CreateMatchedMaterial(
                                source,
                                original,
                                settings.CopyShadow,
                                settings.CopyOutline,
                                out _);
                            if (replacement != null)
                            {
                                globalReplacements[replacementKey] = replacement;
                                // Multiple differently configured clones may legitimately
                                // originate from the same material. Register every clone so
                                // downstream MA material operations can resolve its origin.
                                ObjectRegistry.RegisterReplacedObject(original, replacement);
                            }
                        }

                        if (replacement != null)
                        {
                            materials[index] = replacement;
                            changed = true;
                        }
                    }

                    if (changed)
                    {
                        renderer.sharedMaterials = materials;
                    }
                }

                Object.DestroyImmediate(settings);
            }
        }

        private static int GetHierarchyDepth(Transform transform)
        {
            int depth = 0;
            while (transform != null)
            {
                depth++;
                transform = transform.parent;
            }

            return depth;
        }
    }
}
