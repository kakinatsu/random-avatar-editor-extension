using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using FolderNameResolver;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

// Copies into an isolated validation project. Never installed into the user's project.
public static class FolderNameResolverValidation
{
    private static readonly List<string> Results = new List<string>();
    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static string output;
    private static UnityImportBridge bridge;
    private static Dictionary<string, string> fixtureGuids;
    private static Dictionary<string, string> preparedGuids;
    private static string package;
    private static EditorWindow window;
    private static ImportSession session;
    private static FolderNameResolverExtension.WindowConnection connection;
    private static int importStage;
    private static string newFileGuid;
    private static Array initialItems;
    private static Dictionary<string, string> mergeGuids;
    private static string retainedRootGuid;
    private static string retainedModelsGuid;

    public static void Run()
    {
        output = Path.GetFullPath(Path.Combine(Application.dataPath, "../../.ValidationResults"));
        Directory.CreateDirectory(output);
        try
        {
            Assert(new DirectoryInfo(Application.dataPath).Parent.Name == ".ValidationProject", "Run only in the isolated .ValidationProject");
            if (File.Exists(RenameHistory.ProjectPath)) File.Delete(RenameHistory.ProjectPath);
            Test("Root-only editing preserves all child paths", Paths);
            Test("History persistence, removal and one-step automatic application", Histories);
            Test("Existing GUIDs anchor new files and take precedence over history", Destinations);
            Test("Reset and single-rule removal", Reset);
            Test("Invalid, reserved and special folder names", Names);
            Test("Rename templates, Unicode edges, acronyms and numeric names", Templates);
            Test("Leading folder prefixes warn once and follow selection and renames", PrefixWarnings);
            Test("Case-only destinations permit new imports and block existing names", CaseOnlyNames);
            Test("Selected-only collisions and duplicate GUIDs", Collisions);
            Test("10,000-item planning performance", Performance);
            bridge = new UnityImportBridge();
            Test("Unity private API compatibility", () => Assert(bridge.WindowType.Name == "PackageImport", "wrong type"));
            Test("Build reference fixture and unitypackage", BuildFixture);
            Test("Connect to native import window and cancel without writes", ConnectAndCancel);
            Test("Unchanged native import shows prefix warnings without blocking", NativePrefixWarnings);
            Test("ProjectSettings Next/Back preserve pending renames", WizardSteps);
            Test("Rename only the root with unchanged GUIDs", PrepareImport);
            // Native package import runs on editor ticks. Continue only after it completes.
            AssetDatabase.importPackageCompleted += Imported;
            AssetDatabase.importPackageFailed += Failed;
            EditorApplication.delayCall += ExecuteImport;
        }
        catch (Exception ex) { Finish(ex); }
    }

    public static void ProbeGui()
    {
        output = Path.GetFullPath(Path.Combine(Application.dataPath, "../../.ValidationResults"));
        Directory.CreateDirectory(output);
        try
        {
            Assert(new DirectoryInfo(Application.dataPath).Parent.Name == ".ValidationProject", "Use the isolated project only");
            if (File.Exists(RenameHistory.ProjectPath)) File.Delete(RenameHistory.ProjectPath);
            bridge = new UnityImportBridge();
            BuildFixture();
            Test("Native window layout, repaint and selection", ConnectAndCancel);
            Test("Unchanged native import shows prefix warnings without blocking", NativePrefixWarnings);
            Test("ProjectSettings wizard retains the panel and the plan", WizardSteps);
            Test("History automatically renames another same-root package in the native GUI", HistoryAutoGui);
            Test("History manager layout and manual registration fields", HistoryGui);
            Test("Rename dialog edits a sole root directly and switches between multiple roots", RenameButtonGui);
            Finish(null);
        }
        catch (Exception ex) { Finish(ex); }
    }

    // The tool no longer touches the wizard. Only the tests press its buttons.
    private static Type EditorType(string name) => typeof(EditorWindow).Assembly.GetType("UnityEditor." + name, true);
    private static object Wizard => EditorType("PackageImportWizard").GetProperty("instance", Flags | BindingFlags.FlattenHierarchy).GetValue(null);
    private static T WizardField<T>(string name) => (T)Wizard.GetType().GetField(name, Flags).GetValue(Wizard);
    private static bool SettingsStep => WizardField<bool>("m_IsProjectSettingStep");
    private static void CallWizard(string name, params object[] arguments)
    {
        // Closing the window ends with ExitGUIException, as it does when Unity handles the click.
        try { Wizard.GetType().GetMethod(name, Flags).Invoke(Wizard, arguments); }
        catch (TargetInvocationException ex) when (ex.InnerException is ExitGUIException) { }
    }
    private static void Next() { CallWizard("DoNextStep", bridge.GetItems(window)); }
    private static void Back() { CallWizard("DoPreviousStep", bridge.GetItems(window)); }
    private static void CancelImport()
    {
        CallWizard("CancelImport");
        FolderNameResolverExtension.Disconnect();
        Assert(bridge.FindWindow() == null, "import window still open");
    }
    private static object Tree()
    {
        FieldInfo field = bridge.WindowType.GetField("m_Tree", Flags);
        if (field.GetValue(window) == null)
        {
            var state = new UnityEditor.IMGUI.Controls.TreeViewState();
            bridge.WindowType.GetField("m_TreeViewState", Flags).SetValue(window, state);
            field.SetValue(window, Activator.CreateInstance(field.FieldType, Flags, null, new object[] { window, state, new Rect() }, null));
        }
        return field.GetValue(window);
    }
    private static void EnableAll(bool enabled)
    {
        object tree = Tree();
        MethodInfo method = tree.GetType().GetMethod("SetAllEnabled", Flags);
        method.Invoke(tree, new[] { Enum.ToObject(method.GetParameters()[0].ParameterType, enabled ? 1 : 0) });
        connection.Update();
    }
    private static object Host(EditorWindow target) => typeof(EditorWindow).GetField("m_Parent", Flags).GetValue(target);
    private static void Send(EditorWindow target, Event value) => EditorType("GUIView").GetMethod("SendEvent", Flags).Invoke(Host(target), new object[] { value });

