using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kakinatsu.UnityTools.AnimationClipReferenceSwapper;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static class AnimationClipReferenceSwapperValidation
{
    private const string Folder = "Assets/AnimationSwapperValidation";
    private static readonly List<string> Results = new List<string>();
    private static GameObject avatar;
    private static Mesh faceMesh, bodyMesh;
    private static AnimationClip clip;
    private static Material material;
    private static ReferenceSwapperWindow window;
    private static string output;
    private static int guiTicks;
    private static int guiStage;
    private static float editHeightBefore, editHeightSmaller;
    private static AnimationSwapperPickerProbe pickerHost;
    private static SearchPicker picker;
    private static string picked;
    private static readonly List<string> GuiErrors = new List<string>();
    private static Dictionary<string, PathMapping> Paths() => new Dictionary<string, PathMapping>(StringComparer.Ordinal);
    private static Dictionary<string, string> Shapes() => new Dictionary<string, string>(StringComparer.Ordinal);
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static void Test(string name, Action action) { action(); Results.Add("PASS " + name); Debug.Log("AS TEST PASS: " + name); }
    private static void Throws(Action action, string message)
    {
        bool threw = false;
        try { action(); } catch (Exception) { threw = true; }
        Assert(threw, message);
    }
    private static void Setup()
    {
        Assert(new DirectoryInfo(Application.dataPath).Parent.Name == ".ValidationProject", "Use the isolated validation project only.");
        output = Path.GetFullPath(Path.Combine(Application.dataPath, "../../.ValidationResults"));
        Directory.CreateDirectory(output);
        if (AssetDatabase.IsValidFolder(Folder)) AssetDatabase.DeleteAsset(Folder);
        AssetDatabase.CreateFolder("Assets", "AnimationSwapperValidation");
        avatar = new GameObject("Plum"); avatar.AddComponent<Animator>();
        foreach (string path in new[] { "Armature/Hips/Tail/Tail_1/Tail_2/End", "Body", "Face", "A", "B", "C", "Inactive", "日本語/記号★ 空白" }) Add(path);
        avatar.transform.Find("Inactive").gameObject.SetActive(false);
        faceMesh = MakeMesh("Smile", "Name.With.Dot");
        bodyMesh = MakeMesh("Other");
        AssetDatabase.CreateAsset(faceMesh, Folder + "/Face.asset");
        AssetDatabase.CreateAsset(bodyMesh, Folder + "/Body.asset");
        Add("Body").gameObject.AddComponent<SkinnedMeshRenderer>().sharedMesh = bodyMesh;
        Add("Face").gameObject.AddComponent<SkinnedMeshRenderer>().sharedMesh = faceMesh;
        material = new Material(Shader.Find("Standard"));
        AssetDatabase.CreateAsset(material, Folder + "/Material.mat");
        Add("A").gameObject.AddComponent<MeshRenderer>();
        Add("B").gameObject.AddComponent<MeshRenderer>();
        clip = new AnimationClip { name = "Chocola", frameRate = 30, wrapMode = WrapMode.Loop };
        var curve = new AnimationCurve(new Keyframe(0, 1, 0, 2, .25f, .35f), new Keyframe(1, 3, 2, 0, .2f, .4f));
        var keys = curve.keys;
        keys[0].weightedMode = WeightedMode.Both; keys[1].weightedMode = WeightedMode.Both;
        curve.keys = keys;
        AnimationUtility.SetEditorCurve(clip, Float("Armature/Hips/Tail/Tail001/Tail002", "m_LocalPosition.x"), curve);
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer), "blendShape.MouthSmile"), AnimationCurve.Linear(0, 0, 1, 80));
        AnimationUtility.SetEditorCurve(clip, Float("A", "m_LocalPosition.y"), AnimationCurve.Linear(0, 5, 1, 7));
        AnimationUtility.SetEditorCurve(clip, Float("B", "m_LocalPosition.y"), AnimationCurve.Linear(0, 15, 1, 17));
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.DiscreteCurve("A", typeof(GameObject), "m_IsActive"), AnimationCurve.Constant(0, 1, 1));
        AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("A", typeof(MeshRenderer), "m_Materials.Array.data[0]"), new[] { new ObjectReferenceKeyframe { time = 0, value = material }, new ObjectReferenceKeyframe { time = 1, value = null } });
        AnimationUtility.SetEditorCurve(clip, Float("", "m_LocalScale.x"), AnimationCurve.Constant(0, 1, 1));
        var settings = AnimationUtility.GetAnimationClipSettings(clip); settings.loopTime = true; settings.cycleOffset = .25f;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        AnimationUtility.SetAnimationEvents(clip, new[] { new AnimationEvent { time = .25f, functionName = "Example", stringParameter = "keep", intParameter = 4, floatParameter = 2.5f, objectReferenceParameter = material } });
        AssetDatabase.CreateAsset(clip, Folder + "/Source.anim");
        AssetDatabase.SaveAssets();
    }
    private static Transform Add(string path)
    {
        Transform parent = avatar.transform;
        foreach (string part in path.Split('/'))
        {
            var child = parent.Find(part);
            if (!child) { child = new GameObject(part).transform; child.SetParent(parent, false); }
            parent = child;
        }
        return parent;
    }
    private static Mesh MakeMesh(params string[] names)
    {
        var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }, triangles = new[] { 0, 1, 2 } };
        foreach (string name in names) mesh.AddBlendShapeFrame(name, 100, new[] { Vector3.one * .1f, Vector3.zero, Vector3.zero }, new Vector3[3], new Vector3[3]);
        return mesh;
    }
    private static EditorCurveBinding Float(string path, string property) => EditorCurveBinding.FloatCurve(path, typeof(Transform), property);
    private static void TailMap(Dictionary<string, PathMapping> paths)
    {
        paths["Armature/Hips/Tail/Tail001"] = new PathMapping { Value = "Tail_1" };
        paths["Armature/Hips/Tail/Tail001/Tail002"] = new PathMapping { Value = "Tail_2" };
    }
    private static void ShapeMap(ClipSnapshot snapshot, Dictionary<string, PathMapping> paths, Dictionary<string, string> shapes)
    {
        paths["Body"] = new PathMapping { Mode = MappingMode.FullPath, Value = "Face" };
        shapes[ClipSnapshot.ShapeKey(snapshot.Curves.Single(x => x.Shape != null))] = "Smile";
    }
    public static void Run()
    {
        Exception error = null;
        try
        {
            Setup();
            var snapshot = new ClipSnapshot(clip);
            string sourceHash = ClipSnapshot.Hash(clip);
            using (var target = new TargetHierarchy(avatar))
            {
                Test("Euler and quaternion rotation channels resolve without intentional markers", () =>
                {
                    foreach (string prefix in new[] { "localEulerAnglesRaw", "localEulerAnglesBaked", "localEulerAngles", "m_LocalRotation" })
                        foreach (char axis in (prefix == "m_LocalRotation" ? "xyzw" : "xyz"))
                            foreach (string path in new[] { "A", "" })
                                Assert(target.Check(Float(path, prefix + "." + axis)) == "存在する", "rotation channel unresolved: " + prefix + "." + axis);
                });
                Test("Unknown rotation names, wrong types, curve flags and missing nodes remain unresolved", () =>
                {
                    foreach (string property in new[] { "localEulerAnglesRaw.w", "localEulerAnglesRaw.xx", "localEulerAnglesRawFake.x", "localEulerAnglesRaw.x.extra", "m_LocalRotation.q", "Unknown.x" })
                        Assert(target.Check(Float("A", property)) != "存在する", "unsupported property accepted: " + property);
                    Assert(target.Check(EditorCurveBinding.FloatCurve("A", typeof(MeshRenderer), "localEulerAnglesRaw.x")) != "存在する", "wrong component accepted");
                    Assert(target.Check(EditorCurveBinding.PPtrCurve("A", typeof(Transform), "localEulerAnglesRaw.x")) != "存在する", "PPtr rotation accepted");
                    Assert(target.Check(EditorCurveBinding.DiscreteCurve("A", typeof(Transform), "localEulerAnglesRaw.x")) != "存在する", "discrete rotation accepted");
                    Assert(target.Check(Float("Absent", "localEulerAnglesRaw.x")) == "オブジェクトなし", "missing object suppressed");
                    Assert(target.Check(EditorCurveBinding.PPtrCurve("A", typeof(Transform), "m_LocalPosition.x")) != "存在する", "object-reference curve accepted on numeric property");
                    Assert(target.Check(EditorCurveBinding.FloatCurve("A", typeof(MeshRenderer), "m_Materials.Array.data[0]")) != "存在する", "numeric curve accepted on object-reference property");
                    Assert(target.Check(EditorCurveBinding.PPtrCurve("Face", typeof(SkinnedMeshRenderer), "blendShape.Smile")) != "存在する", "object-reference shape accepted");
                });
                Test("Mixed rotation modes and Transform/RectTransform aliases collide before save", () =>
                {
                    var mixed = new AnimationClip();
                    try
                    {
                        AnimationUtility.SetEditorCurve(mixed, Float("A", "localEulerAnglesRaw.x"), AnimationCurve.Linear(0, 0, 1, 45));
                        AnimationUtility.SetEditorCurve(mixed, Float("B", "m_LocalRotation.w"), AnimationCurve.Constant(0, 1, 1));
                        var snap = new ClipSnapshot(mixed);
                        Assert(snap.Curves.Any(x => x.Binding.propertyName.StartsWith("localEulerAnglesRaw")) && snap.Curves.Any(x => x.Binding.propertyName.StartsWith("m_LocalRotation")), "mixed rotation fixture incorrect");
                        var paths = Paths(); paths["A"] = new PathMapping { Value = "C" }; paths["B"] = new PathMapping { Value = "C" };
                        var plan = RemapPlanner.Build(snap, target, paths, Shapes());
                        Assert(!plan.CanSave && plan.Errors.Any(x => x.StartsWith("回転形式の衝突")), "mixed rotations were accepted");
                        Throws(() => ClipRemapWriter.Save(snap, target, paths, Shapes(), Folder + "/MixedRotation.anim", _ => true), "mixed rotations wrote output");
                        Assert(!File.Exists(Folder + "/MixedRotation.anim"), "mixed rotation output exists");
                        var alias = new AnimationClip();
                        try
                        {
                            AnimationUtility.SetEditorCurve(alias, Float("A", "m_LocalPosition.x"), AnimationCurve.Constant(0, 1, 1));
                            AnimationUtility.SetEditorCurve(alias, EditorCurveBinding.FloatCurve("B", typeof(RectTransform), "m_LocalPosition.x"), AnimationCurve.Constant(0, 1, 2));
                            Assert(!RemapPlanner.Build(new ClipSnapshot(alias), target, paths, Shapes()).CanSave, "transform alias collision accepted");
                        }
                        finally { Object.DestroyImmediate(alias); }
                    }
                    finally { Object.DestroyImmediate(mixed); }
                });
                Test("Invalid output names are refused while normal Unicode filenames are allowed", () =>
                {
                    foreach (string name in new[] { ".anim", " .anim", "A?.anim", "A:stream.anim", "NUL.anim", "COM1.anim", "A\nB.anim", "A.anim ", "../A.anim" })
                        Throws(() => ClipRemapWriter.ValidatePath(Folder + "/" + name), "invalid output name accepted: " + name);
                    ClipRemapWriter.ValidatePath(Folder + "/日本語 Clip.anim");
                    Throws(() => ClipRemapWriter.ValidatePath("Assets/.Hidden/A.anim"), "ignored folder accepted");
                });
                Test("Large unresolved confirmations are bounded and exclude intentional targets", () =>
                {
                    var displayPlan = new RemapPlan();
                    for (int i = 0; i < 30; i++)
                        displayPlan.Curves.Add(new PlannedCurve { Source = snapshot.Curves.First(), Destination = Float(new string('A', 1000) + i, "m_LocalPosition.x"), Status = new string('B', 1000) });
                    displayPlan.Curves.Add(new PlannedCurve { Source = snapshot.Curves.First(), Destination = Float("Marked", "m_LocalPosition.x"), Status = "オブジェクトなし", Intentional = true });
                    string summary = ReferenceSwapperWindow.UnresolvedSummary(displayPlan);
                    Assert(summary.Length < 1200 && summary.Contains("ほか 25 件") && summary.Contains("全文・全件") && !summary.Contains("Marked"), "unresolved summary was unbounded or incorrect");
                });
                foreach (string prefix in new[] { "localEulerAnglesRaw", "localEulerAnglesBaked", "localEulerAngles", "m_LocalRotation" })
                    Test(prefix + " rotation remap preserves curves and plays on the new bone after save/reload", () => CheckRotationRemap(target, prefix));
                Test("Missing nodes include unanimated ancestors and identify unresolved parents", () =>
                {
                    Assert(snapshot.Paths.Contains("Armature/Hips/Tail/Tail001"), "middle node absent");
                    Assert(target.NodeStatus("Armature/Hips/Tail/Tail001") == "オブジェクトなし", "missing node not found");
                    Assert(target.NodeStatus("Armature/Hips/Tail/Tail001/Tail002").StartsWith("親が未解決"), "parent status absent");
                });
                Test("Tail001 and Tail002 remap together, independently of mapping order", () =>
                {
                    var paths = Paths(); TailMap(paths);
                    string old = "Armature/Hips/Tail/Tail001/Tail002";
                    Assert(RemapPlanner.Resolve(old, paths) == "Armature/Hips/Tail/Tail_1/Tail_2", "tail path incorrect");
                    var plan = RemapPlanner.Build(snapshot, target, paths, Shapes());
                    Assert(plan.Curves.Single(x => x.Source.Binding.path == old).Status == "存在する", "mapped tail unresolved");
                    Assert(RemapPlanner.Resolve(old, paths.Reverse().ToDictionary(x => x.Key, x => x.Value)) == RemapPlanner.Resolve(old, paths), "order dependent");
                });
                Test("Explicit child destinations override parent names and propagate to descendants", () =>
                {
                    var paths = Paths(); TailMap(paths);
                    paths["Armature/Hips/Tail/Tail001/Tail002"] = new PathMapping { Mode = MappingMode.FullPath, Value = "A" };
                    Assert(RemapPlanner.Resolve("Armature/Hips/Tail/Tail001/Tail002/End", paths) == "A/End", "explicit precedence lost");
                    Assert(RemapPlanner.Resolve("Armature/Hips/Tail/Tail001Extra", paths).EndsWith("Tail001Extra"), "substring rewritten");
                    paths.Remove("Armature/Hips/Tail/Tail001/Tail002");
                    Assert(RemapPlanner.Resolve("Armature/Hips/Tail/Tail001/Tail002", paths).EndsWith("Tail_1/Tail002"), "single reset lost parent");
                });
                Test("Blend shape destinations use the new mesh and preserve dotted names", () =>
                {
                    var paths = Paths(); var shapes = Shapes(); ShapeMap(snapshot, paths, shapes);
                    var planned = RemapPlanner.Build(snapshot, target, paths, shapes).Curves.Single(x => x.Source.Shape != null);
                    Assert(planned.Destination.path == "Face" && planned.Destination.propertyName == "blendShape.Smile" && planned.Status == "存在する", "shape remap failed");
                    Assert(target.Shapes("Face").Contains("Name.With.Dot"), "dot name lost");
                    Assert(!target.Shapes("Body").Contains("Smile"), "old mesh candidates reused");
                    var binding = planned.Destination; binding.propertyName = "blendShape.Name.With.Dot";
                    Assert(target.Check(binding) == "存在する", "dotted property not resolved");
                });
                Test("Valid references can be changed and root/Unicode/inactive candidates remain selectable", () =>
                {
                    var paths = Paths(); paths["A"] = new PathMapping { Value = "C" };
                    Assert(RemapPlanner.Build(snapshot, target, paths, Shapes()).Curves.Any(x => x.Source.Binding.path == "A" && x.Changed), "valid binding not editable");
                    Assert(target.Selectable("") && target.Selectable("Inactive") && target.Selectable("日本語/記号★ 空白"), "candidates missing");
                    Assert(RemapPlanner.Validate(new PathMapping { Value = "日本語★ 空白" }) == null, "Unicode rejected");
                    Assert(RemapPlanner.Resolve("A", new Dictionary<string, PathMapping> { ["A"] = new PathMapping { Mode = MappingMode.FullPath, Root = true } }) == "", "root mapping failed");
                });
                Test("Invalid names, absolute paths, blank edits and orphaned mappings block save", () =>
                {
                    foreach (string value in new[] { "", "A/B", ".", "..", "A\\B", "A\nB" }) Assert(RemapPlanner.Validate(new PathMapping { Value = value }) != null, "invalid name accepted");
                    foreach (string value in new[] { "/A", "A/", "A//B", "A/../B", "C:/A" }) Assert(RemapPlanner.Validate(new PathMapping { Mode = MappingMode.FullPath, Value = value }) != null, "invalid path accepted");
                    var paths = Paths(); paths["Gone"] = new PathMapping { Value = "A" };
                    Assert(!RemapPlanner.Build(snapshot, target, paths, Shapes()).CanSave, "orphan accepted");
                });
                Test("Collisions with unchanged curves block save while swaps and chains retain both", () =>
                {
                    var paths = Paths(); paths["A"] = new PathMapping { Value = "B" };
                    Assert(!RemapPlanner.Build(snapshot, target, paths, Shapes()).CanSave, "collision accepted");
                    paths["B"] = new PathMapping { Value = "A" };
                    Assert(RemapPlanner.Build(snapshot, target, paths, Shapes()).CanSave, "swap blocked");
                    paths["B"].Value = "C";
                    Assert(RemapPlanner.Build(snapshot, target, paths, Shapes()).CanSave, "chain blocked");
                });
                Test("Unresolved confirmation can cancel without creating a file", () =>
                {
                    string path = Folder + "/Cancelled.anim";
                    Assert(ClipRemapWriter.Save(snapshot, target, Paths(), Shapes(), path, _ => false) == null, "cancel returned asset");
                    Assert(!File.Exists(path) && !File.Exists(path + ".meta"), "cancel wrote file");
                });
                Test("Intentional markers cover original descendants and individual shapes without changing bindings", () =>
                {
                    var markers = new HashSet<string>(StringComparer.Ordinal) { "p:Armature/Hips/Tail/Tail001" };
                    string shapeKey = "s:" + ClipSnapshot.ShapeKey(snapshot.Curves.Single(x => x.Shape != null));
                    var partial = RemapPlanner.Build(snapshot, target, Paths(), Shapes(), markers);
                    Assert(partial.IntentionalCount == 1 && partial.UnresolvedCount == 1, "path marker hid unrelated missing shape");
                    Assert(!RemapPlanner.IsPathIntentional("Armature/Hips/Tail/Tail001Extra", markers), "marker leaked into sibling prefix");
                    markers.Add(shapeKey);
                    var planned = RemapPlanner.Build(snapshot, target, Paths(), Shapes(), markers);
                    Assert(planned.UnresolvedCount == 0 && planned.IntentionalCount == 2 && planned.CanSave, "missing markers still require confirmation");
                    Assert(planned.Curves.All(x => !x.Changed), "markers rewrote bindings");
                    Assert(!planned.Curves.Single(x => x.Source.Binding.path == "A" && !x.Source.IsObject && !x.Source.Binding.isDiscreteCurve).Intentional, "unrelated curve marked");
                    var paths = Paths(); TailMap(paths);
                    var resolved = RemapPlanner.Build(snapshot, target, paths, Shapes(), markers);
                    Assert(resolved.IntentionalCount == 1 && resolved.Curves.Single(x => x.Source.Binding.path.EndsWith("Tail002")).DisplayStatus == "マーカー付き（存在する）", "resolved marker reported missing");
                    markers.Clear();
                    Assert(RemapPlanner.Build(snapshot, target, Paths(), Shapes(), markers).UnresolvedCount == 2, "cleared markers failed to restore warnings");
                });
                Test("Intentional unresolved output keeps every curve and skips unresolved confirmation", () =>
                {
                    var markers = new HashSet<string>(StringComparer.Ordinal) { "p:Armature/Hips/Tail/Tail001", "s:" + ClipSnapshot.ShapeKey(snapshot.Curves.Single(x => x.Shape != null)) };
                    bool asked = false;
                    var saved = ClipRemapWriter.Save(snapshot, target, Paths(), Shapes(), Folder + "/Intentional.anim", _ => { asked = true; return false; }, markers);
                    Assert(saved && !asked, "intentional-only save still prompted");
                    Assert(new ClipSnapshot(saved).Curves.Count == snapshot.Curves.Count, "marked curves removed");
                    ClipRemapWriter.Verify(snapshot, RemapPlanner.Build(snapshot, target, Paths(), Shapes(), markers), saved);
                    markers.Remove("s:" + ClipSnapshot.ShapeKey(snapshot.Curves.Single(x => x.Shape != null)));
                    Assert(ClipRemapWriter.Save(snapshot, target, Paths(), Shapes(), Folder + "/PartialIntentional.anim", remaining =>
                    {
                        Assert(remaining.UnresolvedCount == 1 && remaining.Curves.Where(x => x.Unresolved).All(x => x.Source.Shape != null), "confirmation included marked bones");
                        return false;
                    }, markers) == null, "partial confirmation could not cancel");
                });
                Test("Markers cannot bypass invalid inputs, collisions or stale marker keys", () =>
                {
                    var markers = new HashSet<string>(StringComparer.Ordinal) { "p:" };
                    var paths = Paths(); paths["A"] = new PathMapping { Value = "B" };
                    Assert(!RemapPlanner.Build(snapshot, target, paths, Shapes(), markers).CanSave, "marker hid collision");
                    paths["A"].Value = "";
                    Assert(!RemapPlanner.Build(snapshot, target, paths, Shapes(), markers).CanSave, "marker hid blank input");
                    markers.Add("p:Gone");
                    Assert(!RemapPlanner.Build(snapshot, target, Paths(), Shapes(), markers).CanSave, "orphan marker accepted");
                    markers.Clear(); markers.Add("p:Armature/Hips/Tail/Tail001");
                    Throws(() => ClipRemapWriter.Save(snapshot, target, Paths(), Shapes(), Folder + "/ChangedMarker.anim", _ => { markers.Clear(); return true; }, markers), "marker changes during dialog accepted");
                    Assert(!File.Exists(Folder + "/ChangedMarker.anim"), "changed marker wrote output");
                });
                Test("Unresolved bindings are retained when explicitly confirmed", () =>
                {
                    var saved = ClipRemapWriter.Save(snapshot, target, Paths(), Shapes(), Folder + "/Unresolved.anim", _ => true);
                    Assert(new ClipSnapshot(saved).Curves.Count == snapshot.Curves.Count, "unresolved curves dropped");
                });
                Test("Independent output preserves keys, tangents, flags, object values, settings and events", () =>
                {
                    var paths = Paths(); TailMap(paths); var shapes = Shapes(); ShapeMap(snapshot, paths, shapes);
                    paths["A"] = new PathMapping { Value = "B" }; paths["B"] = new PathMapping { Value = "A" };
                    var saved = ClipRemapWriter.Save(snapshot, target, paths, shapes, Folder + "/Remapped.anim", _ => true);
                    Assert(saved && AssetDatabase.AssetPathToGUID(Folder + "/Source.anim") != AssetDatabase.AssetPathToGUID(Folder + "/Remapped.anim"), "GUID not new");
                    var y = AnimationUtility.GetEditorCurve(saved, Float("B", "m_LocalPosition.y"));
                    Assert(y.Evaluate(.5f) == 6, "swap overwrote A keys");
                    Assert(AnimationUtility.GetEditorCurve(saved, Float("A", "m_LocalPosition.y")).Evaluate(.5f) == 16, "swap overwrote B keys");
                    saved.SampleAnimation(avatar, .5f);
                    Assert(Mathf.Abs(Add("Armature/Hips/Tail/Tail_1/Tail_2").localPosition.x - AnimationUtility.GetEditorCurve(clip, Float("Armature/Hips/Tail/Tail001/Tail002", "m_LocalPosition.x")).Evaluate(.5f)) < .001f, "sample differs");
                    Assert(Mathf.Abs(Add("Face").GetComponent<SkinnedMeshRenderer>().GetBlendShapeWeight(0) - 40) < .001f, "shape playback failed");
                });
                Test("Existing output, metadata-only output and Packages paths cannot be overwritten", () =>
                {
                    string hash = ClipSnapshot.Hash(AssetDatabase.LoadAssetAtPath<AnimationClip>(Folder + "/Remapped.anim"));
                    Throws(() => ClipRemapWriter.Save(snapshot, target, Paths(), Shapes(), Folder + "/Remapped.anim", _ => true), "overwrite accepted");
                    Assert(hash == ClipSnapshot.Hash(AssetDatabase.LoadAssetAtPath<AnimationClip>(Folder + "/Remapped.anim")), "existing changed");
                    File.WriteAllText(Folder + "/MetaOnly.anim.meta", "reserved");
                    Throws(() => ClipRemapWriter.ValidatePath(Folder + "/MetaOnly.anim"), "orphan meta overwritten");
                    File.Delete(Folder + "/MetaOnly.anim.meta");
                    Throws(() => ClipRemapWriter.ValidatePath("Packages/output.anim"), "Packages output accepted");
                });
                Test("Changes during unresolved confirmation invalidate the save", () =>
                {
                    var paths = Paths();
                    Throws(() => ClipRemapWriter.Save(snapshot, target, paths, Shapes(), Folder + "/ChangedPlan.anim", _ => { paths["A"] = new PathMapping { Value = "C" }; return true; }), "changed plan saved");
                    Assert(!File.Exists(Folder + "/ChangedPlan.anim"), "changed plan wrote output");
                });
                Test("Stale hierarchy and same-count source curve edits invalidate the save", () =>
                {
                    Add("A").name = "Renamed";
                    Assert(!target.MatchesCurrent(), "hierarchy change not detected");
                    Throws(() => ClipRemapWriter.Save(snapshot, target, Paths(), Shapes(), Folder + "/Stale.anim", _ => true), "stale target saved");
                    Add("Renamed").name = "A";
                    var old = AnimationUtility.GetEditorCurve(clip, Float("A", "m_LocalPosition.y"));
                    AnimationUtility.SetEditorCurve(clip, Float("A", "m_LocalPosition.y"), AnimationCurve.Constant(0, 1, 44));
                    Throws(() => ClipRemapWriter.Save(snapshot, target, Paths(), Shapes(), Folder + "/StaleClip.anim", _ => true), "stale clip saved");
                    AnimationUtility.SetEditorCurve(clip, Float("A", "m_LocalPosition.y"), old);
                });
            }
            Test("Duplicate siblings, slash names, missing components and null meshes are diagnosed", () =>
            {
                var duplicate = new GameObject("A"); duplicate.transform.SetParent(avatar.transform);
                var slash = new GameObject("Slash/Name"); slash.transform.SetParent(avatar.transform);
                Add("NullMesh").gameObject.AddComponent<SkinnedMeshRenderer>();
                using (var target = new TargetHierarchy(avatar))
                {
                    Assert(!target.Selectable("A") && !target.Selectable("Slash/Name"), "ambiguous candidate selectable");
                    Assert(target.Check(EditorCurveBinding.FloatCurve("C", typeof(SkinnedMeshRenderer), "blendShape.Smile")).StartsWith("コンポーネントなし"), "component missing not identified");
                    Assert(target.Check(EditorCurveBinding.FloatCurve("NullMesh", typeof(SkinnedMeshRenderer), "blendShape.Smile")) == "Mesh なし", "null mesh not identified");
                }
                Object.DestroyImmediate(duplicate); Object.DestroyImmediate(slash);
            });
            Test("RectTransform Euler rotations also remap and play without suppressing missing components", () =>
            {
                var rectSource = new GameObject("RectOriginal", typeof(RectTransform)); rectSource.transform.SetParent(avatar.transform, false);
                var rectDestination = new GameObject("RectRemapped", typeof(RectTransform)); rectDestination.transform.SetParent(avatar.transform, false);
                try
                {
                    using (var target = new TargetHierarchy(avatar))
                    {
                        Assert(target.Check(EditorCurveBinding.FloatCurve("A", typeof(RectTransform), "localEulerAnglesRaw.x")).StartsWith("コンポーネントなし"), "missing RectTransform accepted");
                        CheckRotationRemap(target, "localEulerAnglesRaw", "RectOriginal", "RectRemapped", typeof(RectTransform));
                    }
                }
                finally { Object.DestroyImmediate(rectSource); Object.DestroyImmediate(rectDestination); }
            });
            Test("Prefab assets load read-only and generate the same remap result", () =>
            {
                var prefab = PrefabUtility.SaveAsPrefabAsset(avatar, Folder + "/Target.prefab");
                string original = File.ReadAllText(Folder + "/Target.prefab");
                var freshSnapshot = new ClipSnapshot(clip);
                using (var target = new TargetHierarchy(prefab))
                {
                    Assert(target.MatchesCurrent(), "fresh prefab differs");
                    var paths = Paths(); TailMap(paths); var shapes = Shapes(); ShapeMap(freshSnapshot, paths, shapes);
                    Assert(ClipRemapWriter.Save(freshSnapshot, target, paths, shapes, Folder + "/FromPrefab.anim", _ => true), "prefab save failed");
                }
                Assert(File.ReadAllText(Folder + "/Target.prefab") == original, "prefab changed");
            });
            Test("Embedded source clips can be copied without modifying their container", () =>
            {
                var container = ScriptableObject.CreateInstance<AnimationSwapperContainer>();
                AssetDatabase.CreateAsset(container, Folder + "/Container.asset");
                var embedded = Object.Instantiate(clip); embedded.name = "Embedded";
                AssetDatabase.AddObjectToAsset(embedded, container); AssetDatabase.SaveAssets();
                string original = File.ReadAllText(Folder + "/Container.asset");
                using (var target = new TargetHierarchy(avatar))
                    Assert(ClipRemapWriter.Save(new ClipSnapshot(embedded), target, Paths(), Shapes(), Folder + "/FromEmbedded.anim", _ => true), "embedded source failed");
                Assert(File.ReadAllText(Folder + "/Container.asset") == original, "container changed");
            });
            Test("Root Transform remains editable while Animator dedicated channels are preserved", () =>
            {
                var special = new AnimationClip();
                AnimationUtility.SetEditorCurve(special, Float("", "m_LocalScale.x"), AnimationCurve.Constant(0, 1, 1));
                AnimationUtility.SetEditorCurve(special, EditorCurveBinding.FloatCurve("", typeof(Animator), "RootT.x"), AnimationCurve.Linear(0, 0, 1, 1));
                var snap = new ClipSnapshot(special);
                Assert(!snap.Curves.Single(x => x.Binding.type == typeof(Transform)).Protected, "root Transform protected");
                Assert(snap.Curves.Single(x => x.Binding.type == typeof(Animator)).Protected, "dedicated Animator channel editable");
                using (var target = new TargetHierarchy(avatar))
                {
                    var paths = Paths(); paths[""] = new PathMapping { Mode = MappingMode.FullPath, Value = "C" };
                    var planned = RemapPlanner.Build(snap, target, paths, Shapes());
                    Assert(planned.Curves.Single(x => x.Source.Protected).Destination.path == "", "protected channel moved");
                    var marked = RemapPlanner.Build(snap, target, paths, Shapes(), new HashSet<string> { "p:" });
                    Assert(!marked.Curves.Single(x => x.Source.Protected).Intentional, "protected Animator channel marked");
                    ClipRemapWriter.Save(snap, target, paths, Shapes(), Folder + "/Dedicated.anim", _ => true);
                }
                Object.DestroyImmediate(special);
            });
            Test("Analysis and writes leave the source clip content intact", () => Assert(sourceHash == ClipSnapshot.Hash(clip), "source content changed"));
            Test("5,000-binding and 5,000-transform analysis performance", () =>
            {
                var large = new GameObject("PerformanceTarget");
                var largeClip = new AnimationClip();
                try
                {
                    for (int i = 0; i < 5000; i++) { var go = new GameObject("Bone" + i); go.transform.SetParent(large.transform); }
                    var bindings = Enumerable.Range(0, 5000).Select(i => Float("Bone" + i, "m_LocalPosition.x")).ToArray();
                    AnimationUtility.SetEditorCurves(largeClip, bindings, Enumerable.Range(0, 5000).Select(_ => AnimationCurve.Linear(0, 0, 1, 1)).ToArray());
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    var snap = new ClipSnapshot(largeClip);
                    using (var target = new TargetHierarchy(large))
                    {
                        var plan = RemapPlanner.Build(snap, target, Paths(), Shapes());
                        Assert(target.Objects.Count == 5001 && plan.Curves.Count == 5000 && plan.UnresolvedCount == 0, "large analysis incorrect");
                    }
                    watch.Stop(); Results.Add("Analyze 5,000 bindings / transforms: " + watch.ElapsedMilliseconds + " ms");
                }
                finally { Object.DestroyImmediate(large); Object.DestroyImmediate(largeClip); }
            });
        }
        catch (Exception ex) { error = ex; }
        finally { if (avatar) Object.DestroyImmediate(avatar); }
        Finish(error, false);
    }
    private static void CheckRotationRemap(TargetHierarchy target, string prefix, string sourcePath = "A", string destinationPath = "C", Type bindingType = null)
    {
        var rotation = new AnimationClip { name = prefix, frameRate = 30 };
        var original = Add(sourcePath); var destination = Add(destinationPath);
        bindingType = bindingType ?? typeof(Transform);
        string suffix = prefix + "_" + bindingType.Name;
        Quaternion originalPose = original.localRotation, destinationPose = destination.localRotation;
        try
        {
            var bindings = (prefix == "m_LocalRotation" ? "xyzw" : "xyz").Select(axis => EditorCurveBinding.FloatCurve(sourcePath, bindingType, prefix + "." + axis)).ToArray();
            AnimationCurve[] curves;
            if (prefix == "m_LocalRotation")
            {
                var start = Quaternion.Euler(10, 20, 30); var end = Quaternion.Euler(40, 80, 60);
                curves = Enumerable.Range(0, 4).Select(i => AnimationCurve.Linear(0, start[i], 1, end[i])).ToArray();
            }
            else curves = new[] { AnimationCurve.Linear(0, 10, 1, 40), AnimationCurve.Linear(0, 20, 1, 80), AnimationCurve.Linear(0, 30, 1, 60) };
            AnimationUtility.SetEditorCurves(rotation, bindings, curves);
            AssetDatabase.CreateAsset(rotation, Folder + "/RotationSource_" + suffix + ".anim");
            AssetDatabase.SaveAssetIfDirty(rotation);
            var snap = new ClipSnapshot(rotation);
            string hash = snap.Fingerprint;
            var paths = Paths(); paths[sourcePath] = new PathMapping { Mode = MappingMode.FullPath, Value = destinationPath };
            var planned = RemapPlanner.Build(snap, target, paths, Shapes());
            Assert(planned.UnresolvedCount == 0 && planned.Curves.All(x => x.Changed && !x.Intentional), "rotation requires missing bypass");
            bool prompted = false;
            var saved = ClipRemapWriter.Save(snap, target, paths, Shapes(), Folder + "/RotationRemapped_" + suffix + ".anim", _ => { prompted = true; return false; });
            Assert(saved && !prompted, "rotation-only output prompted or failed");
            ClipRemapWriter.Verify(snap, planned, saved);
            foreach (float time in new[] { 0f, .25f, .5f, .75f, 1f })
            {
                original.localRotation = Quaternion.identity; destination.localRotation = Quaternion.identity;
                rotation.SampleAnimation(avatar, time);
                Quaternion expected = original.localRotation;
                Assert(Quaternion.Angle(Quaternion.identity, expected) > 1, "source did not rotate");
                saved.SampleAnimation(avatar, time);
                Assert(Quaternion.Angle(expected, destination.localRotation) < .05f, "remapped rotation differs at " + time + ": " + prefix);
                Assert(Quaternion.Angle(expected, original.localRotation) < .05f, "saved clip still animated original bone");
            }
            Assert(ClipSnapshot.Hash(rotation) == hash, "rotation source changed");
        }
        finally
        {
            original.localRotation = originalPose; destination.localRotation = destinationPose;
            if (rotation && !EditorUtility.IsPersistent(rotation)) Object.DestroyImmediate(rotation);
        }
    }
    public static void ProbeGui()
    {
        try
        {
            Setup();
            AnimationUtility.SetEditorCurves(clip, "xyz".Select(axis => Float("A", "localEulerAnglesRaw." + axis)).ToArray(),
                new[] { AnimationCurve.Linear(0, 10, 1, 40), AnimationCurve.Linear(0, 20, 1, 80), AnimationCurve.Linear(0, 30, 1, 60) });
            AssetDatabase.SaveAssetIfDirty(clip);
            window = ScriptableObject.CreateInstance<ReferenceSwapperWindow>();
            window.SetInputs(clip, avatar); window.Analyze(); window.Show();
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(ReferenceSwapperWindow).GetField("filter", flags).SetValue(window, 1);
            typeof(ReferenceSwapperWindow).GetField("details", flags).SetValue(window, true);
            var selection = (HashSet<string>)typeof(ReferenceSwapperWindow).GetField("selected", flags).GetValue(window);
            selection.Add("p:Armature/Hips/Tail/Tail001");
            selection.Add("p:Armature/Hips/Tail/Tail001/Tail002");
            selection.Add("p:");
            selection.Add("s:" + ClipSnapshot.ShapeKey(new ClipSnapshot(clip).Curves.Single(x => x.Shape != null)));
            Application.logMessageReceived += GuiLog;
            EditorApplication.update += GuiTick;
        }
        catch (Exception ex) { Finish(ex, true); }
    }
    private static void GuiLog(string condition, string trace, LogType type)
    {
        if (type == LogType.Exception || type == LogType.Error) GuiErrors.Add(condition);
    }
    private static void GuiTick()
    {
        try
        {
            if (guiStage >= 3) { PickerTick(); return; }
            if (++guiTicks < 15) { window.Repaint(); return; }
            window.SendEvent(new Event { type = EventType.Layout });
            window.SendEvent(new Event { type = EventType.Repaint });
            Assert(GuiErrors.Count == 0, string.Join("\n", GuiErrors));
            if (guiStage == 0)
            {
                Test("Reference swapper window, multiple node editors, root and shape editor layout/repaint", () => Assert(window, "window lost"));
                Test("Window analysis treats Euler rotation curves as resolved without markers", () =>
                {
                    var currentPlan = (RemapPlan)typeof(ReferenceSwapperWindow).GetField("plan", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(window);
                    var rotations = currentPlan.Curves.Where(x => x.Source.Binding.propertyName.StartsWith("localEulerAnglesRaw.")).ToArray();
                    Assert(rotations.Length == 3 && rotations.All(x => !x.Unresolved && !x.Intentional && x.Status == "存在する"), "window still warns on valid rotations");
                    Assert(currentPlan.UnresolvedCount == 2, "genuine missing bindings lost");
                });
                editHeightBefore = ReadGuiRect("editViewport").height;
                Assert(editHeightBefore >= 120, "editing viewport collapsed");
                window.MarkSelected(true);
                window.Analyze();
                DragDivider(70);
                guiStage = 1; guiTicks = 0; return;
            }
            if (guiStage == 1)
            {
                Test("Multiple-row intentional markers survive reanalysis and render, and can be cleared", () =>
                {
                    var markedPlan = (RemapPlan)typeof(ReferenceSwapperWindow).GetField("plan", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(window);
                    Assert(markedPlan.UnresolvedCount == 0 && markedPlan.IntentionalCount == 2, "bulk markers not preserved");
                    window.MarkSelected(false);
                    markedPlan = (RemapPlan)typeof(ReferenceSwapperWindow).GetField("plan", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(window);
                    Assert(markedPlan.UnresolvedCount == 2 && markedPlan.IntentionalCount == 0, "bulk markers not cleared");
                });
                editHeightSmaller = ReadGuiRect("editViewport").height;
                Results.Add("Viewport after drag: " + editHeightBefore + " -> " + editHeightSmaller + "; window: " + window.position);
                Assert(editHeightSmaller < editHeightBefore - 30, "divider did not shrink the editing viewport");
                DragDivider(-70);
                guiStage = 2; guiTicks = 0; return;
            }
            Test("Dragging the divider resizes the shared editing viewport in both directions", () =>
                Assert(ReadGuiRect("editViewport").height > editHeightSmaller + 30, "divider did not expand the editing viewport"));
            Test("Assets context command only accepts AnimationClip and updates an already open window", () =>
            {
                Selection.activeObject = material;
                Assert(!ReferenceSwapperWindow.CanOpenSelectedClip(), "material context enabled");
                var other = Object.Instantiate(clip); other.name = "OtherSource";
                AssetDatabase.CreateAsset(other, Folder + "/OtherSource.anim");
                Selection.activeObject = other;
                Assert(ReferenceSwapperWindow.CanOpenSelectedClip(), "clip context disabled");
                Assert(EditorApplication.ExecuteMenuItem("Assets/Kakinatsu Unity Tools/AnimationClip の参照先をスワップする君"), "context command not registered");
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                Assert((AnimationClip)typeof(ReferenceSwapperWindow).GetField("source", flags).GetValue(window) == other, "context retained previous clip");
            });
            Test("Reanalysis prunes ghost selections and removes only stale settings", () =>
            {
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var mappings = (Dictionary<string, PathMapping>)typeof(ReferenceSwapperWindow).GetField("paths", flags).GetValue(window);
                var shapeMappings = (Dictionary<string, string>)typeof(ReferenceSwapperWindow).GetField("shapes", flags).GetValue(window);
                var markers = (HashSet<string>)typeof(ReferenceSwapperWindow).GetField("intentional", flags).GetValue(window);
                var selection = (HashSet<string>)typeof(ReferenceSwapperWindow).GetField("selected", flags).GetValue(window);
                mappings["A"] = new PathMapping { Value = "C" }; mappings["Gone"] = new PathMapping { Value = "C" };
                string shape = ClipSnapshot.ShapeKey(new ClipSnapshot(clip).Curves.Single(x => x.Shape != null));
                shapeMappings[shape] = "Other"; shapeMappings["Gone"] = "Other";
                markers.Add("p:Gone"); selection.Add("s:Gone");
                window.Analyze();
                Assert(window.StaleSettingCount == 3 && !selection.Contains("s:Gone"), "stale settings or ghost selection not detected");
                window.ClearStaleSettings();
                Assert(window.StaleSettingCount == 0 && mappings.Count == 1 && shapeMappings.Count == 1 && shapeMappings[shape] == "Other", "valid settings lost during stale cleanup");
                mappings.Clear(); shapeMappings.Clear(); window.Analyze();
            });
            Test("Deleted target roots invalidate the editor without GUI exceptions", () =>
            {
                var temporary = new GameObject("TemporaryTarget"); temporary.AddComponent<Animator>();
                window.SetInputs(clip, temporary); window.Analyze();
                Object.DestroyImmediate(temporary);
                window.SendEvent(new Event { type = EventType.Layout }); window.SendEvent(new Event { type = EventType.Repaint });
                Assert(typeof(ReferenceSwapperWindow).GetField("snapshot", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(window) == null, "deleted target retained live snapshot");
                Assert(GuiErrors.Count == 0, string.Join("\n", GuiErrors));
                window.SetInputs(clip, avatar); window.Analyze();
            });
            picker = new SearchPicker(new[]
            {
                new PickerChoice { Value = "disabled", Label = "選択不可", Enabled = false },
                new PickerChoice { Value = "long", Label = string.Join("/", Enumerable.Repeat("VeryLongBoneName_テール001", 24)) + " needle" }
            }.Concat(Enumerable.Range(0, 30).Select(i => new PickerChoice { Value = "short" + i, Label = "Armature/Short" + i })).ToArray(), value => picked = value);
            pickerHost = ScriptableObject.CreateInstance<AnimationSwapperPickerProbe>();
            typeof(PopupWindowContent).GetProperty("editorWindow").SetValue(picker, pickerHost);
            pickerHost.minSize = pickerHost.maxSize = picker.GetWindowSize();
            pickerHost.position = new Rect(300, 300, 560, 420);
            pickerHost.ShowUtility(); pickerHost.Focus();
            guiStage = 3; guiTicks = 0;
            return;
        }
        catch (Exception ex) { EndGui(ex); }
    }
    private static object PickerField(string field) => typeof(SearchPicker).GetField(field,
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(picker);
    private static void PickerTick()
    {
        if (guiStage == 3 && guiTicks == 5)
        {
            pickerHost.Picker = picker;
            pickerHost.SendEvent(new Event { type = EventType.Repaint });
        }
        if (++guiTicks < 15) { if (picker.editorWindow) picker.editorWindow.Repaint(); return; }
        Assert(GuiErrors.Count == 0, string.Join("\n", GuiErrors));
        if (guiStage == 3)
        {
            Assert(picker.editorWindow, "search popup did not open");
            Rect viewport = (Rect)PickerField("viewport"), content = (Rect)PickerField("content");
            var style = (GUIStyle)PickerField("candidateStyle");
            Test("Search popup keeps long paths within its width, left aligns and wraps rows", () =>
            {
                Assert(content.width < viewport.width && content.height > viewport.height, "popup content dimensions incorrect");
                Assert(style.alignment == TextAnchor.MiddleLeft && style.wordWrap, "candidate style incorrect");
                Assert(style.CalcHeight(new GUIContent(string.Join("/", Enumerable.Repeat("VeryLongBoneName_テール001", 24))), content.width) > 26,
                    "long path did not increase row height");
                Assert(((Vector2)PickerField("scroll")).x == 0, "horizontal scrolling present");
                Results.Add("Search viewport: " + viewport + "; content: " + content);
            });
            ClickPickerRow();
            Test("Disabled search candidates cannot be selected", () => Assert(picked == null && picker.editorWindow, "disabled candidate selected"));
            typeof(SearchPicker).GetField("query", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(picker, "needle");
            picker.editorWindow.Repaint(); guiStage = 4; guiTicks = 0; return;
        }
        Rect filtered = (Rect)PickerField("content");
        Assert(filtered.height < ((Rect)PickerField("viewport")).height, "search failed to filter candidates");
        ClickPickerRow();
        Test("Filtering and clicking a wrapped search candidate returns its original value", () => Assert(picked == "long", "filtered candidate not selected"));
        EndGui(null);
    }
    private static void ClickPickerRow()
    {
        var popup = picker.editorWindow;
        Rect viewport = (Rect)PickerField("viewport"), content = (Rect)PickerField("content");
        Vector2 point = new Vector2(viewport.x + content.width / 2, viewport.y + 13) + popup.rootVisualElement.worldBound.position;
        popup.SendEvent(new Event { type = EventType.MouseDown, button = 0, clickCount = 1, mousePosition = point });
        popup.SendEvent(new Event { type = EventType.MouseUp, button = 0, mousePosition = point });
    }
    private static void EndGui(Exception error)
    {
            EditorApplication.update -= GuiTick;
            Application.logMessageReceived -= GuiLog;
            if (picker != null && picker.editorWindow) picker.editorWindow.Close();
            if (pickerHost) pickerHost.Close();
            if (window) window.Close();
            if (avatar) Object.DestroyImmediate(avatar);
            Finish(error, true);
    }
    private static Rect ReadGuiRect(string field) => (Rect)typeof(ReferenceSwapperWindow).GetField(field,
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(window);
    private static void DragDivider(float offset)
    {
        // SendEvent uses HostView coordinates; OnGUI geometry starts below its tab strip.
        Vector2 start = ReadGuiRect("splitterRect").center + window.rootVisualElement.worldBound.position;
        Results.Add("Window UI bounds: " + window.rootVisualElement.worldBound);
        window.SendEvent(new Event { type = EventType.MouseDown, button = 0, clickCount = 1, mousePosition = start });
        window.SendEvent(new Event { type = EventType.MouseDrag, button = 0, mousePosition = start + Vector2.up * offset });
        window.SendEvent(new Event { type = EventType.MouseUp, button = 0, mousePosition = start + Vector2.up * offset });
        Results.Add("Divider: " + ReadGuiRect("splitterRect") + "; fraction after drag: " + typeof(ReferenceSwapperWindow).GetField("listFraction", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(window));
    }
    private static void Finish(Exception error, bool gui)
    {
        if (error != null) { Results.Add("FAIL " + error); Debug.LogException(error); }
        if (output != null) File.WriteAllLines(Path.Combine(output, gui ? "animation-gui-results.txt" : "animation-results.txt"), Results);
        EditorApplication.Exit(error == null ? 0 : 1);
    }
}
public sealed class AnimationSwapperContainer : ScriptableObject { }
internal sealed class AnimationSwapperPickerProbe : EditorWindow
{
    internal SearchPicker Picker;
    private void OnGUI()
    {
        // Keep the popup content open while the editor runs without foreground focus.
        if (Picker != null) Picker.OnGUI(new Rect(0, 0, position.width, position.height));
    }
}
