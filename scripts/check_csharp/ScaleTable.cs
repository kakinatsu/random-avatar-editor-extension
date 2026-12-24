using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>「for こまど お着替えアシスト」の倍率の表に、アバターの全組み合わせがあるかを調べる。</summary>
static class ScaleTable
{
    const string AvatarEnum = "ForKomadoAvatar";
    const string TableField = "OfficialMultipliers";

    public static IEnumerable<string> Find(SourceTree tree)
    {
        var nodes = tree.Sources.Where(source => source.Text.Contains(AvatarEnum))
            .SelectMany(source => CSharpSyntaxTree.ParseText(source.Text, new CSharpParseOptions(LanguageVersion.CSharp9), source.Path)
                .GetRoot().DescendantNodes()).ToArray();
        var avatars = nodes.OfType<EnumDeclarationSyntax>().FirstOrDefault(node => node.Identifier.ValueText == AvatarEnum);
        if (avatars is null)
            yield break;

        // 表は並び順で引くので、番号を指定すると行や列がずれる
        foreach (var member in avatars.Members.Where(member => member.EqualsValue is not null))
            yield return $"{Location(member)}: {AvatarEnum} の {member.Identifier.ValueText} に番号を指定しないでください。倍率の表とずれます。";

        var table = nodes.OfType<VariableDeclaratorSyntax>().FirstOrDefault(node => node.Identifier.ValueText == TableField);
        if (table?.Initializer?.Value is not InitializerExpressionSyntax rows)
        {
            yield return $"{Location(avatars)}: 倍率の表 {TableField} が見つかりません。名前や書き方を変えたら、scripts/check_csharp/ScaleTable.cs も直してください。";
            yield break;
        }

        var names = avatars.Members.Select(member => member.Identifier.ValueText).ToArray();
        if (rows.Expressions.Count > names.Length)
            yield return $"{Location(table)}: 倍率の表の行が、アバターの数（{names.Length}）より多くあります。";
        for (var i = 0; i < names.Length; i++)
        {
            if (i >= rows.Expressions.Count)
            {
                yield return $"{Location(table)}: 倍率の表に、{names[i]} から変換する行がありません。";
                continue;
            }
            var cells = rows.Expressions[i] is InitializerExpressionSyntax row ? row.Expressions.ToArray() : [];
            if (cells.Length > names.Length)
                yield return $"{Location(rows.Expressions[i])}: {names[i]} の行の倍率が、アバターの数（{names.Length}）より多くあります。";
            for (var j = 0; j < names.Length; j++)
            {
                if (j >= cells.Length || cells[j] is not LiteralExpressionSyntax { Token.Value: float and > 0 })
                    yield return $"{Location(rows.Expressions[i])}: {names[i]} から {names[j]} への倍率がありません。";
            }
        }
    }

    static string Location(Microsoft.CodeAnalysis.SyntaxNode node)
    {
        var position = node.GetLocation().GetLineSpan();
        return $"{position.Path}:{position.StartLinePosition.Line + 1}";
    }
}
