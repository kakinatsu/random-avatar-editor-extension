using System;
using System.Collections.Generic;
using System.Linq;

namespace FolderNameResolver
{
    internal sealed class DestinationResolution
    {
        public int AdjustedItems;
        public readonly HashSet<string> AnchoredRoots = new HashSet<string>(StringComparer.Ordinal);
        public readonly List<PlanIssue> Issues = new List<PlanIssue>();
    }

    internal static class DestinationResolver
    {
        public static DestinationResolution Resolve(IEnumerable<PlanItem> items, Func<string, string> existingPath)
        {
            var result = new DestinationResolution();
            foreach (var group in items.GroupBy(x => ImportPlan.RootFolder(x.ExportedPath, x.IsFolder)))
            {
                if (group.Key == null) continue;
                var existing = group.Select(x => new { Item = x, Path = existingPath(x.Guid) })
                    .Where(x => !string.IsNullOrEmpty(x.Path)).ToArray();
                var paths = existing.ToDictionary(x => x.Item, x => x.Path);
                if (existing.Any(x => x.Item.IsFolder && ImportPlan.IsRootFolder(x.Item.ExportedPath) && !ImportPlan.IsRootFolder(x.Path)))
                {
                    result.Issues.Add(new PlanIssue(group.Key, "元の最上位フォルダの GUID が Assets 直下以外に存在します。自動で取り込み先を決められません。"));
                    continue;
                }
                string[] roots = existing.Select(x => ImportPlan.RootFolder(x.Path, x.Item.IsFolder)).Distinct(StringComparer.Ordinal).ToArray();
                if (roots.Length == 0) continue;
                if (roots.Length > 1 || roots[0] == null)
                {
                    result.Issues.Add(new PlanIssue(group.Key, "同じ元フォルダの GUID が複数の最上位フォルダまたは Assets 外に存在します。自動で移動・統合できません。"));
                    continue;
                }
                string root = roots[0];
                result.AnchoredRoots.Add(root);
                foreach (var item in group)
                {
                    string priorRoot = ImportPlan.RootFolder(item.OriginalPath, item.IsFolder);
                    if (priorRoot == null) continue;
                    paths.TryGetValue(item, out string current);
                    string target = current ?? root + item.OriginalPath.Substring(priorRoot.Length);
                    if (item.OriginalPath != target) { item.OriginalPath = target; result.AdjustedItems++; }
                }
            }
            return result;
        }
    }
}
