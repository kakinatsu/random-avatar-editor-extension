using nadena.dev.ndmf;
using UnityEngine;

namespace ForKomadoTools.AvatarScale
{
    [AddComponentMenu("")]
    public sealed class ForKomadoOptimizationMarker : MonoBehaviour, INDMFEditorOnly
    {
        public Component OwnedComponent;
        public string Kind;
        public GameObject ScopeRoot;
        public Material[] ApprovedMaterials;
    }

}
