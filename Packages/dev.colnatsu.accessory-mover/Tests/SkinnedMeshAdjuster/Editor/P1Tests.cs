using System;
using System.Linq;
using Kakinatsu.SkinnedMeshAdjuster.Editor;
using nadena.dev.ndmf;
using nadena.dev.ndmf.platform;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;
using Settings = Kakinatsu.SkinnedMeshAdjuster.SkinnedMeshAdjuster;

namespace Kakinatsu.SkinnedMeshAdjuster.Tests
{
    public sealed class P1Tests
    {
        private GameObject avatar;
        private Transform head;
        private SkinnedMeshRenderer hat, glasses;
        private Settings settings;
        private Mesh mesh;

        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            avatar = new GameObject("P1 shared Head fixture");
            head = new GameObject("Head").transform; head.SetParent(avatar.transform, false); head.localPosition = Vector3.up * 1.5f;
            hat = new GameObject("Hat").AddComponent<SkinnedMeshRenderer>(); hat.transform.SetParent(avatar.transform, false);
            glasses = new GameObject("Glasses").AddComponent<SkinnedMeshRenderer>(); glasses.transform.SetParent(avatar.transform, false);
            mesh = new Mesh { name = "Shared Head mesh" };
            mesh.vertices = new[] { new Vector3(-0.3f, 1.7f, 0.05f), new Vector3(0.3f, 1.7f, 0), new Vector3(0, 2, 0.03f) };
            mesh.triangles = new[] { 0, 2, 1 };
            mesh.normals = Enumerable.Repeat(Vector3.back, 3).ToArray();
            mesh.tangents = Enumerable.Repeat(new Vector4(1, 0, 0, -1), 3).ToArray();
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up };
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0 = 0, weight0 = 1 }, 3).ToArray();
            mesh.bindposes = new[] { head.worldToLocalMatrix * hat.transform.localToWorldMatrix };
            mesh.AddBlendShapeFrame("Puff", 100, Enumerable.Repeat(new Vector3(0.02f, 0.03f, 0.04f), 3).ToArray(), new Vector3[3], new Vector3[3]);
            mesh.RecalculateBounds();
            foreach (var r in new[] { hat, glasses })
            { r.sharedMesh = mesh; r.bones = new[] { head }; r.rootBone = head; r.localBounds = AdjustmentMath.TransformBounds(head.worldToLocalMatrix, mesh.bounds); }
            settings = hat.gameObject.AddComponent<Settings>(); settings.target = hat;
            Selection.activeGameObject = hat.gameObject;
            Undo.ClearAll();
            Assert.IsTrue(AdjusterOperations.InitializePivot(settings, out var reason), reason);
        }

        [TearDown]
        public void TearDown()
        {
            AdjusterSession.Exit(); Selection.objects = Array.Empty<Object>(); Undo.ClearAll();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (mesh && !EditorUtility.IsPersistent(mesh)) Object.DestroyImmediate(mesh);
        }

        private static Vector3[] Bake(SkinnedMeshRenderer renderer)
        {
            var output = new Mesh();
            try { renderer.BakeMesh(output, true); return output.vertices.Select(renderer.transform.TransformPoint).ToArray(); }
            finally { Object.DestroyImmediate(output); }
        }
        private static float Error(Vector3[] a, Vector3[] b) => a.Zip(b, Vector3.Distance).Max();
        private static void DestroyBuild(GameObject clone, Mesh source)
        {
            var generated = clone.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(r => r.sharedMesh).Where(m => m && m != source && !EditorUtility.IsPersistent(m)).Distinct().ToArray();
            Object.DestroyImmediate(clone);
            foreach (var m in generated) Object.DestroyImmediate(m);
        }

        [TestCase(0, 0f)] [TestCase(1, 0f)] [TestCase(2, 0f)] [TestCase(3, 0f)]
        [TestCase(0, 70f)] [TestCase(1, 70f)] [TestCase(2, 70f)] [TestCase(3, 70f)]
        public void SharedHeadWorldOperationsMatchPreviewBuildAndLeaveGlassesUnchanged(int pose, float blend)
        {
            head.localRotation = Quaternion.Euler(pose * 17, pose * 31, pose * -9);
            avatar.transform.SetPositionAndRotation(new Vector3(2, -0.5f, 3), Quaternion.Euler(8, 23, -7));
            hat.SetBlendShapeWeight(0, blend); glasses.SetBlendShapeWeight(0, blend);
            var baseVertices = Bake(hat); var peerBefore = Bake(glasses); var boneBefore = head.localToWorldMatrix;
            var posesBefore = mesh.bindposes; var verticesBefore = mesh.vertices;
            for (var op = 0; op < 3; op++)
            {
                settings.adjustment = Adjustment.Identity;
                Assert.IsTrue(AdjusterSession.Start(settings));
                AdjusterSession.BeginDrag();
                var pivot = AdjusterSession.DragPivotWorld;
                var world = op == 0 ? Matrix4x4.Translate(new Vector3(0.18f, -0.06f, 0.09f)) :
                    Matrix4x4.Translate(pivot) * (op == 1 ? Matrix4x4.Rotate(Quaternion.AngleAxis(41, new Vector3(1, 2, 3).normalized)) : Matrix4x4.Scale(Vector3.one * 1.35f)) * Matrix4x4.Translate(-pivot);
                Assert.IsTrue(AdjusterSession.ApplyWorldOperation(world), AdjusterSession.LastError);
                AdjusterSession.FinishDrag();
                Assert.AreEqual(AdjustmentApplication.IndependentMesh, AdjustmentAnalysis.Evaluate(settings).application);
                var expected = baseVertices.Select(world.MultiplyPoint3x4).ToArray();
                var proxy = Object.Instantiate(hat.gameObject).GetComponent<SkinnedMeshRenderer>();
                Object.DestroyImmediate(proxy.GetComponent<Settings>()); proxy.gameObject.hideFlags = HideFlags.HideAndDontSave;
                using (var node = new SingleBonePreviewNode(settings, proxy, 0))
                {
                    proxy.sharedMesh = mesh;
                    node.OnFrame(hat, proxy);
                    var error = Error(Bake(proxy), expected);
                    TestContext.WriteLine($"P1 pose={pose}, blend={blend}, op={op}, maxWorldErrorMetres={error:R}");
                    Assert.Less(error, 0.0001f);
                    var clone = Object.Instantiate(avatar);
                    try
                    {
                        var headClone = clone.transform.Find("Head"); var before = headClone.localToWorldMatrix;
                        AdjusterPlugin.Apply(clone);
                        var built = clone.transform.Find("Hat").GetComponent<SkinnedMeshRenderer>();
                        Assert.Less(Error(Bake(built), expected), 0.0001f);
                        Assert.AreNotSame(mesh, built.sharedMesh);
                        Assert.AreSame(mesh, clone.transform.Find("Glasses").GetComponent<SkinnedMeshRenderer>().sharedMesh);
                        Assert.AreEqual(before, headClone.localToWorldMatrix);
                        Assert.Less(Error(Bake(clone.transform.Find("Glasses").GetComponent<SkinnedMeshRenderer>()), peerBefore), 0.0001f);
                        Assert.AreSame(headClone, built.bones[0]); Assert.IsEmpty(clone.GetComponentsInChildren<Settings>(true));
                        var first = Bake(built); AdjusterPlugin.Apply(clone); Assert.Less(Error(Bake(built), first), 0.0001f);
                    }
                    finally { DestroyBuild(clone, mesh); }
                }
                Object.DestroyImmediate(proxy.gameObject);
                Assert.AreEqual(boneBefore, head.localToWorldMatrix); Assert.AreSame(mesh, hat.sharedMesh);
                Assert.Less(Error(Bake(glasses), peerBefore), 0.0001f);
                CollectionAssert.AreEqual(posesBefore, mesh.bindposes); CollectionAssert.AreEqual(verticesBefore, mesh.vertices);
                AdjusterSession.Exit();
            }
        }

        [Test]
        public void ModesReevaluateFromCurrentReferencesWithoutPersistentSwitch()
        {
            Assert.AreEqual(AdjustmentApplication.IndependentMesh, AdjustmentAnalysis.Evaluate(settings).application);
            Object.DestroyImmediate(glasses.gameObject);
            Assert.AreEqual(AdjustmentApplication.ExistingBone, AdjustmentAnalysis.Evaluate(settings).application);
            var collider = head.gameObject.AddComponent<BoxCollider>();
            Assert.AreEqual(AdjustmentApplication.ExistingBone, AdjustmentAnalysis.Evaluate(settings).application);
            Object.DestroyImmediate(collider);
            Assert.AreEqual(AdjustmentApplication.ExistingBone, AdjustmentAnalysis.Evaluate(settings).application);
        }

        [Test]
        public void IndependentNonuniformScaleSurvivesPoseChangesAndDisposal()
        {
            settings.uniformScale = false;
            var value = new Adjustment { position = new Vector3(0.12f, -0.03f, 0.08f), rotation = new Vector3(10, 25, 30), scale = new Vector3(1.2f, 0.8f, 1.1f) };
            Assert.IsTrue(AdjusterOperations.Set(settings, value, out var reason), reason);
            var clone = Object.Instantiate(avatar);
            try
            {
                AdjusterPlugin.Apply(clone);
                var built = clone.transform.Find("Hat").GetComponent<SkinnedMeshRenderer>();
                var headClone = clone.transform.Find("Head");
                var proxy = Object.Instantiate(hat.gameObject).GetComponent<SkinnedMeshRenderer>();
                Object.DestroyImmediate(proxy.GetComponent<Settings>()); proxy.gameObject.hideFlags = HideFlags.HideAndDontSave;
                using (var node = new SingleBonePreviewNode(settings, proxy, 0))
                {
                    foreach (var angle in new[] { 0, 35, 80 })
                    {
                        head.localRotation = headClone.localRotation = Quaternion.Euler(angle, angle * 0.5f, -angle * 0.2f);
                        proxy.sharedMesh = mesh; node.OnFrame(hat, proxy);
                        Assert.Less(Error(Bake(proxy), Bake(built)), 0.0001f);
                    }
                    settings.enabled = false; node.OnFrame(hat, proxy); Assert.AreSame(mesh, proxy.sharedMesh);
                }
                Object.DestroyImmediate(proxy.gameObject);
                Assert.AreSame(mesh, hat.sharedMesh);
            }
            finally { DestroyBuild(clone, mesh); }
        }

        [Test]
        public void IndependentMeshRetainsSubmeshesMaterialsAndVertexChannels()
        {
            mesh.subMeshCount = 2; mesh.SetTriangles(new[] { 0, 2, 1 }, 0); mesh.SetTriangles(new[] { 0, 1, 2 }, 1);
            mesh.uv2 = new[] { Vector2.one, Vector2.up, Vector2.right }; mesh.colors = new[] { Color.red, Color.green, Color.blue };
            var a = new Material(Shader.Find("Unlit/Color")); var b = new Material(Shader.Find("Unlit/Color"));
            hat.sharedMaterials = new[] { a, b };
            Assert.IsTrue(AdjusterOperations.Set(settings, new Adjustment { position=Vector3.right * 0.12f, rotation=new Vector3(12, 25, -10), scale=Vector3.one * 1.2f }, out var reason), reason);
            var clone = Object.Instantiate(avatar);
            try
            {
                AdjusterPlugin.Apply(clone); var built = clone.transform.Find("Hat").GetComponent<SkinnedMeshRenderer>(); var output = built.sharedMesh;
                Assert.AreEqual(2, output.subMeshCount); CollectionAssert.AreEqual(hat.sharedMaterials, built.sharedMaterials);
                CollectionAssert.AreEqual(mesh.vertices, output.vertices); CollectionAssert.AreEqual(mesh.normals, output.normals);
                CollectionAssert.AreEqual(mesh.tangents, output.tangents); CollectionAssert.AreEqual(mesh.colors, output.colors);
                CollectionAssert.AreEqual(mesh.uv, output.uv); CollectionAssert.AreEqual(mesh.uv2, output.uv2);
                CollectionAssert.AreEqual(mesh.boneWeights, output.boneWeights);
                for (var i = 0; i < 2; i++) CollectionAssert.AreEqual(mesh.GetTriangles(i), output.GetTriangles(i));
                Assert.AreEqual(mesh.blendShapeCount, output.blendShapeCount); Assert.AreEqual(mesh.GetBlendShapeName(0), output.GetBlendShapeName(0));
                var sourceDelta = new Vector3[3]; var outputDelta = new Vector3[3];
                mesh.GetBlendShapeFrameVertices(0, 0, sourceDelta, null, null); output.GetBlendShapeFrameVertices(0, 0, outputDelta, null, null);
                CollectionAssert.AreEqual(sourceDelta, outputDelta);
            }
            finally { DestroyBuild(clone, mesh); Object.DestroyImmediate(a); Object.DestroyImmediate(b); }
        }

        [Test]
        public void NonReadableMeshIsHandledOrStoppedWithoutChangingSources()
        {
            var expected = Bake(hat).Select(v => v + Vector3.right * 0.1f).ToArray(); var bone = head.localToWorldMatrix;
            mesh.UploadMeshData(true); Assert.IsFalse(mesh.isReadable);
            var supported = AdjustmentAnalysis.Evaluate(settings).supported;
            var success = AdjusterOperations.Set(settings, new Adjustment { position=Vector3.right * 0.1f, scale=Vector3.one }, out var reason);
            TestContext.WriteLine($"Read/Write disabled: supported={supported}, accepted={success}, reason={reason}");
            if (supported)
            {
                Assert.IsTrue(success, reason); var clone = Object.Instantiate(avatar);
                try { AdjusterPlugin.Apply(clone); Assert.Less(Error(Bake(clone.transform.Find("Hat").GetComponent<SkinnedMeshRenderer>()), expected), 0.0001f); }
                finally { DestroyBuild(clone, mesh); }
            }
            else { Assert.IsFalse(success); Assert.IsNotEmpty(reason); Assert.AreEqual(Vector3.zero, settings.adjustment.position); }
            Assert.IsFalse(mesh.isReadable); Assert.AreSame(mesh, hat.sharedMesh); Assert.AreEqual(bone, head.localToWorldMatrix);
        }

        [Test]
        public void ExternalBuildBonesAndCorruptSavedPivotStopBeforeAnyMutation()
        {
            settings.adjustment = new Adjustment { position=Vector3.right * 0.1f, scale=Vector3.one };
            var onlyRenderer = Object.Instantiate(hat.gameObject); var before = head.localToWorldMatrix;
            try { Assert.Throws<InvalidOperationException>(() => AdjusterPlugin.Apply(onlyRenderer)); Assert.AreEqual(before, head.localToWorldMatrix); Assert.AreSame(mesh, onlyRenderer.GetComponent<SkinnedMeshRenderer>().sharedMesh); }
            finally { Object.DestroyImmediate(onlyRenderer); }
            settings.boneLocalPivot = new Vector3(float.NaN, 0, 0);
            Assert.IsFalse(AdjustmentAnalysis.Evaluate(settings).supported);
            Assert.IsFalse(AdjusterOperations.Set(settings, Adjustment.Identity, out _));
            Assert.AreEqual(before, head.localToWorldMatrix); Assert.AreSame(mesh, hat.sharedMesh);
        }

        [Test]
        public void DuplicateWeightedSlotsReferencingOneHeadUseIndependentCorrection()
        {
            hat.bones = glasses.bones = new[] { head, head }; mesh.bindposes = new[] { mesh.bindposes[0], mesh.bindposes[0] * Matrix4x4.Translate(Vector3.right * 0.03f) };
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0=0, weight0=0.3f, boneIndex1=1, weight1=0.7f }, 3).ToArray();
            var world = Matrix4x4.Translate(Vector3.right * 0.1f); var expected = Bake(hat).Select(world.MultiplyPoint3x4).ToArray();
            Assert.IsTrue(AdjusterOperations.Set(settings, new Adjustment { position=Vector3.right * 0.1f, scale=Vector3.one }, out var reason), reason);
            var analysis = AdjustmentAnalysis.Evaluate(settings); Assert.IsTrue(analysis.supported, analysis.reason); Assert.IsTrue(analysis.singleBone);
            Assert.AreEqual(AdjustmentApplication.IndependentMesh, analysis.application);
            var proxy = Object.Instantiate(hat.gameObject).GetComponent<SkinnedMeshRenderer>(); Object.DestroyImmediate(proxy.GetComponent<Settings>());
            proxy.gameObject.hideFlags = HideFlags.HideAndDontSave; var clone = Object.Instantiate(avatar);
            try
            {
                using (var node = new SingleBonePreviewNode(settings, proxy, analysis.boneIndex, analysis.weightedIndices))
                {
                    node.OnFrame(hat, proxy); Assert.Less(Error(Bake(proxy), expected), 0.0001f);
                    AdjusterPlugin.Apply(clone); Assert.Less(Error(Bake(clone.transform.Find("Hat").GetComponent<SkinnedMeshRenderer>()), expected), 0.0001f);
                }
            }
            finally { Object.DestroyImmediate(proxy.gameObject); DestroyBuild(clone, mesh); }
        }

        [Test]
        public void PreviewUsesCurrentUpstreamMeshAndRejectsChangedBoneLayout()
        {
            Assert.IsTrue(AdjusterOperations.Set(settings, new Adjustment { position=Vector3.right * 0.1f, scale=Vector3.one }, out var reason), reason);
            var upstream = Object.Instantiate(mesh); upstream.vertices = upstream.vertices.Select(v => v + Vector3.up * 0.2f).ToArray();
            var proxy = Object.Instantiate(hat.gameObject).GetComponent<SkinnedMeshRenderer>(); Object.DestroyImmediate(proxy.GetComponent<Settings>());
            proxy.gameObject.hideFlags = HideFlags.HideAndDontSave; proxy.sharedMesh = upstream;
            var expected = Bake(proxy).Select(v => v + Vector3.right * 0.1f).ToArray();
            try
            {
                using (var node = new SingleBonePreviewNode(settings, proxy, 0))
                { node.OnFrame(hat, proxy); Assert.Less(Error(Bake(proxy), expected), 0.0001f); }
                Assert.AreSame(upstream, proxy.sharedMesh); Assert.AreSame(mesh, hat.sharedMesh);
                upstream.bindposes = new[] { mesh.bindposes[0], mesh.bindposes[0] }; proxy.bones = new[] { head, head };
                upstream.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0=1, weight0=1 }, 3).ToArray();
                Assert.Throws<InvalidOperationException>(() => new SingleBonePreviewNode(settings, proxy, 0));
                Assert.AreSame(upstream, proxy.sharedMesh); Assert.AreSame(mesh, hat.sharedMesh);
            }
            finally { Object.DestroyImmediate(proxy.gameObject); Object.DestroyImmediate(upstream); }
        }

        [Test]
        public void ActualNdmfPipelinePersistsIndependentMeshAndPreservesReferences()
        {
            avatar.AddComponent<VRCAvatarDescriptor>(); avatar.AddComponent<Animator>();
            settings.adjustment = new Adjustment { position = Vector3.right * 0.1f, scale = Vector3.one };
            var expected = Bake(hat).Select(v => v + Vector3.right * 0.1f).ToArray();
            var bone = head.localToWorldMatrix;
            var clone = Object.Instantiate(avatar);
            try
            {
                var context = AvatarProcessor.ProcessAvatar(clone, AmbientPlatform.DefaultPlatform);
                Assert.IsTrue(context.Successful);
                var built = clone.transform.Find("Hat").GetComponent<SkinnedMeshRenderer>();
                Assert.Less(Error(Bake(built), expected), 0.0001f);
                Assert.IsTrue(EditorUtility.IsPersistent(built.sharedMesh));
                Assert.AreSame(clone.transform.Find("Head"), built.bones[0]);
                Assert.AreEqual(4, clone.GetComponentsInChildren<Transform>(true).Length);
                Assert.AreEqual(bone, head.localToWorldMatrix); Assert.AreSame(mesh, hat.sharedMesh);
            }
            finally { DestroyBuild(clone, mesh); }
        }
    }
}
