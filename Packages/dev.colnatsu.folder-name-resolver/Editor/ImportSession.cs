using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace FolderNameResolver
{
    internal sealed class ImportSession
    {
        public readonly UnityImportBridge Bridge;
        public readonly string PackageName;
        public readonly ImportPlan Plan;
        public ValidationResult Validation { get; private set; }
        public int AutomaticRenames { get; private set; }
        public string HistoryError { get; private set; }
        public bool Cancelled;
        public DestinationResolution Resolution { get; private set; }
        // Unity keeps the original items for cancellation, so only copies are ever modified.
        private readonly List<object> working = new List<object>();
        private readonly HashSet<object> known = new HashSet<object>();
        private HashSet<int> excluded = new HashSet<int>();
        // Existing root folders that the user has agreed to merge into, now or in an earlier import.
        private readonly HashSet<string> acknowledged = new HashSet<string>(StringComparer.Ordinal);
        private bool dirty = true;

        public ImportSession(UnityImportBridge bridge, EditorWindow window)
        {
            Bridge = bridge;
            PackageName = bridge.PackageName(window);
            var items = new List<PlanItem>();
            foreach (object original in bridge.GetItems(window))
            {
                object copy = bridge.Clone(original);
                items.Add(new PlanItem
                {
                    Id = items.Count,
                    ExportedPath = bridge.Read<string>(original, "exportedAssetPath"),
                    OriginalPath = bridge.Read<string>(original, "destinationAssetPath"),
                    Guid = bridge.Read<string>(original, "guid"),
                    IsFolder = bridge.Read<bool>(original, "isFolder"),
                    AssetChanged = bridge.Read<bool>(original, "assetChanged"),
                    ProjectAsset = bridge.Read<bool>(original, "projectAsset"),
                    Enabled = bridge.Read<int>(original, "enabledStatus")
                });
                working.Add(copy);
                known.Add(copy);
            }
            Resolution = DestinationResolver.Resolve(items, ProjectValidation.ExistingPath);
            Plan = new ImportPlan(items);
            try { AutomaticRenames = RenameHistory.Apply(Plan, new RenameHistory().Load(), Resolution.AnchoredRoots); }
            catch (Exception ex) { HistoryError = "履歴を自動適用できません: " + ex.Message; Plan.Reset(); }
            // Names from the history were chosen by the user before.
            foreach (string folder in Plan.Renames.Keys) if (Exists(Plan.Destination(folder, true))) Acknowledge(Plan.Destination(folder, true));
        }

        // True when closing the window would lose something that Unity alone cannot restore.
        public bool Modified => Plan.Renames.Count > 0 || Resolution.AdjustedItems > 0 || excluded.Count > 0;
        public bool ShowsAssets(EditorWindow window) => Bridge.GetItems(window).Cast<object>().All(known.Contains);
        // Unity reuses one window for every package and for the ProjectSettings step.
        public bool Matches(EditorWindow window) => Bridge.PackageName(window) == PackageName &&
            (ShowsAssets(window) || Bridge.IsSettingsOnly(Bridge.GetItems(window)));
        public bool IsPackage(string name) => RenameHistory.IsSamePackage(PackageName, name);

        public static bool Exists(string path) => !string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets));
        public void Acknowledge(string root) => acknowledged.Add(root);
        // Renamed roots that join an existing folder without the user's consent so far. Subfolders follow their root.
        public string[] UnseenMerges
        {
            get
            {
                var renamed = new HashSet<string>(Plan.Renames.Keys.Select(x => Plan.Destination(x, true)), StringComparer.Ordinal);
                return Validation.Merges.Select(x => ImportPlan.RootFolder(x.Path, true)).Distinct(StringComparer.Ordinal)
                    .Where(x => renamed.Contains(x) && !acknowledged.Contains(x)).ToArray();
            }
        }

        public Dictionary<string, string> CaptureHistory()
        {
            SyncSelection();
            var history = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var group in Plan.Items.Where(x => x.Selected).GroupBy(x => ImportPlan.RootFolder(x.ExportedPath, x.IsFolder)))
            {
                if (group.Key == null) continue;
                string[] targets = group.Select(x => ImportPlan.RootFolder(Plan.Destination(x.OriginalPath, x.IsFolder), x.IsFolder))
                    .Distinct(StringComparer.Ordinal).ToArray();
                if (targets.Length == 1 && targets[0] != null) history[ImportPlan.Name(group.Key)] = ImportPlan.Name(targets[0]);
            }
            return history;
        }

        public void SyncSelection()
        {
            foreach (var item in Plan.Items)
            {
                // Folders left out of the tree cannot be toggled. Validation reaches them through their children.
                int status = excluded.Contains(item.Id) ? 0 : Bridge.Read<int>(working[item.Id], "enabledStatus");
                if (item.Enabled != status) { item.Enabled = status; dirty = true; }
            }
        }

        public void Apply(EditorWindow window)
        {
            SyncSelection();
            foreach (var item in Plan.Items)
            {
                object copy = working[item.Id];
                string target = Plan.Destination(item.OriginalPath, item.IsFolder);
                Bridge.Write(copy, "destinationAssetPath", target);
                if (!ImportPlan.IsAssetPath(target)) continue;
                string guidAtTarget = AssetDatabase.AssetPathToGUID(target, AssetPathToGUIDOptions.OnlyExistingAssets);
                Bridge.Write(copy, "existingAssetPath", ProjectValidation.ExistingPath(item.Guid) ?? "");
                Bridge.Write(copy, "exists", !string.IsNullOrEmpty(guidAtTarget));
                Bridge.Write(copy, "pathConflict", !string.IsNullOrEmpty(guidAtTarget) && !guidAtTarget.Equals(item.Guid, StringComparison.OrdinalIgnoreCase));
            }
            excluded = FindKeptFolders();
            ShowItems(window);
            dirty = true;
            Validate();
        }

        // Leave out package folders whose place is taken by an existing folder, so that its GUID and meta survive.
        // Selection is ignored on purpose: the tree would otherwise be rebuilt on every toggle.
        private HashSet<int> FindKeptFolders()
        {
            var result = new HashSet<int>();
            foreach (var item in Plan.Items.Where(x => x.IsFolder && ImportPlan.IsAssetPath(x.OriginalPath)))
            {
                string guid = AssetDatabase.AssetPathToGUID(Plan.Destination(item.OriginalPath, true), AssetPathToGUIDOptions.OnlyExistingAssets);
                if (!string.IsNullOrEmpty(guid) && !guid.Equals(item.Guid, StringComparison.OrdinalIgnoreCase)) result.Add(item.Id);
            }
            return result;
        }

        private void ShowItems(EditorWindow window) => Bridge.SetItems(window,
            Bridge.MakeArray(Plan.Items.Where(x => !excluded.Contains(x.Id)).Select(x => working[x.Id]).ToList()));

        public ValidationResult Validate()
        {
            SyncSelection();
            if (dirty || Validation == null)
            {
                Validation = ProjectValidation.Validate(Plan);
                Validation.Issues.AddRange(Resolution.Issues);
                dirty = false;
            }
            return Validation;
        }

        // The project changed behind the window: refresh the icons and the folders to leave out.
        public void Refresh(EditorWindow window)
        {
            if (ShowsAssets(window) && !FindKeptFolders().SetEquals(excluded)) Apply(window);
            else dirty = true;
        }
        // In the ProjectSettings step the asset list is already fixed. Going back rebuilds it.
        public bool KeepsEveryExistingFolder => Validation.PreservedFolderItems.IsSubsetOf(excluded);
    }
}
