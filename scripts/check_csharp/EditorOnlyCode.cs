using Microsoft.CodeAnalysis;

/// <summary>
/// アバターに付ける側のコード（Editor専用でないアセンブリ）から、編集画面専用の機能を #if UNITY_EDITOR なしで使っている箇所を見つける。
/// 混ざっていると、アバターのビルドでコンパイルエラーになるおそれがある。
/// </summary>
static class EditorOnlyCode
{
    // using だけが #if で囲まれている場合に見つけられる、UnityEditorの型。ほかの型は、using が囲まれていないか、UnityEditor. を付けて書いたときだけ見つかる
    static readonly string[] EditorTypes =
    [
        "AnimationUtility", "ArrayUtility", "AssetDatabase", "AssetImporter", "AssetPostprocessor", "BuildPipeline",
        "CustomEditor", "CustomPropertyDrawer", "Editor", "EditorApplication", "EditorGUI", "EditorGUILayout",
        "EditorGUIUtility", "EditorPrefs", "EditorStyles", "EditorUserBuildSettings", "EditorUtility", "EditorWindow",
        "GameObjectUtility", "GenericMenu", "GlobalObjectId", "Handles", "HandleUtility", "InitializeOnLoad",
        "InitializeOnLoadMethod", "MenuCommand", "MenuItem", "MessageType", "ModelImporter", "MonoScript",
        "ObjectNames", "PrefabUtility", "PropertyDrawer", "SceneView", "Selection", "SerializedObject",
        "SerializedProperty", "SessionState", "TextureImporter", "Tools", "Undo",
    ];
    static readonly string EditorStubs = $"namespace UnityEditor {{ {string.Concat(EditorTypes.Select(name => $"public class {name} {{ }} "))}}}";

    public static IEnumerable<string> Find(SourceTree tree)
    {
        // UnityのDLLを読まないので、エラーはどちらでも大量に出る。UNITY_EDITOR を外したときだけ増えるエラーを拾う
        var sources = tree.Sources.Where(source => !source.IsEditor).ToArray();
        var editor = SourceTree.Compile(sources, EditorStubs);
        var player = SourceTree.Compile(sources, "", editor: false);
        var ignored = Errors(editor).Select(Key).ToHashSet();
        var editorTrees = editor.SyntaxTrees.ToLookup(file => file.FilePath);
        foreach (var error in Errors(player).Where(error => !ignored.Contains(Key(error))))
        {
            var location = error.Location.GetLineSpan();
            // #else の側にしかないコードは比べられないので、対象から外す
            var other = editorTrees[location.Path].First();
            if (other.GetRoot().FindTrivia(error.Location.SourceSpan.Start).IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.DisabledTextTrivia))
                continue;
            var position = location.StartLinePosition;
            yield return $"{location.Path}:{position.Line + 1}:{position.Character + 1}: UNITY_EDITOR がないとコンパイルできません。#if UNITY_EDITOR で囲むか、Editorフォルダへ移してください（{error.Id} {error.GetMessage()}）。";
        }
    }

    static IEnumerable<Diagnostic> Errors(Compilation compilation) =>
        compilation.GetDiagnostics().Where(item => item.Severity == DiagnosticSeverity.Error && item.Location.IsInSource);

    static (string, int, string) Key(Diagnostic error) =>
        (error.Location.SourceTree!.FilePath, error.Location.SourceSpan.Start, error.Id);
}
