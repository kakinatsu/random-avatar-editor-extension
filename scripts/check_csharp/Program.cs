// C#の構文エラーと、Unity 2022.3で使えない新しい構文を見つける。
// 配布するコードについては、次の誤りも見つける。
// - MonoBehaviourの、クラス名とファイル名の不一致と、IEditorOnly の付け忘れ
// - アバターに付ける側のコードへの、編集画面専用の機能の混入（EditorOnlyCode.cs）
// - 「for こまど お着替えアシスト」の、倍率の書き漏らし（ScaleTable.cs）
// - 利用者が保存した設定を読み込めなくなる変更（SavedData.cs。比較元を渡したときだけ）
//
//   dotnet run --project scripts/check_csharp -- <フォルダ> [比較元のコミット]
//
// 比較元（例: origin/main）を渡すと、そこから分岐した後の変更を調べる。フォルダは、今いる場所からの相対パスで渡す。
// 保存される設定をわざと変える場合は、環境変数 PR_BODY に「保存データ変更OK: <名前>」の行を書く。
//
// UnityやSDKのDLLは読まないので、型の間違いや、存在しない関数の呼び出しは見つからない。
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Unity 2022.3のコンパイラは C# 9.0
const LanguageVersion UnityVersion = LanguageVersion.CSharp9;
// #if の組み合わせは2のべき乗で増えるため、1ファイルで使えるシンボルの数に上限を置く
const int MaxSymbols = 10;
// クラス名とファイル名の不一致を、直るまで見逃すクラス。直したPRで、ここから消す
var knownMismatches = new Dictionary<string, string>
{
    ["ForKomadoTools.AvatarScale.ForKomadoMaterialMatchSettings"] = "Issue #2",
    ["ForKomadoTools.AvatarScale.ForKomadoOutfitMenuMarker"] = "Issue #2",
};

if (args.Length is not (1 or 2) || !Directory.Exists(args[0]))
{
    Console.Error.WriteLine("使い方: dotnet run --project scripts/check_csharp -- <フォルダ> [比較元のコミット]");
    return 2;
}

var files = Directory.GetFiles(args[0], "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray();
if (files.Length == 0)
{
    Console.Error.WriteLine($"{args[0]}: .cs ファイルがありません。");
    return 2;
}

var problems = new SortedSet<string>(StringComparer.Ordinal);
var types = new Dictionary<string, TypeInfo>(StringComparer.Ordinal);
var parses = 0;
foreach (var file in files)
{
    var source = File.ReadAllText(file);
    var symbols = SourceTree.FindSymbols(source);
    var shipped = SourceTree.IsShipped(Path.GetRelativePath(args[0], file));
    if (symbols.Length > MaxSymbols)
    {
        problems.Add($"{file}: #if のシンボルが{symbols.Length}個あり、すべての組み合わせを調べられません（上限{MaxSymbols}個）。");
        continue;
    }
    // #if のどちら側も調べるため、シンボルの有無をすべての組み合わせで試す
    for (var bits = 0; bits < 1 << symbols.Length; bits++)
    {
        var defined = symbols.Where((_, i) => (bits & (1 << i)) != 0).ToArray();
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(UnityVersion, preprocessorSymbols: defined), file);
        foreach (var error in FindErrors(file, tree))
            problems.Add(error);
        if (shipped)
            CollectTypes(file, tree, types);
        parses++;
    }
}

foreach (var problem in FindComponentProblems(types, knownMismatches))
    problems.Add(problem);

var current = SourceTree.Read(args[0]);
foreach (var problem in EditorOnlyCode.Find(current).Concat(ScaleTable.Find(current)))
    problems.Add(problem);
if (args.Length == 2)
{
    var changes = SavedData.Compare(SourceTree.ReadCommit(args[0], args[1]), current);
    foreach (var problem in SavedData.Reject(changes, Environment.GetEnvironmentVariable("PR_BODY") ?? ""))
        problems.Add(problem);
}

foreach (var problem in problems)
    Console.WriteLine(problem);
if (problems.Count > 0)
{
    Console.WriteLine($"\n{problems.Count}件の問題があります。");
    return 1;
}
Console.WriteLine($"問題はありません（{files.Length}ファイル、#if の組み合わせを含めて{parses}通りを確認）。");
return 0;

