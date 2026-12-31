using UnityEngine;
using VRC.SDKBase;

namespace Kakinatsu.VirtualPivot
{
    // Persistent data only. Transform changes belong exclusively to explicit Editor operations.
    [DisallowMultipleComponent]
    [AddComponentMenu("アバター改変ツール詰め合わせ/Virtual Pivot")]
    public sealed class VirtualPivot : MonoBehaviour, IEditorOnly
    {
        [SerializeField] public Vector3 localPivotPosition;
    }
}