    private static PlanItem Item(int id, string path, bool folder = false, int enabled = 1)
    {
        return new PlanItem { Id = id, OriginalPath = path, ExportedPath = path, Guid = id.ToString("x32"), IsFolder = folder, AssetChanged = true, Enabled = enabled };
    }
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static void Test(string name, Action run)
    {
        run(); Results.Add("PASS " + name); Debug.Log("FNR TEST PASS: " + name);
    }
    private static void Paths()
    {
        var plan = new ImportPlan(new[] { Item(1, "Assets/Pack/Models/A.prefab"), Item(2, "Assets/PackExtra/A.txt"), Item(3, "Assets/Pack/Pack/B.txt"), Item(4, "ProjectSettings/InputManager.asset") });
        Assert(!plan.Folders.Contains("Assets/Pack/Models"), "child is editable");
        bool rejected = false;
        try { plan.Rename("Assets/Pack/Models", "Meshes"); } catch (ArgumentException) { rejected = true; }
        Assert(rejected, "child rename accepted");
        plan.Rename("Assets/Pack", "Content");
        Assert(plan.Destination(plan.Items[0].OriginalPath, false) == "Assets/Content/Models/A.prefab", "child path changed");
        Assert(plan.Destination(plan.Items[1].OriginalPath, false) == "Assets/PackExtra/A.txt", "boundary");
        Assert(plan.Destination(plan.Items[2].OriginalPath, false) == "Assets/Content/Pack/B.txt", "repeated name");
        Assert(plan.Destination(plan.Items[3].OriginalPath, false) == plan.Items[3].OriginalPath, "settings changed");
        Assert(plan.Destination("Assets/Pack.txt", false) == "Assets/Pack.txt", "root file renamed");
        plan.Reset(); Assert(plan.Destination(plan.Items[0].OriginalPath, false) == plan.Items[0].OriginalPath, "reset failed");
    }
    private static void Reset()
    {
        var plan = new ImportPlan(new[] { Item(1, "Assets/Pack/Models/A.txt", false, 0), Item(2, "Assets/Other/B.txt", false, 0) });
        plan.Rename("Assets/Pack", "Content"); plan.Rename("Assets/Other", "Extras"); plan.Remove("Assets/Pack");
        Assert(plan.Destination(plan.Items[0].OriginalPath, false) == "Assets/Pack/Models/A.txt" && plan.Destination(plan.Items[1].OriginalPath, false) == "Assets/Extras/B.txt", "removed unrelated rule");
        plan.Reset(); Assert(plan.Destination(plan.Items[0].OriginalPath, false) == plan.Items[0].OriginalPath && plan.Items[0].Enabled == 0, "reset selection");
    }
    private static void Histories()
    {
        string path = Path.Combine(output, "history-unit.json");
        if (File.Exists(path)) File.Delete(path);
        var store = new RenameHistory(path);
        store.Save(new Dictionary<string, string> { { "00Pack", "Pack" }, { "Pack", "Content" } });
        Assert(new RenameHistory(path).Load()["00Pack"] == "Pack", "history not persisted");
        var plan = new ImportPlan(new[] { Item(1201, "Assets/00Pack/A.txt"), Item(1202, "Assets/Pack/B.txt"), Item(1203, "Assets/00pack/C.txt") });
        Assert(RenameHistory.Apply(plan, store.Load()) == 2, "exact source names not applied");
        Assert(plan.Destination(plan.Items[0].OriginalPath, false) == "Assets/Pack/A.txt", "history followed a chain");
        Assert(plan.Destination(plan.Items[2].OriginalPath, false) == "Assets/00pack/C.txt", "history ignored source case");
        store.Remove("Pack"); Assert(store.Load().Count == 1, "single deletion failed");
        store.Save(new Dictionary<string, string> { { "00Pack", "00Pack" } }); Assert(store.Load().Count == 0, "identity mapping retained");
        RenameHistory.BeginPending("UnitHistory", new Dictionary<string, string> { { "(hamanosis)", "hamanosis" } });
        RenameHistory.CompletePending("AnotherPackage", true, path);
        Assert(store.Load().Count == 0, "unrelated completion committed history");
        RenameHistory.CompletePending("UnitHistory", false, path);
        Assert(store.Load().Count == 0, "failed import committed history");
        RenameHistory.BeginPending("UnitHistory", new Dictionary<string, string> { { "(hamanosis)", "hamanosis" } });
        RenameHistory.CompletePending("UnitHistory", true, path);
        Assert(store.Load()["(hamanosis)"] == "hamanosis", "session pending history did not survive detached completion");
        store.Clear();
        File.WriteAllText(path, "{");
        bool rejected = false;
        try { store.Save(new Dictionary<string, string> { { "A", "B" } }); } catch (Exception) { rejected = true; }
        Assert(rejected && File.ReadAllText(path) == "{", "corrupt history silently overwritten");
        store.Clear(); Assert(store.Load().Count == 0, "explicit corrupt history recovery failed");
    }
    private static void Destinations()
    {
        var items = new[] { Item(1211, "Assets/00Pack/Models/Existing.prefab"), Item(1212, "Assets/00Pack/Models/New.prefab"), Item(1213, "Assets/00Pack", true) };
        var known = new Dictionary<string, string> { { items[0].Guid, "Assets/Pack/Models/Existing.prefab" }, { items[2].Guid, "Assets/Pack" } };
        string[] guids = items.Select(x => x.Guid).ToArray();
        var resolution = DestinationResolver.Resolve(items, guid => known.TryGetValue(guid, out string path) ? path : "");
        Assert(resolution.Issues.Count == 0 && items[1].OriginalPath == "Assets/Pack/Models/New.prefab", "new sibling left in old root");
        Assert(items.Select(x => x.Guid).SequenceEqual(guids), "resolver rewrote GUIDs");
        var plan = new ImportPlan(items);
        Assert(RenameHistory.Apply(plan, new Dictionary<string, string> { { "Pack", "Outdated" } }, resolution.AnchoredRoots) == 0, "history overrides current GUID location");
        var split = new[] { Item(1221, "Assets/00Pack/A.txt"), Item(1222, "Assets/00Pack/B.txt") };
        resolution = DestinationResolver.Resolve(split, guid => guid == split[0].Guid ? "Assets/Pack/A.txt" : "Assets/Other/B.txt");
        Assert(resolution.Issues.Any(x => x.IsError) && split[0].OriginalPath.StartsWith("Assets/00Pack/"), "ambiguous roots guessed");
        var nested = new[] { Item(1223, "Assets/00Pack", true) };
        Assert(DestinationResolver.Resolve(nested, guid => "Assets/Container/Pack").Issues.Any(x => x.IsError), "nested root location guessed");
    }
    private static void Names()
    {
        foreach (string name in new[] { "", " ", " Content", "Content ", "Content.", "..", "A/B", "A\\B", "CON.txt", "LPT9", "a:b", "a\n", ".hidden", "Name~", "cvs", "Resources", "Editor", "X.androidlib" })
            Assert(ImportPlan.ValidateName("Pack", name) != null, "accepted invalid name: " + name);
        Assert(ImportPlan.ValidateName("Pack", "素材") == null, "Japanese name rejected");
        Assert(ImportPlan.ValidateName("Pack", "Pack") == null, "no-op rejected");
        Assert(ImportPlan.ValidateName("Resources", "Data") != null, "special folder renamed");
        Assert(ImportPlan.ValidateName("Pack", "pack") == null, "new case-only name rejected");
        Assert(ImportPlan.ValidateName("Cafe\u0301", "Caf\u00e9") != null, "normalization-only name accepted");
    }
    private static void Templates()
    {
        AssertTemplate(" 【★Avatar_Pack★】 ", RenameTemplate.TrimSymbols, "Avatar_Pack");
        AssertTemplate("【素材_データ】", RenameTemplate.TrimSymbols, "素材_データ");
        AssertTemplate("_Avatar★Pack_", RenameTemplate.TrimSymbols, "Avatar★Pack");
        AssertTemplate("\U0001F496Cafe\u0301\U0001F496", RenameTemplate.TrimSymbols, "Cafe\u0301");
        AssertTemplate("00name", RenameTemplate.TrimLeadingDigits, "name");
        AssertTemplate("123Name2", RenameTemplate.TrimLeadingDigits, "Name2");
        AssertTemplate("0_name", RenameTemplate.TrimLeadingDigits, "_name");
        AssertTemplate("00素材", RenameTemplate.TrimLeadingDigits, "素材");
        AssertTemplate("name00", RenameTemplate.TrimLeadingDigits, "name00");
        AssertTemplate("_00name", RenameTemplate.TrimLeadingDigits, "_00name");
        AssertTemplate("００name", RenameTemplate.TrimLeadingDigits, "００name");
        Assert(!RenameTemplates.TryConvert("000", RenameTemplate.TrimLeadingDigits, out _), "all-digit name produced empty candidate");
        AssertTemplate("avatar_pack", RenameTemplate.UpperCamel, "AvatarPack");
        AssertTemplate("AVATAR_PACK", RenameTemplate.LowerCamel, "avatarPack");
        AssertTemplate("avatarPack", RenameTemplate.UpperSnake, "AVATAR_PACK");
        AssertTemplate("HTTPServer2_ID", RenameTemplate.LowerSnake, "http_server2_id");
        AssertTemplate("HTTPServer2_ID", RenameTemplate.UpperCamel, "HttpServer2Id");
        AssertTemplate("__MY__AVATAR_2D__", RenameTemplate.LowerCamel, "myAvatar2D");
        AssertTemplate("avatar2D", RenameTemplate.LowerSnake, "avatar2_d");
        AssertTemplate("123", RenameTemplate.UpperCamel, "123");
        foreach (RenameTemplate template in Enum.GetValues(typeof(RenameTemplate)))
            Assert(!RenameTemplates.TryConvert("", template, out _), "empty template accepted");
        Assert(!RenameTemplates.TryConvert("【★】", RenameTemplate.TrimSymbols, out _), "empty trimmed name accepted");
        foreach (var template in new[] { RenameTemplate.UpperCamel, RenameTemplate.LowerCamel, RenameTemplate.UpperSnake, RenameTemplate.LowerSnake })
            foreach (string source in new[] { "素材", "ＡＢＣ", "a-b", "a b", "a.b", "___" })
                Assert(!RenameTemplates.TryConvert(source, template, out _), "unsupported case conversion: " + source);
        AssertTemplate("avatar_pack", RenameTemplate.LowerSnake, "avatar_pack");
    }
    private static void AssertTemplate(string source, RenameTemplate template, string expected)
    {
        Assert(RenameTemplates.TryConvert(source, template, out string actual) && actual == expected,
            template + ": " + source + " => " + actual + ", expected " + expected);
    }
    private static void PrefixWarnings()
    {
        foreach (string name in new[] { "00name", "０name", "_Pack", "【Pack】", "★Pack", "\U0001F496Pack", " Pack" })
            Assert(RenameTemplates.LeadingNameWarning(name) != null, "prefix not detected: " + name);
        foreach (string name in new[] { "Name00", "Name_Pack", "素材", "Cafe\u0301", "", "Pack" })
            Assert(RenameTemplates.LeadingNameWarning(name) == null, "ordinary prefix warned: " + name);
        var plan = new ImportPlan(new[]
        {
            Item(991, "Assets/00Pack/01Models/A.prefab"),
            Item(992, "Assets/00Pack/01Models/B.prefab"),
            Item(993, "Assets/【Pack】/Data.txt"),
            Item(994, "Assets/Normal/00Child/_Grandchild/00File.txt"),
            Item(995, "Assets/01Skipped/Data.txt", false, 0),
            Item(996, "Assets/00RootFile.txt"),
            Item(997, "ProjectSettings/00Settings.asset"),
            Item(998, "Assets/_Empty", true)
        });
        var result = ProjectValidation.Validate(plan);
        Assert(result.Valid, "prefix warnings block execution");
        Assert(result.Issues.Where(x => !x.IsError).Select(x => x.Path).OrderBy(x => x, StringComparer.Ordinal)
            .SequenceEqual(new[] { "Assets/00Pack", "Assets/【Pack】", "Assets/_Empty" }.OrderBy(x => x, StringComparer.Ordinal)),
            "warned roots, duplicates or child/file filtering wrong");
        plan.Rename("Assets/00Pack", "Pack");
        plan.Rename("Assets/【Pack】", "OtherPack");
        plan.Rename("Assets/_Empty", "Empty");
        Assert(!ProjectValidation.Validate(plan).Issues.Any(x => !x.IsError), "fixed root still warned");
        plan.Reset();
        foreach (var item in plan.Items) item.Enabled = 0;
        Assert(!ProjectValidation.Validate(plan).Issues.Any(x => !x.IsError), "unselected root warned");
    }
    private static void CaseOnlyNames()
    {
        string upper = "Assets/FNRCaseOnlyTest";
        string lower = "Assets/fnrcaseonlytest";
        if (AssetDatabase.IsValidFolder(upper)) AssetDatabase.DeleteAsset(upper);
        var plan = new ImportPlan(new[] { Item(981, upper + "/Data.txt") });
        plan.Rename(upper, ImportPlan.Name(lower));
        Assert(ProjectValidation.Validate(plan).Valid, "new case-only destination blocked");
        AssetDatabase.CreateFolder("Assets", ImportPlan.Name(upper));
        try
        {
            Assert(!ProjectValidation.Validate(plan).Valid, "existing case-only parent accepted");
            var folderPlan = new ImportPlan(new[] { Item(982, upper, true) });
            folderPlan.Items[0].Guid = AssetDatabase.AssetPathToGUID(upper);
            folderPlan.Rename(upper, ImportPlan.Name(lower));
            Assert(!ProjectValidation.Validate(folderPlan).Valid, "existing GUID moved by case-only rename");
        }
        finally { AssetDatabase.DeleteAsset(upper); }
    }
    private static void Collisions()
    {
        var plan = new ImportPlan(new[] { Item(1, "Assets/A/File.txt"), Item(2, "Assets/B/File.txt", false, 0) });
        plan.Rename("Assets/A", "B");
        Assert(plan.ValidateStructure().All(x => !x.IsError), "unchecked branch blocked");
        plan.Items[1].Enabled = 1;
        Assert(plan.ValidateStructure().Any(x => x.IsError), "folder merge accepted");
        plan.Items[1].Guid = plan.Items[0].Guid;
        Assert(plan.ValidateStructure().Any(x => x.Message.Contains("GUID")), "duplicate GUID accepted");
    }
    private static void Performance()
    {
        var plan = new ImportPlan(Enumerable.Range(1, 10000).Select(i => Item(i, "Assets/Pack/Models/Asset" + i + ".txt")));
        var watch = Stopwatch.StartNew(); plan.Rename("Assets/Pack", "Content");
        foreach (var item in plan.Items) plan.Destination(item.OriginalPath, item.IsFolder);
        Assert(plan.ValidateStructure().All(x => !x.IsError), "large plan invalid"); watch.Stop();
        Results.Add("Planning 10,000 items: " + watch.ElapsedMilliseconds + " ms");
        Assert(watch.ElapsedMilliseconds < 1000, "planning exceeds 1 second");
    }