static IEnumerable<string> FindErrors(string file, SyntaxTree tree)
{
    // 新しい構文の一部（ファイル単位の namespace など）は、構文解析ではなくコンパイルの段階で報告される。
    // DLLを渡さないコンパイルでは型のエラーが大量に出るため、「この版では使えない」というエラーだけを拾う。
    var tooNew = CSharpCompilation.Create("check", [tree]).GetDiagnostics().Where(d => d.Id == "CS8773");
    foreach (var error in tree.GetDiagnostics().Concat(tooNew).Where(d => d.Severity == DiagnosticSeverity.Error))
    {
        var position = error.Location.GetLineSpan().StartLinePosition;
        yield return $"{file}:{position.Line + 1}:{position.Character + 1}: {error.Id} {error.GetMessage()}";
    }
}

// partial や #if で分かれた宣言は、1つの型にまとめる。
static void CollectTypes(string file, SyntaxTree tree, Dictionary<string, TypeInfo> types)
{
    foreach (var node in tree.GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>())
    {
        if (node is not (ClassDeclarationSyntax or InterfaceDeclarationSyntax))
            continue;
        var parents = node.Ancestors().Reverse().Select(parent => parent switch
        {
            BaseNamespaceDeclarationSyntax space => space.Name.ToString(),
            TypeDeclarationSyntax outer => outer.Identifier.ValueText,
            _ => null,
        }).OfType<string>();
        var name = node.Identifier.ValueText;
        var fullName = string.Join(".", parents.Append(name));
        if (!types.TryGetValue(fullName, out var type))
            types[fullName] = type = new TypeInfo(name);
        type.Files.Add(file);
        type.Locations.Add($"{file}:{node.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1}");
        type.IsAbstract |= node.Modifiers.Any(SyntaxKind.AbstractKeyword);
        foreach (var parent in node.BaseList?.Types ?? default)
            type.Bases.Add(SimpleName(parent.Type));
    }
}

static string SimpleName(TypeSyntax type) => type switch
{
    QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
    AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
    SimpleNameSyntax simple => simple.Identifier.ValueText,
    _ => type.ToString(),
};

// DLLを読まないので、継承は型の名前だけでたどる。外部のパッケージのクラスを経由した継承は見つからない。
static IEnumerable<string> FindComponentProblems(Dictionary<string, TypeInfo> types, Dictionary<string, string> knownMismatches)
{
    var byName = types.Values.ToLookup(type => type.Name);
    foreach (var (fullName, type) in types)
    {
        var ancestors = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>(type.Bases);
        while (pending.TryPop(out var name))
        {
            if (!ancestors.Add(name))
                continue;
            foreach (var parent in byName[name].SelectMany(found => found.Bases))
                pending.Push(parent);
        }
        // abstract のクラスはアバターに付けられない。継承した側で調べる
        if (type.IsAbstract || !ancestors.Contains("MonoBehaviour"))
            continue;

        var location = type.Locations.First();
        var matches = type.Files.Any(file => Path.GetFileNameWithoutExtension(file) == type.Name);
        var known = knownMismatches.TryGetValue(fullName, out var issue);
        if (!matches && !known)
            yield return $"{location}: MonoBehaviourの {type.Name} が、名前の違うファイルにあります。{type.Name}.cs に置いてください。";
        if (matches && known)
            yield return $"{location}: {type.Name} のファイル名は直っています。scripts/check_csharp/Program.cs の knownMismatches から消してください（{issue}）。";
        if (!ancestors.Contains("IEditorOnly") && !ancestors.Contains("INDMFEditorOnly"))
            yield return $"{location}: MonoBehaviourの {type.Name} に、IEditorOnly か INDMFEditorOnly が付いていません。";
    }
}

sealed class TypeInfo(string name)
{
    public string Name { get; } = name;
    public bool IsAbstract { get; set; }
    public SortedSet<string> Files { get; } = new(StringComparer.Ordinal);
    public SortedSet<string> Locations { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Bases { get; } = new(StringComparer.Ordinal);
}
