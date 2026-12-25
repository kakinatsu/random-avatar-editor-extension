using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Kakinatsu.SkinnedMeshAdjuster.Editor;
using nadena.dev.ndmf;
using nadena.dev.ndmf.preview;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using Settings = Kakinatsu.SkinnedMeshAdjuster.SkinnedMeshAdjuster;

namespace Kakinatsu.SkinnedMeshAdjuster.Tests
{
    public sealed class V5Tests
    {
        private P2Tests fixture;
        private Settings settings;
        private SkinnedMeshRenderer renderer;
        private GameObject avatar;
        [SetUp] public void SetUp()
        {
            Assert.IsTrue(File.Exists(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "SkinnedMeshAdjuster-P0-validation.txt")), "Dedicated validation project only");
            fixture = new P2Tests(); fixture.SetUp();
            settings = Selection.activeGameObject.GetComponent<Settings>(); renderer = settings.target;
            avatar = renderer.transform.root.gameObject;
        }
        [TearDown] public void TearDown() { fixture?.TearDown(); }
        private static Type Type(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).FirstOrDefault(t => t != null);
        private static Vector3[] Bake(SkinnedMeshRenderer r)
        {
            var mesh = new Mesh();
            try { r.BakeMesh(mesh, true); return mesh.vertices.Select(r.transform.TransformPoint).ToArray(); }
            finally { Object.DestroyImmediate(mesh); }
        }
        private SkinnedMeshRenderer Proxy()
        {
            var proxy = Object.Instantiate(renderer.gameObject).GetComponent<SkinnedMeshRenderer>();
            Object.DestroyImmediate(proxy.GetComponent<Settings>()); proxy.gameObject.hideFlags = HideFlags.HideAndDontSave; return proxy;
        }
        private static void ContainsShape(SkinnedMeshRenderer r)
        {
            var bounds = r.bounds; bounds.Expand(.0001f);
            foreach (var vertex in Bake(r)) Assert.IsTrue(bounds.Contains(vertex), "Bounds must contain current skin/blendshape");
        }

        // NDMF 1.15 filters register bones through PreviewContext. Its public test fixture does not
        // exist in older versions, so look it up by name and call the filter directly without it.
        private static IRenderFilterNode InstantiateUpstream(IDisposable boneFixture, Renderer original, Renderer proxy, Func<IRenderFilterNode> create)
        {
            if (boneFixture == null) return create();
            var contextType = Type("nadena.dev.ndmf.preview.PreviewContext");
            var context = Activator.CreateInstance(contextType);
            contextType.GetProperty("ShadowBoneManager").SetValue(context, boneFixture.GetType().GetProperty("Handle").GetValue(boneFixture));
            using ((IDisposable)contextType.GetMethod("Activate").Invoke(context, null))
                return (IRenderFilterNode)boneFixture.GetType().GetMethod("ExecuteInStageSync").MakeGenericMethod(typeof(IRenderFilterNode))
                    .Invoke(boneFixture, new object[] { new System.Collections.Generic.Dictionary<Renderer, Renderer> { [original] = proxy }, create });
        }

        [TestCase(false)] [TestCase(true)]
        public void VirtualParentTransformsAreIncludedInPreviewAndGizmoFrame(bool nonIdentity)
        {
            var value = new Adjustment { position = new Vector3(.2f, .03f, -.1f), rotation = new Vector3(10, 15, -20), scale = Vector3.one * 1.3f };
            Assert.IsTrue(AdjusterOperations.Set(settings, value, out var reason), reason);
            var upstream = Object.Instantiate(avatar); upstream.hideFlags = HideFlags.HideAndDontSave;
            var wrapper = new GameObject("Extra upstream parent") { hideFlags = HideFlags.HideAndDontSave };
            upstream.transform.SetParent(wrapper.transform, false);
            if (nonIdentity) { wrapper.transform.position = new Vector3(2, .4f, -1); wrapper.transform.rotation = Quaternion.Euler(15, 35, -7); wrapper.transform.localScale = Vector3.one * 1.2f; }
            var upstreamRenderer = upstream.transform.Find("Ribbon").GetComponent<SkinnedMeshRenderer>();
            var frame = upstream.transform.Find("Head/RibbonRoot").localToWorldMatrix;
            var operation = frame * AdjustmentMath.Matrix(value, settings.boneLocalPivot) * frame.inverse;
            var expected = Bake(upstreamRenderer).Select(operation.MultiplyPoint3x4).ToArray();
            var proxy = Proxy(); proxy.bones = upstreamRenderer.bones; proxy.rootBone = upstreamRenderer.rootBone;
            try
            {
                using (var node = new BranchPreviewNode(settings, proxy, AdjustmentAnalysis.Evaluate(settings)))
                {
                    node.OnFrame(renderer, proxy);
                    Assert.Less(Bake(proxy).Zip(expected, Vector3.Distance).Max(), .0001f);
                    Assert.IsNull(AdjusterPreviewState.Issue(settings)); Assert.IsTrue(AdjustmentMath.Near(frame, AdjusterPreviewState.Frame(settings)));
                    ContainsShape(proxy);
                    settings.enabled = false; node.OnFrame(renderer, proxy);
                    CollectionAssert.AreEqual(upstreamRenderer.bones, proxy.bones);
                }
            }
            finally { Object.DestroyImmediate(proxy.gameObject); Object.DestroyImmediate(wrapper); }
        }

