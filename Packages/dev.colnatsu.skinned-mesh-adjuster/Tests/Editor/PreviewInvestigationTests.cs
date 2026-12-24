using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Kakinatsu.SkinnedMeshAdjuster.Editor;
using nadena.dev.ndmf.preview;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using Settings = Kakinatsu.SkinnedMeshAdjuster.SkinnedMeshAdjuster;

namespace Kakinatsu.SkinnedMeshAdjuster.Tests
{
    // Opt-in diagnostics only. Never run against an avatar editing project.
    [Explicit("Dedicated validation project only; diagnostic timings are not real-project frame times.")]
    public sealed class PreviewInvestigationTests
    {
        [Serializable] public sealed class Row
        {
            public string operation;
            public int vertices, unrelatedComponents, samples;
            public double medianMs, minMs, maxMs, managedBytesPerCall;
        }
        [Serializable] public sealed class Report
        {
            public string unity, utc, environment;
            public bool managedAllocationCounterUsable;
            public List<Row> timings = new List<Row>();
            public List<string> observations = new List<string>();
        }
        private readonly List<Mesh> meshes = new List<Mesh>();
        private Report report;
        private GameObject avatar;
        private Settings settings;
        private SkinnedMeshRenderer renderer;
        private string reportName;

        [SetUp] public void SetUp()
        {
            var marker = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "SkinnedMeshAdjuster-P0-validation.txt");
            Assert.IsTrue(File.Exists(marker), "Refusing to change scenes outside marked validation project.");
            report = new Report { unity = Application.unityVersion, utc = DateTime.UtcNow.ToString("O"),
                environment = "Synthetic meshes; batchmode/nographics; no MA/AAO; direct filter/node calls, not rendered pipeline." };
            reportName = "preview-investigation.json";
            var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            var allocationProbe = new byte[8192];
            report.managedAllocationCounterUsable = GC.GetAllocatedBytesForCurrentThread() > allocatedBefore;
            GC.KeepAlive(allocationProbe);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [TearDown] public void TearDown()
        {
            File.WriteAllText(Path.Combine(Directory.GetParent(Application.dataPath).FullName,
                reportName), JsonUtility.ToJson(report, true));
            Selection.objects = Array.Empty<Object>();
            Undo.ClearAll();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            foreach (var mesh in meshes) if (mesh) Object.DestroyImmediate(mesh);
            meshes.Clear();
        }

        private void Fixture(int vertexCount, bool branch)
        {
            if (avatar) Object.DestroyImmediate(avatar);
            avatar = new GameObject("Preview investigation fixture");
            var root = new GameObject("Bone").transform; root.SetParent(avatar.transform, false);
            var bones = new[] { root };
            if (branch)
            {
                var left = new GameObject("Left").transform; left.SetParent(root, false);
                var right = new GameObject("Right").transform; right.SetParent(root, false);
                bones = new[] { left, right };
            }
            renderer = new GameObject("Target").AddComponent<SkinnedMeshRenderer>();
            renderer.transform.SetParent(avatar.transform, false);
            var mesh = new Mesh { name = "Synthetic diagnostic mesh" }; meshes.Add(mesh);
            var vertices = Enumerable.Range(0, vertexCount).Select(i => new Vector3((i % 100) * .001f, (i / 100) * .001f, 0)).ToArray();
            mesh.vertices = vertices;
            mesh.triangles = Enumerable.Range(0, vertexCount / 3 * 3).ToArray();
            mesh.normals = Enumerable.Repeat(Vector3.back, vertexCount).ToArray();
            mesh.boneWeights = Enumerable.Range(0, vertexCount).Select(i => new BoneWeight {
                boneIndex0 = i % bones.Length, weight0 = 1 }).ToArray();
            mesh.bindposes = bones.Select(b => b.worldToLocalMatrix).ToArray(); mesh.RecalculateBounds();
            renderer.sharedMesh = mesh; renderer.bones = bones; renderer.rootBone = root; renderer.localBounds = mesh.bounds;
            settings = renderer.gameObject.AddComponent<Settings>(); settings.target = renderer;
            Assert.IsTrue(AdjusterOperations.InitializePivot(settings, out var reason), reason);
            Assert.IsTrue(AdjusterOperations.Set(settings, new Adjustment { position = Vector3.right * .1f, scale = Vector3.one }, out reason), reason);
            Undo.FlushUndoRecordObjects();
        }

