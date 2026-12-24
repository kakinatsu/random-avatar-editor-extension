using nadena.dev.ndmf;
using UnityEngine;

namespace ForKomadoTools.AvatarScale
{
    [DisallowMultipleComponent, AddComponentMenu("")]
    public sealed class ForKomadoAtlasMarker : MonoBehaviour, INDMFEditorOnly
    {
        public GameObject OutfitRoot;
        public Component AtlasComponent;
    }
}