        [Test] public void RealMaScaleAdjusterPreviewFeedsOurBranchedPreview()
        {
            var scaleType = Type("nadena.dev.modular_avatar.core.ModularAvatarScaleAdjuster");
            var filterType = Type("nadena.dev.modular_avatar.core.editor.ScaleAdjusterPreview");
            if (scaleType == null || filterType == null) Assert.Ignore("MA is optional; run in V5 validation environment with MA installed.");
            var sa = renderer.bones[0].gameObject.AddComponent(scaleType);
            var serialized = new SerializedObject(sa); serialized.FindProperty("m_Scale").vector3Value = new Vector3(1.2f, .8f, 1.1f); serialized.ApplyModifiedPropertiesWithoutUndo();
            var value = new Adjustment { position = Vector3.right * .13f, rotation = new Vector3(5, 12, 8), scale = Vector3.one * 1.2f };
            Assert.IsTrue(AdjusterOperations.Set(settings, value, out var reason), reason);
            var proxy = Proxy();
            var filter = (IRenderFilter)Activator.CreateInstance(filterType, true);
            var fixtureType = Type("nadena.dev.ndmf.preview.ShadowBoneTestFixture");
            var boneFixture = fixtureType == null ? null : (IDisposable)Activator.CreateInstance(fixtureType);
            IRenderFilterNode upstream = null;
            try
            {
                using (new ObjectRegistryScope(new ObjectRegistry(avatar.transform)))
                {
                    upstream = InstantiateUpstream(boneFixture, renderer, proxy, () =>
                        filter.Instantiate(RenderGroup.For(renderer).WithData(avatar, (a,b) => a == b), new[] { ((Renderer)renderer, (Renderer)proxy) }, new ComputeContext("MA integration")).Result);
                    upstream.OnFrameGroup(); upstream.OnFrame(renderer, proxy);
                    var bones = proxy.bones;
                    Assert.AreNotSame(renderer.bones[0], bones[0], "MA must have replaced the scaled bone");
                    var common = bones[0]; while (common && bones.Any(b => b && !b.IsChildOf(common))) common = common.parent;
                    Assert.IsNotNull(common);
                    var frame = common.localToWorldMatrix;
                    var operation = frame * AdjustmentMath.Matrix(value, settings.boneLocalPivot) * frame.inverse;
                    var expected = Bake(proxy).Select(operation.MultiplyPoint3x4).ToArray();
                    using (var node = new BranchPreviewNode(settings, proxy, AdjustmentAnalysis.Evaluate(settings)))
                    {
                        node.OnFrame(renderer, proxy);
                        Assert.IsNull(AdjusterPreviewState.Issue(settings));
                        Assert.Less(Bake(proxy).Zip(expected, Vector3.Distance).Max(), .0001f);
                        ContainsShape(proxy);
                    }
                }
            }
            finally { upstream?.Dispose(); boneFixture?.Dispose(); Object.DestroyImmediate(proxy.gameObject); }
        }

        [TestCase(-30f)] [TestCase(70f)] [TestCase(150f)]
        public void BoneBoundsEnvelopesFollowPoseAndBlendshapeExtrapolation(float blend)
        {
            Assert.IsTrue(AdjusterOperations.Set(settings, new Adjustment { position = new Vector3(2, -.3f, .5f), rotation = new Vector3(8, 20, 15), scale = Vector3.one * 2.1f }, out var reason), reason);
            var proxy = Proxy();
            try
            {
                using (var node = new BranchPreviewNode(settings, proxy, AdjustmentAnalysis.Evaluate(settings)))
                    foreach (var angle in new[] { 0, 45 })
                    {
                        renderer.bones[0].localRotation = Quaternion.Euler(angle, 10, -angle);
                        proxy.SetBlendShapeWeight(0, blend);
                        proxy.bones = renderer.bones; proxy.rootBone = renderer.rootBone;
                        node.OnFrame(renderer, proxy); ContainsShape(proxy);
                    }
            }
            finally { Object.DestroyImmediate(proxy.gameObject); }
        }

