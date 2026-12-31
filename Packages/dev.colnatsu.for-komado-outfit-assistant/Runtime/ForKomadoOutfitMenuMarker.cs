using System.Collections.Generic;
using nadena.dev.ndmf;
using UnityEngine;

namespace ForKomadoTools.AvatarScale
{
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public sealed class ForKomadoOutfitMenuMarker : MonoBehaviour, INDMFEditorOnly
    {
        [SerializeField] private GameObject outfitRoot;
        [SerializeField] private GameObject avatarRoot;
        [SerializeField] private string iconAssetFolder;
        [SerializeField] private List<GameObject> generatedTargets = new();
        [SerializeField] private List<GameObject> generatedCreators = new();
        [SerializeField] private bool renderIconsOnBuild;

        public GameObject OutfitRoot
        {
            get => outfitRoot;
            set => outfitRoot = value;
        }

        public GameObject AvatarRoot
        {
            get => avatarRoot;
            set => avatarRoot = value;
        }

        public string IconAssetFolder
        {
            get => iconAssetFolder;
            set => iconAssetFolder = value;
        }

        // False for menus made before icons were rendered on build. They keep the icons saved in Assets.
        public bool RenderIconsOnBuild
        {
            get => renderIconsOnBuild;
            set => renderIconsOnBuild = value;
        }

        public List<GameObject> GeneratedTargets => generatedTargets ??= new List<GameObject>();
        public List<GameObject> GeneratedCreators => generatedCreators ??= new List<GameObject>();
    }
}
