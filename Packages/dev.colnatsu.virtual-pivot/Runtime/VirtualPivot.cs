using UnityEngine;
using VRC.SDKBase;

namespace Kakinatsu.VirtualPivot
{
    // Persistent data only. Transform changes belong exclusively to explicit Editor operations.
    [DisallowMultipleComponent]
    [AddComponentMenu("Virtual Pivot/Virtual Pivot")]
    public sealed class VirtualPivot : MonoBehaviour, IEditorOnly
    {
        [SerializeField] public Vector3 localPivotPosition;
    }
}
