using System.Collections.Generic;
using nadena.dev.ndmf;
using UnityEngine;

namespace ForKomadoTools.AvatarScale
{
    public enum ForKomadoAvatar
    {
        Chocolat,
        Chiffon,
        Plum,
        Lime
    }

    [DisallowMultipleComponent]
    [AddComponentMenu("COLCOLCOLCOL/for こまど お着替えアシスト設定")]
    [HelpURL("https://modular-avatar.nadena.dev/docs/extending")]
    public sealed class ForKomadoAvatarScaleSettings : MonoBehaviour, INDMFEditorOnly
    {
        [SerializeField] private ForKomadoAvatar sourceAvatar = ForKomadoAvatar.Chocolat;
        [SerializeField] private ForKomadoAvatar targetAvatar = ForKomadoAvatar.Chiffon;

        public ForKomadoAvatar SourceAvatar
        {
            get => sourceAvatar;
            set => sourceAvatar = value;
        }

        public ForKomadoAvatar TargetAvatar
        {
            get => targetAvatar;
            set => targetAvatar = value;
        }

        public float Multiplier => ForKomadoAvatarScaleTable.GetMultiplier(sourceAvatar, targetAvatar);
    }

    [DisallowMultipleComponent]
    [AddComponentMenu("COLCOLCOLCOL/for こまどマテリアル影・輪郭線設定")]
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

    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public sealed class ForKomadoOutfitMenuMarker : MonoBehaviour, INDMFEditorOnly
    {
        [SerializeField] private GameObject outfitRoot;
        [SerializeField] private GameObject avatarRoot;
        [SerializeField] private string iconAssetFolder;
        [SerializeField] private List<GameObject> generatedTargets = new();
        [SerializeField] private List<GameObject> generatedCreators = new();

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

        public List<GameObject> GeneratedTargets => generatedTargets ??= new List<GameObject>();
        public List<GameObject> GeneratedCreators => generatedCreators ??= new List<GameObject>();
    }

    public static class ForKomadoAvatarScaleTable
    {
        public static float GetMultiplier(ForKomadoAvatar source, ForKomadoAvatar target)
        {
            if (source == target || IsSharedBasePair(source, target))
            {
                return 1.0000f;
            }

            if (IsSharedBase(source) && target == ForKomadoAvatar.Plum)
            {
                return 1.0510f;
            }

            if (source == ForKomadoAvatar.Plum && IsSharedBase(target))
            {
                return 0.9512f;
            }

            if (source == ForKomadoAvatar.Plum && target == ForKomadoAvatar.Lime)
            {
                return 1.0610f;
            }

            if (source == ForKomadoAvatar.Lime && target == ForKomadoAvatar.Plum)
            {
                return 0.9425f;
            }

            if (IsSharedBase(source) && target == ForKomadoAvatar.Lime)
            {
                return 1.1150f;
            }

            if (source == ForKomadoAvatar.Lime && IsSharedBase(target))
            {
                return 0.8965f;
            }

            Debug.LogError($"未定義のスケール変換です: {source} -> {target}");
            return 1.0000f;
        }

        public static bool TryDetect(GameObject gameObject, out ForKomadoAvatar avatar)
        {
            Transform current = gameObject != null ? gameObject.transform : null;
            while (current != null)
            {
                if (TryDetectText(current.name, out avatar))
                {
                    return true;
                }

                current = current.parent;
            }

            avatar = default;
            return false;
        }

        public static bool TryDetectText(string text, out ForKomadoAvatar avatar)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                avatar = default;
                return false;
            }

            string normalized = text.ToLowerInvariant();
            bool chocolat = normalized.Contains("chocolat") || text.Contains("ショコラ");
            bool chiffon = normalized.Contains("chiffon") || text.Contains("シフォン");
            bool plum = normalized.Contains("plum") || text.Contains("プラム");
            bool lime = normalized.Contains("lime") || text.Contains("ライム");

            int matchCount = (chocolat ? 1 : 0) +
                             (chiffon ? 1 : 0) +
                             (plum ? 1 : 0) +
                             (lime ? 1 : 0);
            if (matchCount != 1)
            {
                avatar = default;
                return false;
            }

            if (chocolat)
            {
                avatar = ForKomadoAvatar.Chocolat;
                return true;
            }

            if (chiffon)
            {
                avatar = ForKomadoAvatar.Chiffon;
                return true;
            }

            if (plum)
            {
                avatar = ForKomadoAvatar.Plum;
                return true;
            }

            if (lime)
            {
                avatar = ForKomadoAvatar.Lime;
                return true;
            }

            avatar = default;
            return false;
        }

        private static bool IsSharedBase(ForKomadoAvatar avatar)
        {
            return avatar == ForKomadoAvatar.Chocolat || avatar == ForKomadoAvatar.Chiffon;
        }

        private static bool IsSharedBasePair(ForKomadoAvatar source, ForKomadoAvatar target)
        {
            return IsSharedBase(source) && IsSharedBase(target);
        }
    }
}
