using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

/// <summary>
/// 利用者のシーン、Prefab、プロジェクト設定に保存される項目を比較元と比べ、保存済みの設定を読み込めなくなる変更を見つける。
/// </summary>
static class SavedData
{
    // 継承や属性をたどるのに必要な、Unityの型
    const string UnityStubs = """
        namespace UnityEngine
        {
            public class Object { }
            public class MonoBehaviour : Object { }
            public class ScriptableObject : Object { }
            public class SerializeField : System.Attribute { }
            public class SerializeReference : System.Attribute { }
        }
        namespace UnityEngine.Serialization
        {
            [System.AttributeUsage(System.AttributeTargets.Field, AllowMultiple = true)]
            public class FormerlySerializedAsAttribute : System.Attribute { public FormerlySerializedAsAttribute(string oldName) { } }
        }
        namespace UnityEditor
        {
            public class ScriptableSingleton<T> : UnityEngine.ScriptableObject { }
        }
        """;
    static readonly Regex Allow = new(@"^[\s\-*]*保存データ変更OK[:：]\s*`?(.+?)`?\s*$", RegexOptions.Multiline);

    /// <param name="Name">PRの本文で承認するときに書く名前。</param>
    public sealed record Change(string Name, string Reason);

    /// <summary>PRの本文で承認されていない変更を返す。型の名前を書くと、その中の変更もすべて認める。</summary>
    public static IEnumerable<string> Reject(IEnumerable<Change> changes, string body)
    {
        var allowed = Allow.Matches(body).Select(match => match.Groups[1].Value).ToArray();
        foreach (var change in changes)
        {
            if (allowed.Any(item => change.Name == item || change.Name.StartsWith(item + ".")))
                Console.WriteLine($"承認済み: {change.Name}: {change.Reason}");
            else
                yield return $"{change.Name}: {change.Reason}。利用者が保存した設定を読み込めなくなるおそれがあります。"
                    + $"わざと変える場合だけ、理由と次の行をPRの本文に書いてください。\n    保存データ変更OK: {change.Name}";
        }
    }

    public static IReadOnlyCollection<Change> Compare(SourceTree before, SourceTree after)
    {
        var changes = new HashSet<Change>();
        var visited = new HashSet<(string, string)>();
        var newRoots = FindRoots(after);
        foreach (var (name, (oldType, oldAssembly)) in FindRoots(before))
        {
            if (!newRoots.TryGetValue(name, out var found))
            {
                changes.Add(new(name, "クラスがなくなったか、クラス名か名前空間が変わっています"));
                continue;
            }
            if (found.Assembly != oldAssembly)
                changes.Add(new(name, $"asmdef名が変わっています（{oldAssembly} → {found.Assembly}）"));
            CompareFields(oldType, found.Type);
        }
        return changes;

        void CompareFields(INamedTypeSymbol oldType, INamedTypeSymbol newType)
        {
            // 自分自身を含む型で、止まらなくなるのを防ぐ
            if (!visited.Add((FullName(oldType), FullName(newType))))
                return;
            var newFields = SavedFields(newType).ToArray();
            foreach (var oldField in SavedFields(oldType))
            {
                var name = $"{FullName(oldType)}.{oldField.Name}";
                var newField = Find(oldField.Name);
                if (newField is null)
                {
                    changes.Add(new(name, "保存される変数がなくなったか、古い名前を FormerlySerializedAs で引き継がずに改名されています"));
                    continue;
                }
                foreach (var alias in FormerNames(oldField).Where(alias => Find(alias) is null))
                    changes.Add(new(name, $"以前の名前 {alias} を引き継ぐ FormerlySerializedAs がなくなっています"));
                CompareTypes(name, oldField.Type, newField.Type);
            }

            IFieldSymbol? Find(string name) =>
                newFields.FirstOrDefault(field => field.Name == name) ?? newFields.FirstOrDefault(field => FormerNames(field).Contains(name));
        }

        void CompareTypes(string name, ITypeSymbol oldType, ITypeSymbol newType)
        {
            var (oldElement, newElement) = (Element(oldType), Element(newType));
            var sameShape = oldElement is null == newElement is null;
            var (oldValue, newValue) = (oldElement ?? oldType, newElement ?? newType);
            if (sameShape && IsOwnEnum(oldValue) && IsOwnEnum(newValue))
                CompareEnums((INamedTypeSymbol)oldValue, (INamedTypeSymbol)newValue);
            else if (sameShape && IsOwnData(oldValue) && IsOwnData(newValue))
                CompareFields((INamedTypeSymbol)oldValue, (INamedTypeSymbol)newValue);
            else if (!sameShape || TypeName(oldValue) != TypeName(newValue))
                changes.Add(new(name, $"保存される変数の型が変わっています（{TypeName(oldType)} → {TypeName(newType)}）"));
        }

        void CompareEnums(INamedTypeSymbol oldType, INamedTypeSymbol newType)
        {
            var newMembers = newType.GetMembers().OfType<IFieldSymbol>().ToArray();
            foreach (var oldMember in oldType.GetMembers().OfType<IFieldSymbol>())
            {
                var name = $"{FullName(oldType)}.{oldMember.Name}";
                var newMember = newMembers.FirstOrDefault(member => member.Name == oldMember.Name);
                if (newMember is null)
                    changes.Add(new(name, $"保存される選択肢がなくなったか、改名されています（番号 {oldMember.ConstantValue}）"));
                else if (!Equals(Number(oldMember), Number(newMember)))
                    changes.Add(new(name, $"保存される選択肢の番号が変わっています（{oldMember.ConstantValue} → {newMember.ConstantValue}）"));
            }
        }
    }