    private static void BuildFixture()
    {
        foreach (string folder in new[] { "Assets/FNRFixture", "Assets/Content", "Assets/Cancelled", "Assets/Moved" })
            if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
        AssetDatabase.CreateFolder("Assets", "FNRFixture");
        AssetDatabase.CreateFolder("Assets/FNRFixture", "Models");
        AssetDatabase.CreateFolder("Assets/FNRFixture", "Textures");
        AssetDatabase.CreateFolder("Assets/FNRFixture", "Empty");
        var texture = new Texture2D(2, 2); texture.SetPixel(0, 0, Color.red); texture.Apply();
        File.WriteAllBytes("Assets/FNRFixture/Textures/Color.png", texture.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(texture);
        AssetDatabase.Refresh();
        var material = new Material(Shader.Find("Standard"));
        material.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/FNRFixture/Textures/Color.png");
        AssetDatabase.CreateAsset(material, "Assets/FNRFixture/Models/Material.mat");
        var gameObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
        gameObject.GetComponent<Renderer>().sharedMaterial = material;
        PrefabUtility.SaveAsPrefabAsset(gameObject, "Assets/FNRFixture/Models/Cube.prefab");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        UnityEngine.Object.DestroyImmediate(gameObject);
        PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/FNRFixture/Models/Cube.prefab"), scene);
        EditorSceneManager.SaveScene(scene, "Assets/FNRFixture/Example.unity");
        AssetDatabase.SaveAssets();
        fixtureGuids = AssetDatabase.GetAllAssetPaths().Where(p => p.StartsWith("Assets/FNRFixture", StringComparison.Ordinal)).ToDictionary(p => p, AssetDatabase.AssetPathToGUID);
        package = Path.Combine(output, "Fixture.unitypackage");
        AssetDatabase.ExportPackage("Assets/FNRFixture", package, ExportPackageOptions.Recurse);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        Assert(AssetDatabase.DeleteAsset("Assets/FNRFixture"), "fixture delete");
        AssetDatabase.Refresh(); Assert(File.Exists(package), "package absent");
    }

    private static void OpenFixture(bool settings = false, string root = null, bool extraRoot = false, bool rootFileOnly = false)
    {
        Type utility = typeof(EditorWindow).Assembly.GetType("UnityEditor.PackageUtility", true);
        object[] args = { package, null, null };
        Array items = (Array)utility.GetMethod("ExtractAndPrepareAssetList", Flags).Invoke(null, args);
        if (extraRoot || rootFileOnly)
        {
            object added = bridge.Clone(items.Cast<object>().First(item => !bridge.Read<bool>(item, "isFolder")));
            string addedPath = rootFileOnly ? "Assets/RootFile.prefab" : "Assets/ExtraFolder/Added.prefab";
            bridge.Write(added, "destinationAssetPath", addedPath);
            bridge.Write(added, "exportedAssetPath", addedPath);
            bridge.Write(added, "guid", "9a3cb59b7eb148b8a1c1d96701c00ad1");
            bridge.Write(added, "assetChanged", true); bridge.Write(added, "enabledStatus", 1); bridge.Write(added, "projectAsset", false);
            items = bridge.MakeArray((rootFileOnly ? new[] { added } : items.Cast<object>().Concat(new[] { added })).ToList());
        }
        if (root != null)
            foreach (object item in items)
                bridge.Write(item, "destinationAssetPath", bridge.Read<string>(item, "destinationAssetPath").Replace("Assets/FNRFixture", "Assets/" + root));
        if (settings)
        {
            var list = items.Cast<object>().ToList();
            object setting = bridge.Clone(list.First(item => !bridge.Read<bool>(item, "isFolder")));
            bridge.Write(setting, "destinationAssetPath", "ProjectSettings/TagManager.asset");
            bridge.Write(setting, "exportedAssetPath", "ProjectSettings/TagManager.asset");
            bridge.Write(setting, "assetChanged", true); bridge.Write(setting, "enabledStatus", 1); bridge.Write(setting, "projectAsset", false);
            list.Add(setting); items = bridge.MakeArray(list);
        }
        File.WriteAllLines(Path.Combine(output, "prepared-items.txt"), items.Cast<object>().Select(item => bridge.Read<string>(item, "destinationAssetPath") + " / enabled=" + bridge.Read<int>(item, "enabledStatus")));
        FolderNameResolverExtension.Disconnect();
        bridge.WindowType.GetMethod("ShowImportPackage", Flags).Invoke(null, new object[] { package, items, args[1] });
        window = bridge.FindWindow();
        initialItems = WizardField<Array>("m_InitialImportItems");
        session = new ImportSession(bridge, window);
        connection = new FolderNameResolverExtension.WindowConnection(window, session);
        typeof(FolderNameResolverExtension).GetField("connection", Flags).SetValue(null, connection);
        connection.Update();
    }
    private static void ConnectAndCancel()
    {
        OpenFixture();
        Assert(session.ShowsAssets(window) && bridge.HasContent(bridge.GetItems(window)), "native screen unavailable");
        Assert(!connection.IsBlocked && !connection.IsCovered, "new package blocked");
        if (!Application.isBatchMode)
        {
            Test("Native window layout and repaint keep Unity's GUI below the panel", RenderNativeGui);
            Test("Rename dialog templates, Enter and Escape", DialogKeyboard);
        }
        else Results.Add("SKIP Native GUI events (batch mode does not dispatch window GUI)");
        session.Plan.Rename("Assets/FNRFixture", "Cancelled"); session.Apply(window);
        Assert(bridge.GetItems(window).Cast<object>().All(x => bridge.Read<string>(x, "destinationAssetPath").StartsWith("Assets/Cancelled")), "rename not shown");
        EnableAll(false); Assert(!session.Plan.Items.Any(x => x.Selected), "None did not clear selections");
        EnableAll(true); Assert(session.Plan.Items.Any(x => x.Selected), "All did not select items");
        Assert(initialItems.Cast<object>().All(x => bridge.Read<string>(x, "destinationAssetPath").StartsWith("Assets/FNRFixture")), "original mutated");
        Assert(!AssetDatabase.IsValidFolder("Assets/Cancelled"), "preview wrote files");
        CancelImport();
        Assert(!Directory.Exists("Assets/Cancelled") && !Directory.Exists("Assets/FNRFixture"), "cancel wrote files");
        Assert(new RenameHistory().Load().Count == 0, "cancel saved rename history");
    }
    private static void NativePrefixWarnings()
    {
        OpenFixture(root: "00FNRFixture");
        Assert(session.Plan.Renames.Count == 0, "warning fixture starts renamed");
        var result = session.Validate();
        Assert(result.Valid && result.Issues.Count(x => !x.IsError) == 1, "new unrenamed root not warned exactly once");
        Assert(connection.SummaryIssue != null && !connection.SummaryIssue.IsError && connection.SummaryIssue.Path == "Assets/00FNRFixture",
            "unchanged summary hides warning");
        Assert(!connection.IsCovered, "warning blocks import");
        if (!Application.isBatchMode)
        {
            typeof(FolderNameResolverExtension.WindowConnection).GetField("showDetails", Flags).SetValue(connection, true);
            RenderNativeGui();
        }
        EnableAll(false);
        Assert(session.Validation.Issues.All(x => x.IsError) && connection.SummaryIssue == null, "None retained prefix warning");
        EnableAll(true);
        Assert(session.Validation.Issues.Any(x => !x.IsError), "All lost prefix warning");
        session.Plan.Rename("Assets/00FNRFixture", "FNRFixture"); session.Apply(window);
        Assert(connection.SummaryIssue == null && session.Validation.Valid, "renamed root still warned");
        session.Plan.Reset(); session.Apply(window);
        Assert(connection.SummaryIssue != null, "reset did not restore root warning");
        CancelImport();
        Assert(!Directory.Exists("Assets/00FNRFixture") && !Directory.Exists("Assets/FNRFixture"), "warning preview wrote assets");
    }
    private static void WizardSteps()
    {
        OpenFixture(true);
        Assert(!SettingsStep, "two-step wizard not active");
        session.Plan.Rename("Assets/FNRFixture", "Content"); session.Apply(window);
        Next();
        Assert(SettingsStep && session.Matches(window) && !session.ShowsAssets(window), "settings step lost the session");
        connection.Update();
        Assert(bridge.GetItems(window).Length == 1 && !connection.OpenRenameDialog(), "settings step absent or renamable");
        Assert(bridge.Read<string>(bridge.GetItems(window).GetValue(0), "destinationAssetPath") == "ProjectSettings/TagManager.asset", "settings path changed");
        if (!Application.isBatchMode) RenderNativeGui();
        Back();
        Assert(!SettingsStep && session.Matches(window) && session.ShowsAssets(window), "Back lost the session");
        connection.Update();
        Assert(session.Plan.Renames.Count == 1, "rename lost on Back");
        Assert(bridge.GetItems(window).Cast<object>().All(x => bridge.Read<string>(x, "destinationAssetPath").StartsWith("Assets/Content")), "asset destination lost");
        CancelImport();
        Assert(!Directory.Exists("Assets/Content"), "Next wrote files before Import");
    }
    private static void PrepareImport()
    {
        OpenFixture();
        EnableAll(true);
        preparedGuids = session.Plan.Items.Where(x => ImportPlan.IsAssetPath(x.OriginalPath)).ToDictionary(x => x.OriginalPath, x => x.Guid);
        Results.Add("Unity-prepared items: " + preparedGuids.Count + " (exported fixture paths: " + fixtureGuids.Count + ")");
        session.Plan.Rename("Assets/FNRFixture", "Content"); session.Apply(window);
        var validation = session.Validate();
        Assert(validation.Valid, string.Join("\n", validation.Issues));
        foreach (object item in bridge.GetItems(window))
        {
            Assert(bridge.Read<string>(item, "guid") == session.Plan.Items.Single(x => x.OriginalPath == bridge.Read<string>(item, "exportedAssetPath")).Guid, "GUID changed");
            Assert(bridge.Read<string>(item, "destinationAssetPath").StartsWith("Assets/Content"), "preview path wrong");
        }
        connection.Update();
        Assert(!connection.IsCovered, "new files need no confirmation");
    }
    private static void RenderNativeGui()
    {
        var errors = new List<string>();
        Application.LogCallback listener = (message, trace, type) => { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors.Add(message); };
        Application.logMessageReceived += listener;
        try
        {
            int before = connection.DrawCount;
            MethodInfo repaint = EditorType("GUIView").GetMethod("RepaintImmediately", Flags);
            // The first pass measures the panel, the second one draws Unity's GUI below it.
            for (int i = 0; i < 3; i++) repaint.Invoke(Host(window), null);
            Assert(connection.DrawCount > before, "panel not drawn");
            Assert(errors.Count == 0, string.Join("\n", errors));
            // rootVisualElement says nothing about where Unity draws, so look at the container and at the tree inside it.
            Type type = typeof(FolderNameResolverExtension.WindowConnection);
            Rect panel = ((UnityEngine.UIElements.VisualElement)type.GetField("panel", Flags).GetValue(connection)).layout;
            Rect native = ((UnityEngine.UIElements.VisualElement)type.GetField("native", Flags).GetValue(connection)).layout;
            object view = Tree().GetType().GetField("m_TreeView", Flags).GetValue(Tree());
            Rect rows = (Rect)view.GetType().GetField("m_TotalRect", Flags).GetValue(view);
            string layout = "panel " + panel + ", native " + native + ", tree " + rows;
            Assert(panel.height > 20 && Mathf.Abs(native.y - panel.yMax) < 1, "Unity's GUI overlaps the panel: " + layout);
            Assert(rows.y > 50 && rows.height > 20 && rows.yMax < native.height - 20, "Unity's buttons or tree leave the window: " + layout);
        }
        finally { Application.logMessageReceived -= listener; }
    }
    private static void HistoryAutoGui()
    {
        new RenameHistory().Save(new Dictionary<string, string> { { "(hamanosis)", "hamanosis" } });
        OpenFixture(root: "(hamanosis)");
        Assert(session.AutomaticRenames == 1, "history not applied on native opening");
        Assert(bridge.GetItems(window).Cast<object>().All(x => bridge.Read<string>(x, "destinationAssetPath").StartsWith("Assets/hamanosis", StringComparison.Ordinal)), "automatic target not reflected in native items");
        RenderNativeGui();
        CancelImport();
        Assert(new RenameHistory().Load()["(hamanosis)"] == "hamanosis", "cancel removed manual history");
    }
    private static void HistoryGui()
    {
        RenameHistoryWindow.Open();
        var history = Resources.FindObjectsOfTypeAll<RenameHistoryWindow>().Single();
        typeof(RenameHistoryWindow).GetField("before", Flags).SetValue(history, "00something");
        typeof(RenameHistoryWindow).GetField("after", Flags).SetValue(history, "something");
        Send(history, new Event { type = EventType.Layout });
        Send(history, new Event { type = EventType.Repaint });
        history.Close();
    }
    private static void RenameButtonGui()
    {
        OpenFixture();
        Assert(connection.OpenRenameDialog(), "sole root not opened");
        var dialog = Resources.FindObjectsOfTypeAll<RenameFolderWindow>().Single();
        Assert(dialog.OriginalName == "FNRFixture", "wrong sole-root dialog");
        dialog.Close();
        CancelImport();

        OpenFixture(extraRoot: true);
        Assert(connection.OpenRenameDialog(), "multiple roots not opened");
        dialog = Resources.FindObjectsOfTypeAll<RenameFolderWindow>().Single();
        Assert(dialog.OriginalName == "ExtraFolder", "first root is not the initial target");
        Send(dialog, new Event { type = EventType.Layout });
        Send(dialog, new Event { type = EventType.Repaint });
        dialog.SelectFolder("Assets/FNRFixture");
        Assert(dialog.OriginalName == "FNRFixture", "target not switched");
        Send(dialog, new Event { type = EventType.Layout });
        Send(dialog, new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape });
        Assert(!dialog && session.Plan.Renames.Count == 0, "switching the target changed the plan");
        session.Plan.Rename("Assets/ExtraFolder", "RenamedExtra"); session.Apply(window);
        Assert(connection.OpenRenameDialog(), "renamed root not opened");
        dialog = Resources.FindObjectsOfTypeAll<RenameFolderWindow>().Single();
        Assert(dialog.OriginalName == "ExtraFolder", "renamed root lost its identity");
        dialog.Close();
        RenderNativeGui();
        CancelImport();

        OpenFixture(rootFileOnly: true);
        Assert(!connection.OpenRenameDialog(), "direct file treated as a folder");
        RenderNativeGui();
        CancelImport();
    }
    private static void DialogKeyboard()
    {
        // A name entered for the first time must be confirmed when it joins an existing folder.
        AssetDatabase.CreateFolder("Assets", "FNRExisting");
        RenameFolderWindow.Open(window, session, "Assets/FNRFixture");
        var merging = Resources.FindObjectsOfTypeAll<RenameFolderWindow>().Single();
        typeof(RenameFolderWindow).GetMethod("SetInput", Flags).Invoke(merging, new object[] { "FNRExisting" });
        Send(merging, new Event { type = EventType.Layout });
        Send(merging, new Event { type = EventType.Repaint });
        Send(merging, new Event { type = EventType.KeyDown, keyCode = KeyCode.Return });
        connection.Update();
        Assert(session.Validation.Merges.Count > 0 && connection.IsCovered, "entered name merges without confirmation");
        connection.AcknowledgeMerges();
        Assert(!connection.IsCovered, "acknowledged name still blocked");
        session.Plan.Reset(); session.Apply(window); connection.Update();
        AssetDatabase.DeleteAsset("Assets/FNRExisting");
        RenameFolderWindow.Open(window, session, "Assets/FNRFixture");
        var dialog = Resources.FindObjectsOfTypeAll<RenameFolderWindow>().Single();
        Send(dialog, new Event { type = EventType.Layout });
        Send(dialog, new Event { type = EventType.Repaint });
        Assert(dialog.OriginalName == "FNRFixture", "wrong rule baseline");
        typeof(RenameFolderWindow).GetField("input", Flags).SetValue(dialog, "000");
        Assert(!dialog.ChooseTemplate(RenameTemplate.TrimLeadingDigits), "empty digit candidate available");
        Assert((string)typeof(RenameFolderWindow).GetField("input", Flags).GetValue(dialog) == "000", "invalid candidate changed input");
        typeof(RenameFolderWindow).GetField("input", Flags).SetValue(dialog, "【00avatar_pack】");
        Assert(dialog.ChooseTemplate(RenameTemplate.TrimSymbols), "trim candidate unavailable");
        Send(dialog, new Event { type = EventType.Layout });
        Send(dialog, new Event { type = EventType.Repaint });
        Assert(dialog.ChooseTemplate(RenameTemplate.TrimLeadingDigits), "leading digit candidate unavailable");
        Send(dialog, new Event { type = EventType.Layout });
        Send(dialog, new Event { type = EventType.Repaint });
        Assert(dialog.ChooseTemplate(RenameTemplate.UpperCamel), "composed case candidate unavailable");
        Assert(dialog.OriginalName == "FNRFixture", "template mutated original name");
        Assert(!session.Plan.Renames.ContainsKey("Assets/FNRFixture"), "template committed plan before Apply");
        Send(dialog, new Event { type = EventType.Layout });
        Send(dialog, new Event { type = EventType.Repaint });
        Send(dialog, new Event { type = EventType.KeyDown, keyCode = KeyCode.Return });
        Assert(session.Plan.Renames.TryGetValue("Assets/FNRFixture", out string name) && name == "AvatarPack", "Enter did not apply candidate");
        Assert(!dialog, "Enter did not close dialog");
        RenameFolderWindow.Open(window, session, "Assets/FNRFixture");
        dialog = Resources.FindObjectsOfTypeAll<RenameFolderWindow>().Single();
        Assert(dialog.OriginalName == "FNRFixture", "reopening lost original name");
        Assert((string)typeof(RenameFolderWindow).GetField("input", Flags).GetValue(dialog) == "AvatarPack", "reopening lost current name");
        Send(dialog, new Event { type = EventType.Layout });
        Send(dialog, new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape });
        RenameFolderWindow.Open(window, session, "Assets/FNRFixture");
        dialog = Resources.FindObjectsOfTypeAll<RenameFolderWindow>().Single();
        typeof(RenameFolderWindow).GetField("input", Flags).SetValue(dialog, "Discarded");
        Send(dialog, new Event { type = EventType.Layout });
        Send(dialog, new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape });
        Assert(session.Plan.Renames["Assets/FNRFixture"] == "AvatarPack" && !dialog, "Escape changed the saved plan");
    }
    private static void ExecuteImport()
    {
        try { Next(); }
        catch (Exception ex) { Finish(ex); return; }
        EditorApplication.update += Timeout;
        deadline = EditorApplication.timeSinceStartup + 60;
    }
    private static double deadline;
    private static void Timeout() { if (EditorApplication.timeSinceStartup > deadline) Finish(new Exception("Native import timed out")); }
    private static void Failed(string name, string error) { Finish(new Exception(error)); }
    private static void Imported(string name)
    {
        if (!name.Contains("Fixture")) return;
        AssetDatabase.importPackageCompleted -= Imported;
        EditorApplication.update -= Timeout;
        EditorApplication.delayCall += () => { if (importStage == 0) VerifyImported(); else if (importStage == 1) VerifyUpdatedImport(); else VerifyMergedImport(); };
    }
    private static void VerifyImported()
    {
        try
        {
            Test("Native import preserves every Unity-prepared GUID and destination", () =>
            {
                foreach (var pair in preparedGuids)
                {
                    string target = pair.Key.Replace("Assets/FNRFixture", "Assets/Content");
                    Assert(AssetDatabase.AssetPathToGUID(target) == pair.Value, "GUID/destination mismatch: " + target);
                }
                Assert(!Directory.Exists("Assets/FNRFixture"), "original folder created");
            });
            Test("Prefab, material, texture and scene references survive", () =>
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Content/Models/Cube.prefab");
                Assert(prefab != null, "prefab missing");
                var material = prefab.GetComponent<Renderer>().sharedMaterial;
                Assert(AssetDatabase.GetAssetPath(material) == "Assets/Content/Models/Material.mat", "material reference");
                Assert(AssetDatabase.GetAssetPath(material.mainTexture) == "Assets/Content/Textures/Color.png", "texture destination/reference");
                var scene = EditorSceneManager.OpenScene("Assets/Content/Example.unity");
                Assert(scene.GetRootGameObjects()[0].GetComponent<Renderer>().sharedMaterial == material, "scene reference");
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            });
            Test("GUID conflicts and file collisions block execution", ProjectConflicts);
            Test("Successful import saves history and cancel does not overwrite it", () =>
            {
                Assert(new RenameHistory().Load()["FNRFixture"] == "Content", "successful history missing");
                OpenFixture(root: "FNRFixture");
                Assert(session.Plan.Items.All(x => x.ProjectAsset || x.OriginalPath.StartsWith("Assets/Content")), "GUID positions not restored");
                session.Plan.Rename("Assets/Content", "Cancelled"); session.Apply(window);
                CancelImport();
                Assert(new RenameHistory().Load()["FNRFixture"] == "Content", "cancel overwrote history");
            });
            Test("Reimport respects Unity's existing destination paths", Reimport);
            importStage = 1;
            AssetDatabase.importPackageCompleted += Imported;
            EditorApplication.delayCall += ExecuteConfirmedImport;
        }
        catch (Exception ex) { Finish(ex); }
    }
    private static void ProjectConflicts()
    {
        var item = Item(100, "Assets/Other/Asset.txt");
        item.Guid = fixtureGuids["Assets/FNRFixture/Models/Cube.prefab"];
        Assert(!ProjectValidation.Validate(new ImportPlan(new[] { item })).Valid, "same GUID elsewhere accepted");
        item.Guid = 100.ToString("x32"); item.OriginalPath = "Assets/Content/Models/Cube.prefab";
        Assert(!ProjectValidation.Validate(new ImportPlan(new[] { item })).Valid, "different GUID overwrite accepted");
        item.OriginalPath = "Assets/Content/Models/Cube.prefab/Child.txt";
        Assert(!ProjectValidation.Validate(new ImportPlan(new[] { item })).Valid, "file as parent accepted");
    }
    private static void Reimport()
    {
        OpenFixture();
        Assert(session.Plan.Items.Where(x => !x.ProjectAsset).All(x => x.OriginalPath.StartsWith("Assets/Content")), "Unity existing paths not respected");
        Assert(session.Plan.ValidateStructure().All(x => !x.IsError), "reimport invalid structure");
        CancelImport();
        BuildUpdatedFixture();
        OpenFixture();
        Assert(session.Plan.Items.Any(x => x.Selected), "changed package not selected");
        session.Plan.Rename("Assets/Content", "Moved"); session.Apply(window); connection.Update();
        Assert(!session.Validation.Valid && connection.HasErrors && connection.IsCovered, "changed existing assets could be moved");
        session.Plan.Reset(); session.Apply(window); connection.Update();
        Assert(session.Validation.Valid && session.Validation.Updates.Count > 0, "same-path update not detected");
        Assert(session.Plan.Items.Single(x => x.ExportedPath == "Assets/FNRFixture/New.txt").OriginalPath == "Assets/Content/New.txt", "new file left in old package root");
        Assert(!connection.IsCovered && !File.Exists("Assets/Content/New.txt"), "plain update asks for confirmation or wrote files");
    }
    private static void BuildUpdatedFixture()
    {
        Assert(AssetDatabase.MoveAsset("Assets/Content", "Assets/FNRFixture") == "", "restore export name");
        var material = AssetDatabase.LoadAssetAtPath<Material>("Assets/FNRFixture/Models/Material.mat");
        material.color = Color.green; EditorUtility.SetDirty(material); AssetDatabase.SaveAssets();
        File.WriteAllText("Assets/FNRFixture/New.txt", "new file in the original package root"); AssetDatabase.Refresh();
        newFileGuid = AssetDatabase.AssetPathToGUID("Assets/FNRFixture/New.txt");
        AssetDatabase.ExportPackage("Assets/FNRFixture", package, ExportPackageOptions.Recurse);
        Assert(AssetDatabase.MoveAsset("Assets/FNRFixture", "Assets/Content") == "", "restore current name");
        Assert(AssetDatabase.DeleteAsset("Assets/Content/New.txt"), "new-file reimport fixture not removed");
        // The package is a newer version than the asset currently in the project.
        material.color = Color.red; EditorUtility.SetDirty(material); AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }
    private static void ExecuteConfirmedImport()
    {
        try
        {
            connection.Update();
            Assert(!connection.IsBlocked && !connection.IsCovered, "import blocked");
            ExecuteImport();
        }
        catch (Exception ex) { Finish(ex); }
    }
    private static void VerifyUpdatedImport()
    {
        try
        {
            Test("New sibling files import into the GUID-resolved root and updates preserve references", () =>
            {
                Assert(AssetDatabase.AssetPathToGUID("Assets/Content/New.txt") == newFileGuid, "new sibling GUID/destination wrong");
                Assert(!Directory.Exists("Assets/FNRFixture"), "old root recreated");
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Content/Models/Cube.prefab");
                var material = prefab.GetComponent<Renderer>().sharedMaterial;
                Assert(material.color == Color.green && AssetDatabase.AssetPathToGUID("Assets/Content/Models/Material.mat") == fixtureGuids["Assets/FNRFixture/Models/Material.mat"], "material update or GUID lost");
                Assert(new RenameHistory().Load()["FNRFixture"] == "Content", "existing GUID import changed history");
            });
            Test("History applies to a different package with the same source root and merge confirmation is required", BuildMergeFixture);
            Test("ProjectSettings final arrays preserve existing merged folder metadata", WizardMergeArrays);
            OpenFixture();
            Assert(session.AutomaticRenames == 1, "same-name history not automatically applied");
            var result = session.Validate();
            Assert(result.Valid && result.Merges.Count == 2, "root/child folder merge classification wrong");
            Assert(bridge.GetItems(window).Cast<object>().All(x => !bridge.Read<bool>(x, "isFolder")), "merged folders would be imported");
            Assert(!connection.IsCovered, "merge from the history asks for confirmation");
            // A folder that appears after the name was decided has not been seen by the user.
            session.Plan.Rename("Assets/(hamanosis)", "FNRLate"); session.Apply(window); connection.Update();
            Assert(!connection.IsCovered, "new name asks for confirmation");
            AssetDatabase.CreateFolder("Assets", "FNRLate");
            connection.MarkProjectChanged(); connection.Update();
            Assert(connection.IsCovered && connection.NeedsConfirmation, "late merge not confirmed");
            connection.AcknowledgeMerges();
            Assert(!connection.IsCovered, "acknowledged merge still blocked");
            AssetDatabase.DeleteAsset("Assets/FNRLate");
            session.Plan.Rename("Assets/(hamanosis)", "hamanosis"); session.Apply(window);
            importStage = 2;
            AssetDatabase.importPackageCompleted += Imported;
            EditorApplication.delayCall += ExecuteConfirmedImport;
        }
        catch (Exception ex) { Finish(ex); }
    }
    private static void BuildMergeFixture()
    {
        foreach (string root in new[] { "Assets/(hamanosis)", "Assets/hamanosis" })
            if (AssetDatabase.IsValidFolder(root)) AssetDatabase.DeleteAsset(root);
        AssetDatabase.CreateFolder("Assets", "hamanosis");
        AssetDatabase.CreateFolder("Assets/hamanosis", "Models");
        retainedRootGuid = AssetDatabase.AssetPathToGUID("Assets/hamanosis");
        retainedModelsGuid = AssetDatabase.AssetPathToGUID("Assets/hamanosis/Models");
        File.WriteAllText("Assets/hamanosis/Keep.txt", "existing unrelated file"); AssetDatabase.Refresh();
        AssetDatabase.CreateFolder("Assets", "(hamanosis)");
        AssetDatabase.CreateFolder("Assets/(hamanosis)", "Models");
        var material = new Material(Shader.Find("Standard"));
        material.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Content/Textures/Color.png");
        AssetDatabase.CreateAsset(material, "Assets/(hamanosis)/Models/Added.mat");
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.GetComponent<Renderer>().sharedMaterial = material;
        PrefabUtility.SaveAsPrefabAsset(cube, "Assets/(hamanosis)/Models/Added.prefab"); UnityEngine.Object.DestroyImmediate(cube);
        AssetDatabase.SaveAssets();
        mergeGuids = AssetDatabase.GetAllAssetPaths().Where(x => x.StartsWith("Assets/(hamanosis)", StringComparison.Ordinal)).ToDictionary(x => x, x => AssetDatabase.AssetPathToGUID(x));
        AssetDatabase.ExportPackage("Assets/(hamanosis)", package, ExportPackageOptions.Recurse);
        Assert(AssetDatabase.DeleteAsset("Assets/(hamanosis)"), "merge fixture source not removed");
        new RenameHistory().Save(new Dictionary<string, string> { { "(hamanosis)", "hamanosis" } });
        var virtualPlan = new ImportPlan(new[] { Item(1301, "Assets/(hamanosis)/DifferentFile.txt") });
        RenameHistory.Apply(virtualPlan, new RenameHistory().Load());
        var virtualResult = ProjectValidation.Validate(virtualPlan);
        Assert(virtualResult.Valid && virtualResult.Merges.Count == 1 && virtualResult.PreservedFolderItems.Count == 0, "virtual root collision not confirmed");
    }
    private static void WizardMergeArrays()
    {
        OpenFixture(true);
        var result = session.Validate();
        Assert(result.Valid && result.Merges.Count == 2, "wizard merge invalid");
        Next();
        connection.Update();
        Assert(SettingsStep && session.KeepsEveryExistingFolder, "settings page missing");
        var assets = WizardField<System.Collections.IEnumerable>("m_AssetContentItems");
        Assert(assets.Cast<object>().All(item => !bridge.Read<bool>(item, "isFolder")), "merged folders retained in final assets list");
        Assert(bridge.GetItems(window).Length == 1, "settings array incorrectly filtered");
        CancelImport();
    }
    private static void VerifyMergedImport()
    {
        try
        {
            Test("Confirmed folder merge keeps existing metadata and all asset GUIDs and references", () =>
            {
                Assert(AssetDatabase.AssetPathToGUID("Assets/hamanosis") == retainedRootGuid, "existing root GUID overwritten");
                Assert(AssetDatabase.AssetPathToGUID("Assets/hamanosis/Models") == retainedModelsGuid, "existing child folder GUID overwritten");
                foreach (var entry in mergeGuids.Where(x => x.Key.EndsWith(".mat", StringComparison.Ordinal) || x.Key.EndsWith(".prefab", StringComparison.Ordinal)))
                    Assert(AssetDatabase.AssetPathToGUID(entry.Key.Replace("(hamanosis)", "hamanosis")) == entry.Value, "merged asset GUID lost");
                var added = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/hamanosis/Models/Added.prefab");
                Assert(AssetDatabase.GetAssetPath(added.GetComponent<Renderer>().sharedMaterial) == "Assets/hamanosis/Models/Added.mat", "new prefab/material reference lost");
                Assert(File.ReadAllText("Assets/hamanosis/Keep.txt") == "existing unrelated file", "unrelated existing file changed");
                Assert(!Directory.Exists("Assets/(hamanosis)"), "old root recreated in merged import");
                Assert(new RenameHistory().Load()["(hamanosis)"] == "hamanosis", "merged history missing");
            });
            Finish(null);
        }
        catch (Exception ex) { Finish(ex); }
    }
    private static void Finish(Exception error)
    {
        EditorApplication.update -= Timeout;
        AssetDatabase.importPackageCompleted -= Imported;
        AssetDatabase.importPackageFailed -= Failed;
        if (error != null) { Results.Add("FAIL " + error); Debug.LogException(error); }
        File.WriteAllLines(Path.Combine(output, Application.isBatchMode ? "results.txt" : "gui-results.txt"), Results);
        EditorApplication.Exit(error == null ? 0 : 1);
    }
}
