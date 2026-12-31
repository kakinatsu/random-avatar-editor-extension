using System.Collections.Generic;
using nadena.dev.ndmf;
using UnityEngine;

namespace ForKomadoTools.AvatarScale
{
    [DisallowMultipleComponent]
    [AddComponentMenu("アバター改変ツール詰め合わせ/for こまどマテリアル影・輪郭線設定")]
    public sealed class ForKomadoMaterialMatchSettings : MonoBehaviour, INDMFEditorOnly
    {
        [SerializeField] private SkinnedMeshRenderer bodyRenderer;
        [SerializeField] private int sourceMaterialIndex;
        [SerializeField] private bool copyShadow = true;
        [SerializeField] private bool copyOutline = true;
        [SerializeField] private List<Material> targetMaterials = new();

        public SkinnedMeshRenderer BodyRenderer
        {
            get => bodyRenderer;
            set => bodyRenderer = value;
        }

        public int SourceMaterialIndex
        {
            get => sourceMaterialIndex;
            set => sourceMaterialIndex = value;
        }

        public bool CopyShadow
        {
            get => copyShadow;
            set => copyShadow = value;
        }

        public bool CopyOutline
        {
            get => copyOutline;
            set => copyOutline = value;
        }

        public List<Material> TargetMaterials => targetMaterials ??= new List<Material>();

        public Material SourceMaterial
        {
            get
            {
                if (bodyRenderer == null)
                {
                    return null;
                }

                Material[] materials = bodyRenderer.sharedMaterials;
                return sourceMaterialIndex >= 0 && sourceMaterialIndex < materials.Length
                    ? materials[sourceMaterialIndex]
                    : null;
            }
        }
    }
}
