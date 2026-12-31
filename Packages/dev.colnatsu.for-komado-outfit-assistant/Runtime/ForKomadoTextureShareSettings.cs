using nadena.dev.ndmf;
using UnityEngine;

namespace ForKomadoTools.AvatarScale
{
    [DisallowMultipleComponent]
    [AddComponentMenu("アバター改変ツール詰め合わせ/for こまど 重複テクスチャ共有")]
    public sealed class ForKomadoTextureShareSettings : MonoBehaviour, INDMFEditorOnly
    {
        // Avatar-wide opt-in. The component is consumed before AAO; only the build clone is changed.
    }
}
