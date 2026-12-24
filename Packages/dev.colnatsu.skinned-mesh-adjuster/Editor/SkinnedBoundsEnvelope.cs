using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Kakinatsu.SkinnedMeshAdjuster.Editor
{
    // Prepared once per derivative mesh. A normalized positive skin weight is a convex
    // combination, so the union of each influencing bone's boxes contains the result.
    // Blendshape frame boxes are combined conservatively, including extrapolation.
    internal sealed class SkinnedBoundsEnvelope
    {
        private sealed class Shape
        {
            internal float[] weights;
            internal Bounds[][] frames;
        }
        private readonly int[] indices;
        private readonly Bounds[] rest;
        private readonly Shape[] shapes;

        internal SkinnedBoundsEnvelope(Mesh mesh, int[] indices)
        {
            this.indices = indices;
            var vertices = mesh.vertices;
            if (vertices.Length != mesh.vertexCount || vertices.Length == 0)
                throw new InvalidOperationException("表示範囲を準備できません。Meshの頂点を取得できません。");
            var poses = mesh.bindposes;
            rest = new Bounds[poses.Length];
            var influences = new List<int>[poses.Length];
            foreach (var i in indices) influences[i] = new List<int>();
            using (var counts = mesh.GetBonesPerVertex())
            using (var weights = mesh.GetAllBoneWeights())
            {
                var cursor = 0;
                for (var v = 0; v < vertices.Length; v++)
                    for (var w = 0; w < counts[v]; w++)
                    {
                        var influence = weights[cursor++];
                        if (influence.weight > 0) influences[influence.boneIndex].Add(v);
                    }
            }
            foreach (var i in indices) rest[i] = Box(vertices, influences[i], poses[i], false);
            shapes = new Shape[mesh.blendShapeCount];
            var deltas = new Vector3[vertices.Length];
            for (var s = 0; s < shapes.Length; s++)
            {
                var frames = new List<(float weight, Bounds[] boxes)>();
                for (var f = 0; f < mesh.GetBlendShapeFrameCount(s); f++)
                {
                    mesh.GetBlendShapeFrameVertices(s, f, deltas, null, null);
                    var boxes = new Bounds[poses.Length];
                    foreach (var i in indices)
                    {
                        boxes[i] = Box(deltas, influences[i], poses[i], true);
                        // Include the undeformed endpoint too: editor skinning may clamp
                        // blend weights while the stored renderer value extrapolates.
                        boxes[i].Encapsulate(Vector3.zero);
                    }
                    frames.Add((mesh.GetBlendShapeFrameWeight(s, f), boxes));
                }
                if (frames.All(f => f.weight != 0)) frames.Add((0, new Bounds[poses.Length]));
                frames.Sort((a, b) => a.weight.CompareTo(b.weight));
                shapes[s] = new Shape { weights = frames.Select(f => f.weight).ToArray(), frames = frames.Select(f => f.boxes).ToArray() };
            }
        }

        private static Bounds Box(Vector3[] values, List<int> vertices, Matrix4x4 pose, bool delta)
        {
            var first = values[vertices[0]];
            var min = delta ? pose.MultiplyVector(first) : pose.MultiplyPoint3x4(first);
            var max = min;
            foreach (var v in vertices)
            {
                var p = delta ? pose.MultiplyVector(values[v]) : pose.MultiplyPoint3x4(values[v]);
                min = Vector3.Min(min, p); max = Vector3.Max(max, p);
            }
            var bounds = new Bounds(); bounds.SetMinMax(min, max); return bounds;
        }

        internal Bounds Calculate(SkinnedMeshRenderer renderer, Bounds seed)
        {
            var bones = renderer.bones;
            var toFrame = AdjustmentMath.BoundsFrame(renderer).worldToLocalMatrix;
            foreach (var i in indices)
            {
                if (i >= bones.Length || !bones[i]) throw new InvalidOperationException("表示範囲に必要な上流ボーン参照がありません。");
                var min = rest[i].min; var max = rest[i].max;
                for (var s = 0; s < shapes.Length; s++)
                {
                    var shape = shapes[s];
                    if (shape.weights.Length == 0) continue;
                    var weight = renderer.GetBlendShapeWeight(s);
                    if (shape.weights.Length == 1) { Add(ref min, ref max, shape.frames[0][i], 1); continue; }
                    var upper = 1;
                    while (upper < shape.weights.Length - 1 && shape.weights[upper] < weight) upper++;
                    var lower = upper - 1;
                    var t = (weight - shape.weights[lower]) / (shape.weights[upper] - shape.weights[lower]);
                    Add(ref min, ref max, shape.frames[lower][i], 1 - t);
                    Add(ref min, ref max, shape.frames[upper][i], t);
                }
                var local = new Bounds(); local.SetMinMax(min, max);
                var box = AdjustmentMath.TransformBounds(toFrame * bones[i].localToWorldMatrix, local);
                seed.Encapsulate(box.min); seed.Encapsulate(box.max);
            }
            // Small float margin, not an unbounded world-sized culling box.
            seed.Expand(.0002f);
            return seed;
        }

        private static void Add(ref Vector3 min, ref Vector3 max, Bounds delta, float coefficient)
        {
            if (coefficient >= 0) { min += delta.min * coefficient; max += delta.max * coefficient; }
            else { min += delta.max * coefficient; max += delta.min * coefficient; }
        }
    }
}