        private void Measure(string operation, int unrelated, Action action)
        {
            for (var i = 0; i < 3; i++) action();
            var times = new List<double>();
            var bytes = new List<long>();
            for (var i = 0; i < 21; i++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                var watch = Stopwatch.StartNew(); action(); watch.Stop();
                bytes.Add(GC.GetAllocatedBytesForCurrentThread() - before);
                times.Add(watch.Elapsed.TotalMilliseconds);
            }
            times.Sort(); bytes.Sort();
            report.timings.Add(new Row { operation = operation, vertices = renderer.sharedMesh.vertexCount,
                unrelatedComponents = unrelated, samples = times.Count, medianMs = times[times.Count / 2],
                minMs = times[0], maxMs = times[times.Count - 1], managedBytesPerCall = report.managedAllocationCounterUsable ? bytes[bytes.Count / 2] : -1 });
        }

        private static Vector3[] WorldVertices(SkinnedMeshRenderer target)
        {
            var scratch = new Mesh();
            try { target.BakeMesh(scratch, true); return scratch.vertices.Select(target.transform.TransformPoint).ToArray(); }
            finally { Object.DestroyImmediate(scratch); }
        }

        [Test] public void PhysBonePresenceAndChangedUpstreamHierarchy()
        {
            reportName = "preview-physbone-investigation.json";
            var pbType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone")).First(t => t != null);
            var colliderType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBoneCollider")).First(t => t != null);
            foreach (var branch in new[] { false, true })
            foreach (var withPhysBone in new[] { false, true })
            {
                Fixture(3999, branch);
                if (withPhysBone)
                {
                    var pb = renderer.rootBone.gameObject.AddComponent(pbType);
                    var colliderObject = new GameObject("Collider"); colliderObject.transform.SetParent(renderer.rootBone, false);
                    var collider = colliderObject.AddComponent(colliderType);
                    var serialized = new SerializedObject(pb);
                    serialized.FindProperty("colliders").arraySize = 1;
                    serialized.FindProperty("colliders").GetArrayElementAtIndex(0).objectReferenceValue = collider;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                var analysis = AdjustmentAnalysis.Evaluate(settings);
                report.observations.Add("branch=" + branch + ", PhysBone=" + withPhysBone + ", supported=" + analysis.supported + ", reason=" + analysis.reason);
                Assert.IsTrue(analysis.supported, analysis.reason);
                var originalVertices = WorldVertices(renderer);
                var proxy = Object.Instantiate(renderer.gameObject).GetComponent<SkinnedMeshRenderer>();
                Object.DestroyImmediate(proxy.GetComponent<Settings>()); proxy.gameObject.hideFlags = HideFlags.HideAndDontSave;
                using (var node = branch ? (IRenderFilterNode)new BranchPreviewNode(settings, proxy, analysis) : new SingleBonePreviewNode(settings, proxy, 0))
                {
                    node.OnFrame(renderer, proxy);
                    var actual = WorldVertices(proxy);
                    var expected = originalVertices.Select(v => v + Vector3.right * .1f).ToArray();
                    var error = actual.Zip(expected, Vector3.Distance).Max();
                    report.observations.Add("Direct preview world error=" + error.ToString("R"));
                    Assert.Less(error, .0001f);
                }
                Object.DestroyImmediate(proxy.gameObject);
            }

            Fixture(3999, true);
            var upstream = Object.Instantiate(avatar); upstream.hideFlags = HideFlags.HideAndDontSave;
            var upstreamRenderer = upstream.transform.Find("Target").GetComponent<SkinnedMeshRenderer>();
            var upstreamBone = upstreamRenderer.bones[0];
            var inserted = new GameObject("Extra upstream parent").transform;
            inserted.SetParent(upstreamBone.parent, false); upstreamBone.SetParent(inserted, false);
            var changedProxy = Object.Instantiate(renderer.gameObject).GetComponent<SkinnedMeshRenderer>();
            Object.DestroyImmediate(changedProxy.GetComponent<Settings>()); changedProxy.gameObject.hideFlags = HideFlags.HideAndDontSave;
            changedProxy.bones = upstreamRenderer.bones; changedProxy.rootBone = upstreamRenderer.rootBone;
            var unadjusted = WorldVertices(changedProxy);
            using (var node = new BranchPreviewNode(settings, changedProxy, AdjustmentAnalysis.Evaluate(settings)))
            {
                node.OnFrame(renderer, changedProxy);
                var unchangedError = WorldVertices(changedProxy).Zip(unadjusted, Vector3.Distance).Max();
                report.observations.Add("Extra parent in upstream bone path, delta from unadjusted=" + unchangedError.ToString("R"));
                Assert.Less(unchangedError, .0001f);
            }
            Object.DestroyImmediate(changedProxy.gameObject); Object.DestroyImmediate(upstream);

            // MA ScaleAdjusterPreview places its cloned root below VirtualAvatarRoot.
            // Reproduce only that hierarchy shape, without claiming MA was executed here.
            upstream = Object.Instantiate(avatar); upstream.hideFlags = HideFlags.HideAndDontSave;
            var wrapper = new GameObject("Synthetic virtual avatar wrapper") { hideFlags = HideFlags.HideAndDontSave };
            upstream.transform.SetParent(wrapper.transform, false);
            upstreamRenderer = upstream.transform.Find("Target").GetComponent<SkinnedMeshRenderer>();
            changedProxy = Object.Instantiate(renderer.gameObject).GetComponent<SkinnedMeshRenderer>();
            Object.DestroyImmediate(changedProxy.GetComponent<Settings>()); changedProxy.gameObject.hideFlags = HideFlags.HideAndDontSave;
            changedProxy.bones = upstreamRenderer.bones; changedProxy.rootBone = renderer.rootBone;
            unadjusted = WorldVertices(changedProxy);
            using (var node = new BranchPreviewNode(settings, changedProxy, AdjustmentAnalysis.Evaluate(settings)))
            {
                node.OnFrame(renderer, changedProxy);
                var unchangedError = WorldVertices(changedProxy).Zip(unadjusted, Vector3.Distance).Max();
                report.observations.Add("Extra wrapper above upstream avatar root, delta from unadjusted=" + unchangedError.ToString("R"));
                Assert.Less(unchangedError, .0001f);
            }
            Object.DestroyImmediate(changedProxy.gameObject); Object.DestroyImmediate(wrapper);
            TestContext.Out.WriteLine(JsonUtility.ToJson(report, true));
        }

        [UnityTest] public IEnumerator TraceNotificationsLifecycleAndCosts()
        {
            Fixture(3999, false);
            for (var i = 0; i < 10; i++) yield return null;
            var filter = new AdjusterPreview();
            var groupContext = new ComputeContext("Diagnostic groups");
            var group = filter.GetTargetGroups(groupContext).Single();
            var proxy = Object.Instantiate(renderer.gameObject).GetComponent<SkinnedMeshRenderer>();
            Object.DestroyImmediate(proxy.GetComponent<Settings>()); proxy.gameObject.hideFlags = HideFlags.HideAndDontSave;
            // Let object structure notifications settle before registering the node context.
            for (var i = 0; i < 10; i++) yield return null;
            groupContext = new ComputeContext("Diagnostic groups after proxy");
            group = filter.GetTargetGroups(groupContext).Single();
            var nodeContext = new ComputeContext("Diagnostic node");
            var node = filter.Instantiate(group, new[] { ((Renderer)renderer, (Renderer)proxy) }, nodeContext).Result;
            for (var i = 0; i < 10; i++) yield return null;
            report.observations.Add("Before edit: groupsInvalid=" + groupContext.IsInvalidated + ", nodeInvalid=" + nodeContext.IsInvalidated);
            Assert.IsTrue(AdjusterOperations.Set(settings, new Adjustment { position = Vector3.right * .2f, scale = Vector3.one }, out var reason), reason);
            Undo.FlushUndoRecordObjects();
            for (var i = 0; i < 30; i++) yield return null;
            ComputeContext.FlushInvalidates();
            report.observations.Add("After Set and 30 Editor yields: groupsInvalid=" + groupContext.IsInvalidated + ", nodeInvalid=" + nodeContext.IsInvalidated);
            node.Dispose(); Object.DestroyImmediate(proxy.gameObject);

            foreach (var branch in new[] { false, true })
            foreach (var vertexCount in new[] { 3999, 39999 })
            {
                Fixture(vertexCount, branch);
                var analysis = AdjustmentAnalysis.Evaluate(settings);
                proxy = Object.Instantiate(renderer.gameObject).GetComponent<SkinnedMeshRenderer>();
                Object.DestroyImmediate(proxy.GetComponent<Settings>()); proxy.gameObject.hideFlags = HideFlags.HideAndDontSave;
                node = branch ? (IRenderFilterNode)new BranchPreviewNode(settings, proxy, analysis) : new SingleBonePreviewNode(settings, proxy, 0);
                Measure((branch ? "branch" : "single") + ".OnFrame", 0, () => {
                    proxy.sharedMesh = renderer.sharedMesh; proxy.bones = renderer.bones; proxy.rootBone = renderer.rootBone;
                    node.OnFrame(renderer, proxy);
                });
                settings.enabled = false;
                Measure((branch ? "branch" : "single") + ".OnFrame.disabled", 0, () => {
                    proxy.sharedMesh = renderer.sharedMesh; proxy.bones = renderer.bones; proxy.rootBone = renderer.rootBone;
                    node.OnFrame(renderer, proxy);
                });
                settings.enabled = true;
                node.Dispose(); Object.DestroyImmediate(proxy.gameObject);
                var scratch = new Mesh();
                Measure((branch ? "branch" : "single") + ".BakeMesh.only", 0, () => renderer.BakeMesh(scratch, true));
                Measure((branch ? "branch" : "single") + ".ReadVertices.only", 0, () => GC.KeepAlive(scratch.vertices));
                var cachedVertices = scratch.vertices;
                var toBounds = AdjustmentMath.BoundsFrame(renderer).worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                Measure((branch ? "branch" : "single") + ".BoundsLoop.only", 0, () => {
                    var bounds = renderer.localBounds;
                    foreach (var vertex in cachedVertices) bounds.Encapsulate(toBounds.MultiplyPoint3x4(vertex));
                    GC.KeepAlive(bounds);
                });
                Measure((branch ? "branch" : "single") + ".IncludeCurrentShape", 0, () => AdjustmentMath.IncludeCurrentShape(renderer, renderer.localBounds, scratch));
                Object.DestroyImmediate(scratch);
            }

            Fixture(3999, false);
            var extras = new GameObject("Unrelated components");
            foreach (var count in new[] { 0, 200, 1000 })
            {
                while (extras.transform.childCount < count)
                {
                    var go = new GameObject("Unrelated"); go.transform.SetParent(extras.transform, false); go.AddComponent<BoxCollider>();
                }
                Measure("Evaluate", count, () => AdjustmentAnalysis.Evaluate(settings));
                Measure("InitializePivot.alreadyInitialized", count, () => AdjusterOperations.InitializePivot(settings, out _));
                Measure("Validate", count, () => AdjusterOperations.Validate(settings, settings.adjustment, out _));
                var step = 0;
                Measure("Set", count, () => { var value = settings.adjustment; value.position.x = .1f + (++step % 2) * .01f; AdjusterOperations.Set(settings, value, out _); });
                Measure("GetTargetGroups", count, () => { var ctx = new ComputeContext("Diagnostic group cost"); filter.GetTargetGroups(ctx); ctx.Invalidate(); ComputeContext.FlushInvalidates(); });
                settings.enabled = false;
                Measure("GetTargetGroups.disabled", count, () => { var ctx = new ComputeContext("Diagnostic disabled cost"); filter.GetTargetGroups(ctx); ctx.Invalidate(); ComputeContext.FlushInvalidates(); });
                settings.enabled = true;
                var saved = settings.adjustment; settings.adjustment = Adjustment.Identity;
                Measure("GetTargetGroups.identity", count, () => { var ctx = new ComputeContext("Diagnostic identity cost"); filter.GetTargetGroups(ctx); ctx.Invalidate(); ComputeContext.FlushInvalidates(); });
                settings.adjustment = saved;
            }
            Object.DestroyImmediate(extras);

            Fixture(3999, true);
            for (var i = 0; i < 10; i++) yield return null;
            var lifecycleContext = new ComputeContext("Preview scene lifecycle unrelated settings");
            lifecycleContext.Observe(settings);
            var created = 0; var closed = 0;
            void onCreated(UnityEngine.SceneManagement.Scene s, NewSceneSetup setup, NewSceneMode mode) { created++; }
            void onClosed(UnityEngine.SceneManagement.Scene s) { closed++; }
            EditorSceneManager.newSceneCreated += onCreated; EditorSceneManager.sceneClosed += onClosed;
            try
            {
                var scene = EditorSceneManager.NewPreviewScene();
                for (var i = 0; i < 10; i++) yield return null;
                report.observations.Add("NewPreviewScene: newSceneCreated=" + created + ", unrelatedSettingsInvalid=" + lifecycleContext.IsInvalidated);
                EditorSceneManager.ClosePreviewScene(scene);
                for (var i = 0; i < 10; i++) yield return null;
                report.observations.Add("ClosePreviewScene: sceneClosed=" + closed + ", unrelatedSettingsInvalid=" + lifecycleContext.IsInvalidated);
            }
            finally { EditorSceneManager.newSceneCreated -= onCreated; EditorSceneManager.sceneClosed -= onClosed; }
            TestContext.Out.WriteLine(JsonUtility.ToJson(report, true));
        }
    }
}
