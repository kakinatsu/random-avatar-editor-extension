using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using ForKomadoTools.AvatarScale;
using nadena.dev.ndmf.preview;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace ForKomadoTools.AvatarScale.Editor
{
    internal sealed class ForKomadoAvatarScalePreview : IRenderFilter
    {
        private static readonly TogglablePreviewNode EnableNode = TogglablePreviewNode.Create(
            () => "for こまど お着替えアシスト Scale",
            "jp.colcolcolcol.for-komado-outfit-assistant/OutfitScalePreview",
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

                ForKomadoAvatarScaleSettings[] settingsComponents =
                    context.GetComponentsInChildren<ForKomadoAvatarScaleSettings>(avatarRoot, true);

                foreach (ForKomadoAvatarScaleSettings settings in settingsComponents)
                {
                    if (settings == null || !context.ActiveAndEnabled(settings))
                    {
                        continue;
                    }

                    Renderer[] renderers = context
                        .GetComponentsInChildren<Renderer>(settings.gameObject, true)
                        .Where(renderer => renderer is MeshRenderer || renderer is SkinnedMeshRenderer)
                        .ToArray();

                    if (renderers.Length == 0)
                    {
                        continue;
                    }

#if FOR_KOMADO_NDMF_WITHDATA_COMPARER
                    groups.Add(RenderGroup.For(renderers).WithData(settings, (left, right) => left == right));
#else
                    // NDMF 1.11 only provides the one-argument overload. Settings is a
                    // Unity Object, so its normal equality already gives the identity
                    // comparison needed by older preview pipelines.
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
                new ForKomadoAvatarScalePreviewNode(group, proxyPairs, context));
        }
    }

    internal sealed class ForKomadoAvatarScalePreviewNode : IRenderFilterNode
    {
        private readonly ForKomadoAvatarScaleSettings _settings;
        private readonly float _multiplier;
        private readonly Transform _sourceRoot;
        private readonly Transform _shadowRoot;
        private readonly Dictionary<Transform, Transform> _sourceToShadow = new();
        private readonly HashSet<Transform> _knownProxyTransforms = new();

        public ForKomadoAvatarScalePreviewNode(
            RenderGroup group,
            IEnumerable<(Renderer, Renderer)> proxyPairs,
            ComputeContext context)
        {
            _settings = group.GetData<ForKomadoAvatarScaleSettings>();
            _sourceRoot = _settings.transform;
            _multiplier = context.Observe(_settings, value => value.Multiplier);

            Transform[] sourceTransforms =
                context.GetComponentsInChildren<Transform>(_settings.gameObject, true);

            Scene previewScene = NDMFPreviewSceneManager.GetPreviewScene();
            Scene previousScene = SceneManager.GetActiveScene();

            try
            {
                SceneManager.SetActiveScene(previewScene);
                _shadowRoot = CreateShadowHierarchy(sourceTransforms);
            }
            finally
            {
                SceneManager.SetActiveScene(previousScene);
            }

            UpdateShadowHierarchy();

            foreach ((Renderer original, Renderer proxy) in proxyPairs)
            {
                BindProxy(original, proxy);
            }
        }

        public RenderAspects WhatChanged => RenderAspects.Shapes;

        public Task<IRenderFilterNode> Refresh(
            IEnumerable<(Renderer, Renderer)> proxyPairs,
            ComputeContext context,
            RenderAspects updatedAspects)
        {
            return Task.FromResult<IRenderFilterNode>(null);
        }

        public void OnFrameGroup()
        {
            UpdateShadowHierarchy();
        }

        public void OnFrame(Renderer original, Renderer proxy)
        {
            BindProxy(original, proxy);
        }

        public void Dispose()
        {
            foreach (Transform proxyTransform in _knownProxyTransforms)
            {
                if (proxyTransform != null && _shadowRoot != null && proxyTransform.IsChildOf(_shadowRoot))
                {
                    proxyTransform.SetParent(null, true);
                }
            }

            if (_shadowRoot != null)
            {
                Object.DestroyImmediate(_shadowRoot.gameObject);
            }
        }

        private Transform CreateShadowHierarchy(IEnumerable<Transform> sourceTransforms)
        {
            Transform createdRoot = null;

            foreach (Transform source in sourceTransforms)
            {
                if (source == null)
                {
                    continue;
                }

                var shadowObject = new GameObject($"{source.name} [ForKomado Scale Preview]");
                Transform shadow = shadowObject.transform;
                _sourceToShadow[source] = shadow;

                if (source == _sourceRoot)
                {
                    createdRoot = shadow;
                    continue;
                }

                if (_sourceToShadow.TryGetValue(source.parent, out Transform shadowParent))
                {
                    shadow.SetParent(shadowParent, false);
                }
            }

            return createdRoot;
        }

        private void UpdateShadowHierarchy()
        {
            if (_sourceRoot == null || _shadowRoot == null)
            {
                return;
            }

            foreach (KeyValuePair<Transform, Transform> pair in _sourceToShadow)
            {
                Transform source = pair.Key;
                Transform shadow = pair.Value;

                if (source == null || shadow == null)
                {
                    continue;
                }

                if (source == _sourceRoot)
                {
                    shadow.position = source.position;
                    shadow.rotation = source.rotation;
                    shadow.localScale = source.lossyScale * _multiplier;
                }
                else
                {
                    shadow.localPosition = source.localPosition;
                    shadow.localRotation = source.localRotation;
                    shadow.localScale = source.localScale;
                }
            }
        }

        private void BindProxy(Renderer original, Renderer proxy)
        {
            if (original == null || proxy == null || _shadowRoot == null)
            {
                return;
            }

            if (!_sourceToShadow.TryGetValue(original.transform, out Transform rendererShadow))
            {
                return;
            }

            Transform proxyTransform = proxy.transform;
            _knownProxyTransforms.Add(proxyTransform);
            proxyTransform.SetParent(rendererShadow, false);
            proxyTransform.localPosition = Vector3.zero;
            proxyTransform.localRotation = Quaternion.identity;
            proxyTransform.localScale = Vector3.one;

            if (proxy is not SkinnedMeshRenderer proxySkinned ||
                original is not SkinnedMeshRenderer originalSkinned)
            {
                return;
            }

            proxySkinned.rootBone = MapTransform(originalSkinned.rootBone);
            proxySkinned.bones = originalSkinned.bones.Select(MapTransform).ToArray();
        }

        private Transform MapTransform(Transform source)
        {
            if (source == null)
            {
                return null;
            }

            return _sourceToShadow.TryGetValue(source, out Transform shadow) ? shadow : source;
        }
    }
}
