using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace FolderNameResolver
{
    internal sealed class FolderMerge
    {
        public string Path;
        public string IncomingGuid;
        public string ExistingGuid;
    }

    internal sealed class ValidationResult
    {
        public readonly List<PlanIssue> Issues = new List<PlanIssue>();
        public readonly List<string> Updates = new List<string>();
        public readonly List<FolderMerge> Merges = new List<FolderMerge>();
        public readonly HashSet<int> PreservedFolderItems = new HashSet<int>();
        public bool Valid => Issues.All(x => !x.IsError);
    }

    internal static class ProjectValidation
    {
        public static string ExistingPath(string guid)
        {
            // GUIDToAssetPath also returns recently deleted assets in this editor version.
            string path = AssetDatabase.GUIDToAssetPath(guid);
            return !string.IsNullOrEmpty(path) && string.Equals(AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets), guid, StringComparison.OrdinalIgnoreCase) ? path : "";
        }

        public static ValidationResult Validate(ImportPlan plan)
        {
            var result = new ValidationResult();
            result.Issues.AddRange(plan.ValidateStructure());
            var filesystem = new Dictionary<string, string>(StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            string project = Directory.GetParent(Application.dataPath).FullName;
            string assets = Path.GetFullPath(Application.dataPath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var realFolders = plan.Items.Where(x => x.IsFolder).GroupBy(x => x.OriginalPath).ToDictionary(x => x.Key, x => x.First());
            foreach (var item in plan.Items.Where(x => x.Selected))
            {
                string target = plan.Destination(item.OriginalPath, item.IsFolder);
                if (!ImportPlan.IsAssetPath(target))
                {
                    // ProjectSettings stays on Unity's original path; it is never renamed.
                    if (!target.StartsWith("ProjectSettings/", StringComparison.Ordinal))
                        result.Issues.Add(new PlanIssue(target, "Assets / ProjectSettings 外の項目は変更インポートに含められません。"));
                    continue;
                }
                try
                {
                    string full = Path.GetFullPath(Path.Combine(project, target));
                    if (!full.StartsWith(assets, StringComparison.OrdinalIgnoreCase)) throw new IOException("Assets 配下に収まりません。");
                    string existingGuidPath = ExistingPath(item.Guid);
                    if (!string.IsNullOrEmpty(existingGuidPath) && existingGuidPath != target)
                        result.Issues.Add(new PlanIssue(target, "同じ GUID が別の場所に存在します: " + existingGuidPath));
                    ValidateEntry(target, item, result, filesystem, project);
                    for (string original = ImportPlan.Parent(item.OriginalPath); ImportPlan.IsAssetPath(original); original = ImportPlan.Parent(original))
                    {
                        string folder = plan.Destination(original, true);
                        if (!visited.Add(folder)) continue;
                        realFolders.TryGetValue(original, out PlanItem real);
                        if (real != null)
                        {
                            string existing = ExistingPath(real.Guid);
                            if (!string.IsNullOrEmpty(existing) && existing != folder)
                                result.Issues.Add(new PlanIssue(folder, "親フォルダの GUID が別の場所に存在します: " + existing));
                        }
                        ValidateEntry(folder, real, result, filesystem, project, true,
                            real == null && ImportPlan.IsRootFolder(original) && folder != original);
                    }
                    for (string cursor = full; cursor != null && cursor.StartsWith(Application.dataPath, StringComparison.OrdinalIgnoreCase); cursor = Path.GetDirectoryName(cursor))
                        if ((File.Exists(cursor) || Directory.Exists(cursor)) && (File.GetAttributes(cursor) & FileAttributes.ReparsePoint) != 0)
                            throw new IOException("リンクまたはジャンクションを経由する配置は使用できません。");
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
                {
                    result.Issues.Add(new PlanIssue(target, ex.Message));
                }
            }
            return result;
        }

        private static void ValidateEntry(string target, PlanItem item, ValidationResult result, Dictionary<string, string> filesystem, string project, bool folder = false, bool virtualMerge = false)
        {
            folder |= item != null && item.IsFolder;
            string full = Path.Combine(project, target);
            string parent = Path.GetDirectoryName(full);
            if (Directory.Exists(parent))
            {
                if (!filesystem.ContainsKey(parent))
                {
                    // Cache listings once per directory, also detecting canonical-equivalent names.
                    foreach (string entry in Directory.EnumerateFileSystemEntries(parent))
                    {
                        string key = parent + "|" + ImportPlan.Key(Path.GetFileName(entry));
                        filesystem[key] = Path.GetFileName(entry);
                    }
                    filesystem[parent] = "";
                }
                if (filesystem.TryGetValue(parent + "|" + ImportPlan.Key(Path.GetFileName(full)), out string actual) && actual != Path.GetFileName(full))
                    result.Issues.Add(new PlanIssue(target, "大文字・小文字または Unicode 正規化が異なる既存名と競合します: " + actual));
            }
            bool fileExists = File.Exists(full);
            bool directoryExists = Directory.Exists(full);
            bool metaExists = File.Exists(full + ".meta");
            if (fileExists && folder || directoryExists && !folder)
            {
                result.Issues.Add(new PlanIssue(target, "ファイルとフォルダの種別が競合します。"));
                return;
            }
            if (!fileExists && !directoryExists)
            {
                if (metaExists) result.Issues.Add(new PlanIssue(target, "アセットのない meta ファイルが存在します。"));
                return;
            }
            if (!metaExists)
            {
                result.Issues.Add(new PlanIssue(target, "既存アセットの meta がありません。"));
                return;
            }
            string text = File.ReadAllText(full + ".meta");
            Match match = Regex.Match(text, @"(?m)^guid:\s*([a-fA-F0-9]{32})\s*$");
            string actualGuid = match.Success ? match.Groups[1].Value : "";
            if (!ImportPlan.IsGuid(actualGuid) || !string.Equals(AssetDatabase.AssetPathToGUID(target, AssetPathToGUIDOptions.OnlyExistingAssets), actualGuid, StringComparison.OrdinalIgnoreCase))
            {
                result.Issues.Add(new PlanIssue(target, "meta と AssetDatabase の GUID が一致しません。"));
                return;
            }
            if (item == null)
            {
                if (virtualMerge && !result.Merges.Any(x => x.Path == target))
                    result.Merges.Add(new FolderMerge { Path = target, IncomingGuid = "", ExistingGuid = actualGuid });
                return;
            }
            if (!string.Equals(actualGuid, item.Guid, StringComparison.OrdinalIgnoreCase))
            {
                if (folder && string.IsNullOrEmpty(ExistingPath(item.Guid)))
                {
                    result.PreservedFolderItems.Add(item.Id);
                    if (!result.Merges.Any(x => x.Path == target && x.IncomingGuid == item.Guid))
                        result.Merges.Add(new FolderMerge { Path = target, IncomingGuid = item.Guid, ExistingGuid = actualGuid });
                }
                else result.Issues.Add(new PlanIssue(target, "異なる GUID の既存アセットがあります。ファイル上書きや既存 GUID の移動は許可しません。"));
            }
            else if (!folder && item.Selected && !result.Updates.Contains(target)) result.Updates.Add(target);
        }
    }
}
