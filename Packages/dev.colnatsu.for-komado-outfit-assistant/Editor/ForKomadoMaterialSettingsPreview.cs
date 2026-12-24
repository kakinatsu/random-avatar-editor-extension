using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using ForKomadoTools.AvatarScale;
using nadena.dev.ndmf.preview;
using UnityEngine;

namespace ForKomadoTools.AvatarScale.Editor
{
    internal sealed class ForKomadoMaterialSettingsPreview : IRenderFilter
    {
        private static readonly TogglablePreviewNode EnableNode = TogglablePreviewNode.Create(
            () => "for こまど お着替えアシスト 影・輪郭線",
            "jp.colcolcolcol.for-komado-outfit-assistant/MaterialSettingsPreview",
            true);

        internal static bool PreviewEnabled => EnableNode.IsEnabled.Value;

        internal static void SetPreviewEnabled(bool enabled)
        {
            if (EnableNode.IsEnabled.Value != enabled)
            {
                EnableNode.IsEnabled.Value = enabled;
            }
        }

        public bool CanEnableRenderers => false;
        public bool StrictRenderGroup => false;

        public IEnumerable<TogglablePreviewNode> GetPreviewControlNodes()
        {
            yield return EnableNode;
        }

        public bool IsEnabled(ComputeContext context)
        {
            return context.Observe(EnableNode.IsEnabled);
        }

        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context)
        {
            var groups = ImmutableList.CreateBuilder<RenderGroup>();
            foreach (GameObject avatarRoot in context.GetAvatarRoots())
            {
                if (!context.ActiveInHierarchy(avatarRoot))
                {
                    continue;
                }

                ForKomadoMaterialMatchSettings[] settingsComponents =
                    context.GetComponentsInChildren<ForKomadoMaterialMatchSettings>(avatarRoot, true);
                foreach (ForKomadoMaterialMatchSettings settings in settingsComponents)
                {
                    if (settings == null || !context.ActiveAndEnabled(settings))
                    {
                        continue;
                    }

                    context.Observe(settings);
                    if (settings.BodyRenderer != null)
                    {
                        context.Observe(settings.BodyRenderer);
                    }

                    Material source = settings.SourceMaterial;
                    if (source == null || (!settings.CopyShadow && !settings.CopyOutline))
                    {
                        continue;
                    }

                    context.Observe(source);
                    var selected = new HashSet<Material>(
                        settings.TargetMaterials.Where(material => material != null));
                    foreach (Material material in selected)
                    {
                        context.Observe(material);
                    }

                    if (selected.Count == 0)
                    {
                        continue;
                    }

                    Renderer[] renderers = context
                        .GetComponentsInChildren<Renderer>(settings.gameObject, true)
                        .Where(renderer => renderer is MeshRenderer || renderer is SkinnedMeshRenderer)
                        .Where(renderer =>
                            ForKomadoMaterialSettingsUtility.IsOwnedBySettings(renderer, settings))
                        .Where(renderer =>
                        {
                            context.Observe(renderer);
                            return renderer.sharedMaterials.Any(selected.Contains);
                        })
                        .ToArray();
                    if (renderers.Length == 0)
                    {
                        continue;
                    }

#if FOR_KOMADO_NDMF_WITHDATA_COMPARER
                    groups.Add(RenderGroup.For(renderers).WithData(settings, (left, right) => left == right));
#else
                    groups.Add(RenderGroup.For(renderers).WithData(settings));
#endif
                }
            }

            return groups.ToImmutable();
        }

        public Task<IRenderFilterNode> Instantiate(
            RenderGroup group,
            IEnumerable<(Renderer, Renderer)> proxyPairs,
            ComputeContext context)
        {
            return Task.FromResult<IRenderFilterNode>(
                new ForKomadoMaterialSettingsPreviewNode(group, proxyPairs, context));
        }
    }

    internal sealed class ForKomadoMaterialSettingsPreviewNode : IRenderFilterNode
    {
        private readonly List<Material> _createdMaterials = new();
        private readonly Dictionary<Renderer, Dictionary<int, Material>> _replacementsByRenderer =
            new();

        internal ForKomadoMaterialSettingsPreviewNode(
            RenderGroup group,
            IEnumerable<(Renderer, Renderer)> proxyPairs,
            ComputeContext context)
        {
            ForKomadoMaterialMatchSettings settings = group.GetData<ForKomadoMaterialMatchSettings>();
            context.Observe(settings);
            if (settings.BodyRenderer != null)
            {
                context.Observe(settings.BodyRenderer);
            }

            Material source = settings.SourceMaterial;
            if (source == null)
            {
                return;
            }

            context.Observe(source);
            var selected = new HashSet<Material>(
                settings.TargetMaterials.Where(material => material != null));
            var replacements = new Dictionary<(Material, Material), Material>();

            foreach ((Renderer original, Renderer proxy) in proxyPairs)
            {
                if (original == null || proxy == null)
                {
                    continue;
                }

                context.Observe(original);
                Material[] originalMaterials = original.sharedMaterials;
                Material[] proxyMaterials = proxy.sharedMaterials;
                int slotCount = Mathf.Min(originalMaterials.Length, proxyMaterials.Length);
                for (int index = 0; index < slotCount; index++)
                {
                    Material originalMaterial = originalMaterials[index];
                    Material proxyMaterial = proxyMaterials[index];
                    if (originalMaterial == null || proxyMaterial == null ||
                        !selected.Contains(originalMaterial))
                    {
                        continue;
                    }

                    var key = (originalMaterial, proxyMaterial);
                    if (!replacements.TryGetValue(key, out Material replacement))
                    {
                        replacement = ForKomadoMaterialSettingsUtility.CreateMatchedMaterial(
                            source,
                            proxyMaterial,
                            settings.CopyShadow,
                            settings.CopyOutline,
                            out _);
                        if (replacement != null)
                        {
                            replacement.hideFlags = HideFlags.HideAndDontSave;
                            _createdMaterials.Add(replacement);
                        }

                        replacements[key] = replacement;
                    }

                    if (replacement != null)
                    {
                        if (!_replacementsByRenderer.TryGetValue(
                                original,
                                out Dictionary<int, Material> slotReplacements))
                        {
                            slotReplacements = new Dictionary<int, Material>();
                            _replacementsByRenderer.Add(original, slotReplacements);
                        }

                        slotReplacements[index] = replacement;
                    }
                }
            }
        }

        public RenderAspects WhatChanged => RenderAspects.Material;

        public Task<IRenderFilterNode> Refresh(
            IEnumerable<(Renderer, Renderer)> proxyPairs,
            ComputeContext context,
            RenderAspects updatedAspects)
        {
            return Task.FromResult<IRenderFilterNode>(null);
        }

        public void OnFrame(Renderer original, Renderer proxy)
        {
            if (original == null || proxy == null ||
                !_replacementsByRenderer.TryGetValue(
                    original,
                    out Dictionary<int, Material> slotReplacements))
            {
                return;
            }

            Material[] materials = proxy.sharedMaterials;
            bool changed = false;
            foreach ((int index, Material replacement) in slotReplacements)
            {
                if (index < 0 || index >= materials.Length || replacement == null)
                {
                    continue;
                }

                materials[index] = replacement;
                changed = true;
            }

            if (changed)
            {
                proxy.sharedMaterials = materials;
            }
        }

        public void Dispose()
        {
            foreach (Material material in _createdMaterials)
            {
                if (material != null)
                {
                    Object.DestroyImmediate(material);
                }
            }

            _createdMaterials.Clear();
            _replacementsByRenderer.Clear();
        }
    }
}
