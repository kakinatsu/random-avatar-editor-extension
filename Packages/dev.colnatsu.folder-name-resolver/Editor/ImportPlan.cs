using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace FolderNameResolver
{
    internal sealed class PlanItem
    {
        public int Id;
        public string ExportedPath;
        public string OriginalPath;
        public string Guid;
        public bool IsFolder;
        public bool AssetChanged;
        public bool ProjectAsset;
        public int Enabled;

        public bool Selected => Enabled > 0 && !ProjectAsset && (IsFolder || AssetChanged);
    }

    internal sealed class PlanIssue
    {
        public readonly string Path;
        public readonly string Message;
        public readonly bool IsError;
        public PlanIssue(string path, string message, bool error = true)
        {
            Path = path;
            Message = message;
            IsError = error;
        }
        public override string ToString() => Path + ": " + Message;
    }

    internal sealed class ImportPlan
    {
        public readonly List<PlanItem> Items;
        // Original full paths identify nodes, independently of their current display names.
        public readonly Dictionary<string, string> Renames = new Dictionary<string, string>(StringComparer.Ordinal);
        public readonly HashSet<string> Folders = new HashSet<string>(StringComparer.Ordinal);
        public int Revision { get; private set; }

        public ImportPlan(IEnumerable<PlanItem> items)
        {
            Items = items.ToList();
            foreach (var item in Items.Where(x => IsAssetPath(x.OriginalPath)))
            {
                string folder = item.IsFolder ? item.OriginalPath : Parent(item.OriginalPath);
                while (IsAssetPath(folder))
                {
                    if (IsRootFolder(folder)) Folders.Add(folder);
                    folder = Parent(folder);
                }
            }
        }

        public static bool IsAssetPath(string path) => path != null && path.StartsWith("Assets/", StringComparison.Ordinal);
        public static bool IsRootFolder(string path) => IsAssetPath(path) && path.Length > 7 && path.IndexOf('/', 7) < 0;
        public static string RootFolder(string path, bool isFolder)
        {
            if (!IsAssetPath(path)) return null;
            int slash = path.IndexOf('/', 7);
            return slash < 0 ? isFolder ? path : null : path.Substring(0, slash);
        }
        public static string Parent(string path)
        {
            int slash = path.LastIndexOf('/');
            return slash < 0 ? "" : path.Substring(0, slash);
        }
        public static string Name(string path) => path.Substring(path.LastIndexOf('/') + 1);
        public static string Key(string path) => path.Normalize(NormalizationForm.FormC).ToUpperInvariant();

        public string Destination(string original, bool isFolder)
        {
            if (!IsAssetPath(original)) return original;
            string[] parts = original.Split('/');
            if ((isFolder || parts.Length > 2) && Renames.TryGetValue("Assets/" + parts[1], out string rename)) parts[1] = rename;
            return string.Join("/", parts);
        }

        public void Rename(string folder, string name)
        {
            if (!IsRootFolder(folder) || !Folders.Contains(folder)) throw new ArgumentException("Assets 直下の最上位フォルダを選択してください。");
            string error = ValidateName(Name(folder), name);
            if (error != null) throw new ArgumentException(error);
            if (name == Name(folder)) Renames.Remove(folder);
            else Renames[folder] = name;
            Revision++;
        }

        public void Remove(string folder) { Renames.Remove(folder); Revision++; }
        public void Reset() { Renames.Clear(); Revision++; }

        public static string ValidateName(string originalName, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "フォルダ名を入力してください。";
            if (name != name.Trim() || name.EndsWith(".", StringComparison.Ordinal)) return "先頭・末尾の空白と末尾の . は使えません。";
            if (name == "." || name == ".." || name.Any(c => char.IsControl(c) || "<>:\"/\\|?*".IndexOf(c) >= 0))
                return "フォルダ名には階層区切りや < > : \" / \\ | ? *、制御文字を使えません。";
            if (name.StartsWith(".", StringComparison.Ordinal) || name.EndsWith("~", StringComparison.Ordinal) || name.Equals("cvs", StringComparison.OrdinalIgnoreCase))
                return "Unity が無視するフォルダ名は使えません。";
            string stem = name.Split('.')[0].ToUpperInvariant();
            if (stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL" ||
                (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && stem[3] >= '1' && stem[3] <= '9'))
                return "Windows の予約名は使えません。";
            if (originalName != name && originalName.Normalize(NormalizationForm.FormC) == name.Normalize(NormalizationForm.FormC))
                return "Unicode 正規化だけの変更には対応していません。";
            if (originalName != name && (IsSpecial(originalName) || IsSpecial(name))) return "Unity の特殊フォルダの意味を変更する名前変更はできません。";
            return null;
        }

        private static bool IsSpecial(string name)
        {
            return new[] { "Editor", "Resources", "StreamingAssets", "Editor Default Resources", "Gizmos", "Standard Assets" }
                .Contains(name, StringComparer.OrdinalIgnoreCase) || name.EndsWith(".androidlib", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".androidpack", StringComparison.OrdinalIgnoreCase);
        }

        public List<PlanIssue> ValidateStructure()
        {
            var issues = new List<PlanIssue>();
            var guids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in Items)
            {
                if (IsAssetPath(item.OriginalPath) && (!IsGuid(item.Guid) || !guids.Add(item.Guid)))
                    issues.Add(new PlanIssue(item.OriginalPath, "パッケージの GUID が不正または重複しています。"));
                if (!item.Selected || !IsAssetPath(item.OriginalPath)) continue;
                string path = Destination(item.OriginalPath, item.IsFolder);
                string[] parts = path.Split('/');
                if (parts.Skip(1).Any(x => string.IsNullOrEmpty(x) || x == "." || x == ".." || x.Any(c => char.IsControl(c) || "<>:\"\\|?*".IndexOf(c) >= 0)))
                    issues.Add(new PlanIssue(path, "インポート先のパスが不正です。"));
                if (parts.Any(x => x.Length > 255)) issues.Add(new PlanIssue(path, "パスの要素が 255 文字を超えています。"));
                if (path.Contains("/Resources/") && path != item.OriginalPath)
                    issues.Add(new PlanIssue(path, "文字列で指定されたロード先は自動更新されません。", false));
            }
            var occupied = new Dictionary<string, string>(StringComparer.Ordinal);
            var occupiedKinds = new Dictionary<string, bool>(StringComparer.Ordinal);
            var itemTargets = new HashSet<string>(StringComparer.Ordinal);
            var checkedFolderNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in Items.Where(x => x.Selected && IsAssetPath(x.OriginalPath)))
            {
                string itemTarget = Destination(item.OriginalPath, item.IsFolder);
                if (!itemTargets.Add(Key(itemTarget))) issues.Add(new PlanIssue(itemTarget, "複数のパッケージ項目が同じ変更先になります。"));
                string original = item.OriginalPath;
                while (IsAssetPath(original))
                {
                    bool folder = original != item.OriginalPath || item.IsFolder;
                    string target = Destination(original, folder);
                    if (folder && Parent(original) == "Assets" && checkedFolderNames.Add(target))
                    {
                        string warning = RenameTemplates.LeadingNameWarning(Name(target));
                        if (warning != null) issues.Add(new PlanIssue(target, warning, false));
                    }
                    string key = Key(target);
                    if (occupied.TryGetValue(key, out string other) && (other != original || occupiedKinds[key] != folder))
                        issues.Add(new PlanIssue(target, "複数の元フォルダまたは項目が同じ変更先になります。"));
                    else { occupied[key] = original; occupiedKinds[key] = folder; }
                    original = Parent(original);
                }
            }
            return issues.GroupBy(x => x.IsError + "|" + x.ToString()).Select(x => x.First()).ToList();
        }

        public static bool IsGuid(string guid) => guid != null && guid.Length == 32 && guid.All(Uri.IsHexDigit) && guid.Any(c => c != '0');
    }
}