        [UnityTest] public IEnumerator CachedInputsIgnoreUnrelatedColliderPropertiesButNoticeNewRenderer()
        {
            var unrelated = new GameObject("Unrelated collider"); var collider = unrelated.AddComponent<BoxCollider>();
            for (var i = 0; i < 10; i++) yield return null;
            // The first numeric edit after Unity starts rebuilds once. Let it settle before observing.
            Assert.IsTrue(AdjustmentAnalysis.EvaluateCached(settings).supported);
            Assert.IsTrue(AdjusterOperations.Set(settings, new Adjustment { position = Vector3.right * .5f, scale = Vector3.one }, out var warmUpReason), warmUpReason);
            for (var i = 0; i < 10; i++) yield return null;
            ComputeContext.FlushInvalidates();
            var observer = new ComputeContext("Structure should survive numeric edits");
            Assert.IsTrue(AdjustmentAnalysis.EvaluateCached(settings, observer: observer).supported);
            for (var i = 0; i < 20; i++)
                Assert.IsTrue(AdjusterOperations.Set(settings, new Adjustment { position = Vector3.right * (.01f * i), scale = Vector3.one }, out var reason), reason);
            collider.size = Vector3.one * 2; EditorUtility.SetDirty(collider);
            for (var i = 0; i < 10; i++) yield return null;
            ComputeContext.FlushInvalidates(); Assert.IsFalse(observer.IsInvalidated, "Numeric values and unrelated collider properties must not rebuild structure");
            var other = new GameObject("Other SMR").AddComponent<SkinnedMeshRenderer>();
            other.sharedMesh = renderer.sharedMesh; other.bones = renderer.bones;
            Undo.RegisterCreatedObjectUndo(other.gameObject, "Add other accessory");
            for (var i = 0; i < 10; i++) yield return null;
            ComputeContext.FlushInvalidates();
            Assert.IsFalse(AdjustmentAnalysis.EvaluateCached(settings).supported, "A new user of the branch must be detected");
            Object.DestroyImmediate(other.gameObject); Object.DestroyImmediate(unrelated);
        }

        [Test] public void MaMarkerAndPhysBoneReferencesSurviveDirectBuild()
        {
            var pbType = Type("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone");
            var blockerType = Type("nadena.dev.modular_avatar.core.ModularAvatarPBBlocker");
            if (blockerType == null) Assert.Ignore("MA not installed");
            var pb = settings.referenceBone.gameObject.AddComponent(pbType);
            var blocker = renderer.bones[0].gameObject.AddComponent(blockerType);
            Assert.IsTrue(AdjusterOperations.Set(settings, new Adjustment { position = Vector3.right * .1f, scale = Vector3.one }, out var reason), reason);
            var originalBones = renderer.bones; var source = renderer.sharedMesh; var rootMatrix = settings.referenceBone.localToWorldMatrix;
            var clone = Object.Instantiate(avatar);
            try
            {
                AdjusterPlugin.Apply(clone);
                Assert.AreEqual(1, clone.GetComponentsInChildren(pbType, true).Length);
                Assert.AreEqual(1, clone.GetComponentsInChildren(blockerType, true).Length);
                Assert.AreEqual(0, clone.GetComponentsInChildren<Settings>(true).Length);
                Assert.AreSame(source, renderer.sharedMesh); CollectionAssert.AreEqual(originalBones, renderer.bones);
                Assert.AreEqual(rootMatrix, settings.referenceBone.localToWorldMatrix); Assert.IsTrue((bool)pb.GetType().GetProperty("enabled").GetValue(pb));
            }
            finally { Object.DestroyImmediate(clone); }
        }

        [Test] public void NumericEditsRemainSmallWithOneThousandUnrelatedColliders()
        {
            var extras = new GameObject("Unrelated objects");
            for (var i = 0; i < 1000; i++) { var obj = new GameObject("Collider"); obj.transform.SetParent(extras.transform, false); obj.AddComponent<BoxCollider>(); }
            try
            {
                AdjustmentAnalysis.Invalidate(settings);
                var timer = Stopwatch.StartNew(); Assert.IsTrue(AdjustmentAnalysis.EvaluateCached(settings).supported); timer.Stop();
                var prepare = timer.Elapsed.TotalMilliseconds;
                var samples = new double[21];
                for (var i = 0; i < samples.Length; i++)
                {
                    var value = settings.adjustment; value.position.x = .01f * i;
                    timer.Restart(); Assert.IsTrue(AdjusterOperations.Set(settings, value, out var reason), reason); timer.Stop(); samples[i] = timer.Elapsed.TotalMilliseconds;
                }
                Array.Sort(samples);
                TestContext.Out.WriteLine("V5 numeric edit with 1000 unrelated colliders: prepareMs=" + prepare.ToString("R") + ", medianSetMs=" + samples[10].ToString("R") + ", maxSetMs=" + samples[20].ToString("R"));
            }
            finally { Object.DestroyImmediate(extras); }
        }
    }
}