    static Dictionary<string, (INamedTypeSymbol Type, string Assembly)> FindRoots(SourceTree tree)
    {
        var assemblies = tree.Sources.ToDictionary(source => source.Path, source => source.Assembly);
        var compilation = SourceTree.Compile(tree.Sources, UnityStubs);
        var roots = new Dictionary<string, (INamedTypeSymbol, string)>();
        foreach (var type in compilation.GetSymbolsWithName(_ => true, SymbolFilter.Type).OfType<INamedTypeSymbol>())
        {
            // abstract のクラスの変数は、継承した側で調べる
            if (type.TypeKind == TypeKind.Class && !type.IsAbstract && !type.IsGenericType && IsOwn(type)
                && (Inherits(type, "MonoBehaviour") || Inherits(type, "ScriptableObject")))
                roots[FullName(type)] = (type, assemblies[type.DeclaringSyntaxReferences[0].SyntaxTree.FilePath]);
        }
        return roots;
    }

    /// <summary>Unityが保存する変数を、継承元のものも含めて返す。</summary>
    static IEnumerable<IFieldSymbol> SavedFields(INamedTypeSymbol type)
    {
        for (var current = type; current is not null && IsOwn(current); current = current.BaseType)
        {
            foreach (var field in current.GetMembers().OfType<IFieldSymbol>())
            {
                if (field.IsStatic || field.IsConst || field.IsReadOnly || HasAttribute(field, "NonSerializedAttribute"))
                    continue;
                if (HasAttribute(field, "SerializeReference")
                    || ((field.DeclaredAccessibility == Accessibility.Public || HasAttribute(field, "SerializeField")) && CanSave(Element(field.Type) ?? field.Type)))
                    yield return field;
            }
        }
    }

    static bool CanSave(ITypeSymbol type)
    {
        // 外部のパッケージの型は、中身が分からない。保存されるものとして扱う
        if (type.TypeKind is TypeKind.Enum or TypeKind.Error)
            return true;
        if (IsOwn(type))
            return IsOwnData(type) || IsUnityObject(type);
        return IsUnityObject(type) || type.SpecialType is >= SpecialType.System_Boolean and <= SpecialType.System_UInt64
            or SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_String;
    }

    /// <summary>配列と List の要素の型。それ以外なら null。</summary>
    static ITypeSymbol? Element(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol { Rank: 1 } array => array.ElementType,
        INamedTypeSymbol { Name: "List", TypeArguments: [var element] } => element,
        _ => null,
    };

    // UnityStubs の型と、標準の型を除く
    static bool IsOwn(ISymbol symbol) => symbol.DeclaringSyntaxReferences is [var first, ..] && first.SyntaxTree.FilePath != "";
    static bool IsOwnEnum(ITypeSymbol type) => type.TypeKind == TypeKind.Enum && IsOwn(type);
    static bool IsOwnData(ITypeSymbol type) =>
        type.TypeKind is TypeKind.Class or TypeKind.Struct && IsOwn(type) && !IsUnityObject(type) && HasAttribute(type, "SerializableAttribute");
    static bool IsUnityObject(ITypeSymbol type) =>
        type is { Name: "Object", ContainingNamespace.Name: "UnityEngine" } || (type.BaseType is { } parent && IsUnityObject(parent));

    static bool Inherits(ITypeSymbol type, string name) =>
        type.BaseType is { } parent && (parent.Name == name || Inherits(parent, name));
    static bool HasAttribute(ISymbol symbol, string name) =>
        symbol.GetAttributes().Any(attribute => attribute.AttributeClass?.Name == name);
    static IEnumerable<string> FormerNames(IFieldSymbol field) => field.GetAttributes()
        .Where(attribute => attribute.AttributeClass?.Name == "FormerlySerializedAsAttribute" && attribute.ConstructorArguments is [{ Value: string }])
        .Select(attribute => (string)attribute.ConstructorArguments[0].Value!);

    // enumの元の型（int や byte）が変わっても、番号が同じなら同じとみなす
    static decimal? Number(IFieldSymbol member) => member.ConstantValue is { } value ? Convert.ToDecimal(value) : null;

    static string FullName(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
    // using の有無で変わらないように、名前空間を除いて比べる
    static string TypeName(ITypeSymbol type) => type switch
    {
        IErrorTypeSymbol { TypeArguments: [] } => type.Name,
        _ when Element(type) is { } element => $"{TypeName(element)}[]",
        _ => type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
    };
}
