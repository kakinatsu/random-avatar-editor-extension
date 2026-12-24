using UnityEngine;

namespace Kakinatsu.SkinnedMeshAdjuster.Editor
{
    internal static class AdjustmentMath
    {
        internal static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        internal static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);
        internal static bool Finite(Matrix4x4 m)
        {
            for (var i = 0; i < 16; i++) if (!Finite(m[i])) return false;
            return true;
        }
        internal static bool Valid(Adjustment v) => Finite(v.position) && Finite(v.rotation) && Finite(v.scale) &&
            v.scale.x > 0 && v.scale.y > 0 && v.scale.z > 0;
        internal static bool Uniform(Vector3 v) => Mathf.Abs(v.x - v.y) < 0.00001f && Mathf.Abs(v.y - v.z) < 0.00001f;
        internal static bool Identity(Adjustment v) => v.position == Vector3.zero && v.scale == Vector3.one &&
            Quaternion.Angle(Quaternion.Euler(v.rotation), Quaternion.identity) < 0.00001f;
        internal static Matrix4x4 Matrix(Adjustment v, Vector3 pivot) => Matrix4x4.Translate(v.position + pivot) *
            Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(v.rotation), v.scale) * Matrix4x4.Translate(-pivot);

        // Positive TRS only. Reject shear rather than silently approximate a gizmo request.
        internal static bool TryTRS(Matrix4x4 m, out Vector3 position, out Quaternion rotation, out Vector3 scale)
        {
            position = m.GetColumn(3);
            Vector3 x = m.GetColumn(0), y = m.GetColumn(1), z = m.GetColumn(2);
            scale = new Vector3(x.magnitude, y.magnitude, z.magnitude);
            rotation = Quaternion.identity;
            if (!Finite(position) || !Finite(scale) || scale.x < 0.000001f || scale.y < 0.000001f || scale.z < 0.000001f) return false;
            x /= scale.x; y /= scale.y; z /= scale.z;
            if (Mathf.Abs(Vector3.Dot(x, y)) > 0.00002f || Mathf.Abs(Vector3.Dot(x, z)) > 0.00002f ||
                Mathf.Abs(Vector3.Dot(y, z)) > 0.00002f || Vector3.Dot(Vector3.Cross(x, y), z) < 0.9999f) return false;
            rotation = Quaternion.LookRotation(z, y);
            return Near(m, Matrix4x4.TRS(position, rotation, scale));
        }

        internal static bool TryAdjustment(Matrix4x4 m, Vector3 pivot, out Adjustment value)
        {
            value = Adjustment.Identity;
            if (!TryTRS(m, out var translation, out var rotation, out var scale)) return false;
            value.position = translation - pivot + (Matrix4x4.Rotate(rotation) * Matrix4x4.Scale(scale)).MultiplyPoint3x4(pivot);
            value.rotation = rotation.eulerAngles;
            value.scale = scale;
            return Valid(value);
        }

        internal static bool Near(Matrix4x4 a, Matrix4x4 b, float tolerance = 0.00005f)
        {
            for (var i = 0; i < 16; i++)
                if (!Finite(a[i]) || !Finite(b[i]) || Mathf.Abs(a[i] - b[i]) > tolerance * Mathf.Max(1, Mathf.Abs(a[i]), Mathf.Abs(b[i]))) return false;
            return true;
        }

        internal static Bounds TransformBounds(Matrix4x4 m, Bounds source)
        {
            var result = new Bounds(m.MultiplyPoint3x4(source.center), Vector3.zero);
            for (var x = -1; x <= 1; x += 2)
            for (var y = -1; y <= 1; y += 2)
            for (var z = -1; z <= 1; z += 2)
                result.Encapsulate(m.MultiplyPoint3x4(source.center + Vector3.Scale(source.extents, new Vector3(x, y, z))));
            return result;
        }

        // SMR culling bounds use rootBone coordinates, not necessarily renderer coordinates.
        internal static Transform BoundsFrame(SkinnedMeshRenderer renderer) => renderer.rootBone ? renderer.rootBone : renderer.transform;

        internal static Bounds IncludeCurrentShape(SkinnedMeshRenderer renderer, Bounds bounds, Mesh scratch)
        {
            renderer.BakeMesh(scratch, true);
            var toBounds = BoundsFrame(renderer).worldToLocalMatrix * renderer.transform.localToWorldMatrix;
            foreach (var vertex in scratch.vertices) bounds.Encapsulate(toBounds.MultiplyPoint3x4(vertex));
            return bounds;
        }
    }
}
