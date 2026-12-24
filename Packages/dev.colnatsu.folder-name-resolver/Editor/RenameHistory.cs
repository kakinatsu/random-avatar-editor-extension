using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace FolderNameResolver
{
    internal sealed class RenameHistory
    {
        [Serializable] private sealed class Document { public int version = 1; public Entry[] entries = Array.Empty<Entry>(); }
        [Serializable] internal sealed class Entry { public string before; public string after; }
        [Serializable] private sealed class Pending { public string packageName; public Entry[] entries; }
        private const string PendingKey = "FolderNameResolver.PendingHistory.v1";
        internal static string ProjectPath => Path.Combine(Directory.GetParent(Application.dataPath).FullName,
            "ProjectSettings/FolderNameResolverHistory.json");
        private readonly string path;
        public RenameHistory(string path = null) { this.path = path ?? ProjectPath; }
        internal static void BeginPending(string packageName, IDictionary<string, string> entries)
        {
            SessionState.SetString(PendingKey, JsonUtility.ToJson(new Pending { packageName = packageName,
                entries = entries.Select(x => new Entry { before = x.Key, after = x.Value }).ToArray() }));
        }
        internal static void ClearPending() => SessionState.EraseString(PendingKey);
        // Some Unity versions prettify the name shown in the window, but events use the file name.
        internal static bool IsSamePackage(string shown, string reported) =>
            shown == reported || shown == ObjectNames.NicifyVariableName(reported);
        internal static void CompletePending(string packageName, bool success, string historyPath = null)
        {
            string json = SessionState.GetString(PendingKey, "");
            if (json.Length == 0) return;
            try
            {
                var pending = JsonUtility.FromJson<Pending>(json);
                if (pending == null || !IsSamePackage(pending.packageName, packageName)) return;
                SessionState.EraseString(PendingKey);
                if (success && pending.entries.Length > 0)
                    new RenameHistory(historyPath).Save(pending.entries.ToDictionary(x => x.before, x => x.after, StringComparer.Ordinal));
            }
            catch (Exception ex)
            {
                SessionState.EraseString(PendingKey);
                Debug.LogWarning("[Folder Name Resolver] インポートの履歴を保存できません: " + ex.Message);
            }
        }

        public Dictionary<string, string> Load()
        {
            var entries = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!File.Exists(path)) return entries;
            var document = JsonUtility.FromJson<Document>(File.ReadAllText(path));
            if (document == null || document.version != 1 || document.entries == null)
                throw new InvalidDataException("リネーム履歴の形式を読み込めません: " + path);
            foreach (var entry in document.entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.before) || !ImportPlan.IsRootFolder("Assets/" + entry.before) ||
                    ImportPlan.ValidateName(entry.before, entry.after) != null || entry.before == entry.after || entries.ContainsKey(entry.before))
                    throw new InvalidDataException("リネーム履歴に不正または重複した名前があります: " + path);
                entries.Add(entry.before, entry.after);
            }
            return entries;
        }

        public void Save(IDictionary<string, string> updates)
        {
            var entries = Load(); // Never silently overwrite a damaged history file.
            foreach (var entry in updates)
            {
                if (!ImportPlan.IsRootFolder("Assets/" + entry.Key) || ImportPlan.ValidateName(entry.Key, entry.Value) != null)
                    throw new ArgumentException("履歴に保存できない名前です。");
                if (entry.Key == entry.Value) entries.Remove(entry.Key);
                else entries[entry.Key] = entry.Value;
            }
            Write(entries);
        }

        public void Remove(string name) { var entries = Load(); entries.Remove(name); Write(entries); }
        public void Clear() => Write(new Dictionary<string, string>());
        private void Write(IDictionary<string, string> entries)
        {
            var document = new Document { entries = entries.OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => new Entry { before = x.Key, after = x.Value }).ToArray() };
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonUtility.ToJson(document, true), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }

        public static int Apply(ImportPlan plan, IReadOnlyDictionary<string, string> history, ISet<string> anchoredRoots = null)
        {
            int count = 0;
            foreach (string folder in plan.Folders.OrderBy(x => x, StringComparer.Ordinal))
                if ((anchoredRoots == null || !anchoredRoots.Contains(folder)) &&
                    history.TryGetValue(ImportPlan.Name(folder), out string name) && name != ImportPlan.Name(folder))
                { plan.Rename(folder, name); count++; }
            return count; // One lookup per original root; never follow A -> B -> C in a single import.
        }
    }

    internal sealed class RenameHistoryWindow : EditorWindow
    {
        private Dictionary<string, string> entries;
        private string error;
        private Vector2 scroll;
        private string before = "";
        private string after = "";
        [MenuItem("Tools/Folder Name Resolver/リネーム履歴")]
        public static void Open() => GetWindow<RenameHistoryWindow>("リネーム履歴");
        private void OnEnable() { minSize = new Vector2(600, 420); Reload(); }
        private void OnFocus() => Reload();
        private void Reload()
        {
            try { entries = new RenameHistory().Load(); error = null; }
            catch (Exception ex) { entries = new Dictionary<string, string>(); error = ex.Message; }
        }
        private void OnGUI()
        {
            EditorGUILayout.HelpBox("このプロジェクトで成功したインポートの名前変更を保存します。同じ元名の最上位フォルダに自動適用します。", MessageType.Info);
            EditorGUILayout.LabelField(RenameHistory.ProjectPath, EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.LabelField("履歴の登録（以前の変更を登録する場合）", EditorStyles.boldLabel);
            before = EditorGUILayout.TextField("変更前", before);
            after = EditorGUILayout.TextField("変更後", after);
            string invalid = !ImportPlan.IsRootFolder("Assets/" + before) ? "変更前の名前を入力してください。" : ImportPlan.ValidateName(before, after);
            using (new EditorGUI.DisabledScope(invalid != null || before == after || error != null))
                if (GUILayout.Button(new GUIContent("登録", invalid))) Change(() => new RenameHistory().Save(new Dictionary<string, string> { { before, after } }));
            EditorGUILayout.LabelField("登録・削除は次にパッケージを開いたときに反映します。", EditorStyles.wordWrappedMiniLabel);
            if (error != null) EditorGUILayout.HelpBox(error, MessageType.Error);
            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (var entry in entries.OrderBy(x => x.Key, StringComparer.Ordinal).ToArray())
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(entry.Key + " → " + entry.Value, EditorStyles.wordWrappedLabel);
                    if (GUILayout.Button("削除", GUILayout.Width(60)))
                    { Change(() => new RenameHistory().Remove(entry.Key)); GUIUtility.ExitGUI(); }
                }
            if (entries.Count == 0 && error == null) EditorGUILayout.LabelField("保存された履歴はありません。");
            EditorGUILayout.EndScrollView();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("再読込")) Reload();
                if (GUILayout.Button("履歴を全削除") && EditorUtility.DisplayDialog("リネーム履歴を削除", "このプロジェクトの履歴をすべて削除します。", "削除", "キャンセル"))
                    Change(() => new RenameHistory().Clear());
            }
        }
        private void Change(Action change) { try { change(); Reload(); } catch (Exception ex) { error = ex.Message; } }
    }
}
