using System;
using UnityEngine;
using VRC.SDKBase;

namespace Kakinatsu.SkinnedMeshAdjuster
{
    [Serializable]
    public struct Adjustment
    {
        public Vector3 position;
        public Vector3 rotation;
        public Vector3 scale;
        public static Adjustment Identity => new Adjustment { scale = Vector3.one };
    }

    // Serialized settings only: never modifies the original renderer, mesh or armature.
    [DisallowMultipleComponent]
    [AddComponentMenu("アバター改変ツール詰め合わせ/衣装の小物だけ動かすくん")]
    public sealed class SkinnedMeshAdjuster : MonoBehaviour, IEditorOnly
    {
        public SkinnedMeshRenderer target;
        public Adjustment adjustment = Adjustment.Identity;
        public bool uniformScale = true;
        [HideInInspector] public bool pivotInitialized;
        [HideInInspector] public Vector3 boneLocalPivot;
        [HideInInspector] public Transform referenceBone;

        // Keep Unity's standard component enable checkbox available. These callbacks
        // intentionally do not touch transforms or renderers; NDMF owns the preview.
        private void OnEnable() { }
        private void OnDisable() { }
    }
}
