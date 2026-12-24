using System.Diagnostics;
using System.Formats.Tar;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>配布するC#のファイルと、それが入るアセンブリ。</summary>
sealed class SourceTree
{
    // 配布ZIPに入らないフォルダ（scripts/build_release.py の EXCLUDED と揃える）
    static readonly string[] TestFolders = ["Tests", "Tests~"];
    // .NETの標準の型（List<T> など）を解決するために使う
    static readonly MetadataReference[] StandardLibrary = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Select(path => (MetadataReference)MetadataReference.CreateFromFile(path)).ToArray();

    public sealed record Source(string Path, string Text, string Assembly, bool IsEditor);

    public List<Source> Sources { get; } = [];

    public static bool IsShipped(string relativePath) => !relativePath.Split('/', '\\').Any(TestFolders.Contains);

    public static SourceTree Read(string folder)
    {
        return new SourceTree(Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .Where(path => IsTarget(Path.GetRelativePath(folder, path)))
            .ToDictionary(path => path.Replace('\\', '/'), File.ReadAllText));
    }

    /// <summary>比較元から分岐した時点の内容を読む。</summary>
    public static SourceTree ReadCommit(string folder, string commit)
    {
        using var forkPoint = new StreamReader(new MemoryStream(Git("merge-base", commit, "HEAD")));
        var archive = Git("archive", "--format=tar", $"{forkPoint.ReadToEnd().Trim()}:./{folder.TrimEnd('/', '\\')}");
        var files = new Dictionary<string, string>();
        using var tar = new TarReader(new MemoryStream(archive));
        while (tar.GetNextEntry() is { } entry)
        {
            if (entry.DataStream is null || !IsTarget(entry.Name))
                continue;
            using var reader = new StreamReader(entry.DataStream);
            files[entry.Name] = reader.ReadToEnd();
        }
        return new SourceTree(files);
    }

    SourceTree(Dictionary<string, string> files)
    {
        var assemblies = files.Where(file => file.Key.EndsWith(".asmdef"))
            .ToDictionary(file => Folder(file.Key), file => ReadAssembly(file.Value));
        foreach (var (path, text) in files.Where(file => file.Key.EndsWith(".cs")).OrderBy(file => file.Key, StringComparer.Ordinal))
        {
            // asmdefは、そのフォルダより下のすべてのファイルに効く。いちばん近いものが使われる
            var folder = Folder(path);
            while (folder != "" && !assemblies.ContainsKey(folder))
                folder = Folder(folder);
            var (name, isEditor) = assemblies.GetValueOrDefault(folder, ("", path.Split('/').Contains("Editor")));
            Sources.Add(new Source(path, text, name, isEditor));
        }
    }

    static bool IsTarget(string relativePath) =>
        IsShipped(relativePath) && (relativePath.EndsWith(".cs") || relativePath.EndsWith(".asmdef"));

    static string Folder(string path) => path[..Math.Max(path.LastIndexOf('/'), 0)];

    static (string Name, bool IsEditor) ReadAssembly(string text)
    {
        using var json = JsonDocument.Parse(text);
        var platforms = json.RootElement.TryGetProperty("includePlatforms", out var value)
            ? value.EnumerateArray().Select(item => item.GetString()).ToArray()
            : [];
        return (json.RootElement.GetProperty("name").GetString()!, platforms is ["Editor"]);
    }

    static byte[] Git(params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("git", arguments) { RedirectStandardOutput = true })!;
        using var output = new MemoryStream();
        process.StandardOutput.BaseStream.CopyTo(output);
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} に失敗しました。");
        return output.ToArray();
    }

    public static string[] FindSymbols(string source)
    {
        // 無効な側の中にある #if も、ディレクティブとして読み取られる
        return CSharpSyntaxTree.ParseText(source).GetRoot()
            .DescendantNodes(descendIntoTrivia: true)
            .OfType<ConditionalDirectiveTriviaSyntax>()
            .SelectMany(directive => directive.Condition.DescendantNodesAndSelf())
            .OfType<IdentifierNameSyntax>()
            .Select(name => name.Identifier.ValueText)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Windows向けのUnity 2022.3.22f1と同じシンボルで解析する。UNITY_ で始まらないシンボルは、すべて定義されているとみなす。
    /// </summary>
    public static CSharpCompilation Compile(IEnumerable<Source> sources, string stubs, bool editor = true)
    {
        var trees = sources.Select(source => CSharpSyntaxTree.ParseText(
            source.Text,
            new CSharpParseOptions(LanguageVersion.CSharp9, preprocessorSymbols: FindSymbols(source.Text).Where(symbol => IsDefined(symbol, editor))),
            source.Path));
        return CSharpCompilation.Create("check", trees.Append(CSharpSyntaxTree.ParseText(stubs, new CSharpParseOptions(LanguageVersion.CSharp9))), StandardLibrary,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    static bool IsDefined(string symbol, bool editor)
    {
        if (!symbol.StartsWith("UNITY_"))
            return true;
        if (symbol is "UNITY_EDITOR" or "UNITY_EDITOR_WIN" or "UNITY_EDITOR_64")
            return editor;
        if (symbol is "UNITY_STANDALONE" or "UNITY_STANDALONE_WIN" or "UNITY_64" or "UNITY_2022" or "UNITY_2022_3" or "UNITY_2022_3_22")
            return true;
        // UNITY_2021_2_OR_NEWER など
        var parts = symbol.Split('_');
        return symbol.EndsWith("_OR_NEWER") && parts.Length == 5
            && int.TryParse(parts[1], out var major) && int.TryParse(parts[2], out var minor)
            && (major, minor).CompareTo((2022, 3)) <= 0;
    }
}
