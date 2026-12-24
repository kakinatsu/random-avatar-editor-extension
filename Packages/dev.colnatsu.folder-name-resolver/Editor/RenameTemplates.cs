using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FolderNameResolver
{
    internal enum RenameTemplate
    {
        TrimSymbols,
        UpperCamel,
        LowerCamel,
        UpperSnake,
        LowerSnake,
        TrimLeadingDigits
    }

    internal static class RenameTemplates
    {
        public static string LeadingNameWarning(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (char.IsDigit(name, 0))
                return IsDigit(name[0]) ? "フォルダ名の先頭に数字があります。「先頭の数字を除去」の候補を確認してください。" :
                    "フォルダ名の先頭に数字があります。全角などの数字は入力欄で変更してください。";
            return IsDecoration(StringInfo.GetNextTextElement(name)) ?
                "フォルダ名の先頭に記号または空白があります。「前後の記号・空白を除去」の候補を確認してください。" : null;
        }

        public static bool TryConvert(string source, RenameTemplate template, out string candidate)
        {
            candidate = "";
            if (string.IsNullOrEmpty(source)) return false;
            if (template == RenameTemplate.TrimLeadingDigits)
            {
                int start = 0;
                while (start < source.Length && IsDigit(source[start])) start++;
                candidate = source.Substring(start);
                return candidate.Length > 0;
            }
            if (template == RenameTemplate.TrimSymbols)
            {
                // Text elements keep combining marks and surrogate pairs with their base character.
                var elements = new List<string>();
                var iterator = StringInfo.GetTextElementEnumerator(source);
                while (iterator.MoveNext()) elements.Add(iterator.GetTextElement());
                int start = 0, end = elements.Count;
                while (start < end && IsDecoration(elements[start])) start++;
                while (end > start && IsDecoration(elements[end - 1])) end--;
                candidate = string.Concat(elements.Skip(start).Take(end - start));
                return candidate.Length > 0;
            }
            if (source.Any(c => !IsLower(c) && !IsUpper(c) && !IsDigit(c) && c != '_')) return false;

            var words = new List<string>();
            foreach (string part in source.Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int start = 0;
                for (int i = 1; i < part.Length; i++)
                {
                    // fooBar -> foo / Bar; HTTPServer -> HTTP / Server; avatar2D -> avatar2 / D.
                    bool boundary = IsUpper(part[i]) &&
                        (IsLower(part[i - 1]) || IsDigit(part[i - 1]) ||
                         IsUpper(part[i - 1]) && i + 1 < part.Length && IsLower(part[i + 1]));
                    if (!boundary) continue;
                    words.Add(part.Substring(start, i - start).ToLowerInvariant());
                    start = i;
                }
                words.Add(part.Substring(start).ToLowerInvariant());
            }
            if (words.Count == 0) return false;
            switch (template)
            {
                case RenameTemplate.UpperCamel: candidate = string.Concat(words.Select(Title)); break;
                case RenameTemplate.LowerCamel: candidate = words[0] + string.Concat(words.Skip(1).Select(Title)); break;
                case RenameTemplate.UpperSnake: candidate = string.Join("_", words).ToUpperInvariant(); break;
                case RenameTemplate.LowerSnake: candidate = string.Join("_", words); break;
                default: throw new ArgumentOutOfRangeException(nameof(template));
            }
            return true;
        }

        private static string Title(string word) => char.ToUpperInvariant(word[0]) + word.Substring(1);
        private static bool IsLower(char c) => c >= 'a' && c <= 'z';
        private static bool IsUpper(char c) => c >= 'A' && c <= 'Z';
        private static bool IsDigit(char c) => c >= '0' && c <= '9';

        private static bool IsDecoration(string element)
        {
            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(element, 0);
            return char.IsWhiteSpace(element, 0) ||
                category == UnicodeCategory.ConnectorPunctuation || category == UnicodeCategory.DashPunctuation ||
                category == UnicodeCategory.OpenPunctuation || category == UnicodeCategory.ClosePunctuation ||
                category == UnicodeCategory.InitialQuotePunctuation || category == UnicodeCategory.FinalQuotePunctuation ||
                category == UnicodeCategory.OtherPunctuation || category == UnicodeCategory.MathSymbol ||
                category == UnicodeCategory.CurrencySymbol || category == UnicodeCategory.ModifierSymbol ||
                category == UnicodeCategory.OtherSymbol;
        }
    }
}
