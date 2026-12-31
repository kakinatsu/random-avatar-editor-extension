using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[assembly: InternalsVisibleTo("ForKomadoTools.AvatarScale.Tests.Editor")]

namespace ForKomadoTools.AvatarScale.Editor
{
    /// <summary>
    /// 0.22.0-alpha.1以前でPrefabに保存した設定を、読み込める状態に戻す。
    /// Prefabには、スクリプトへの参照（m_Script）だけが空で保存され、設定した値は残っている。
    /// </summary>
    [InitializeOnLoad]
    internal static class ForKomadoPrefabRecovery
    {
        internal const string BackupFolder = "ForKomadoPrefabBackup";
        private const string Title = "Prefabに保存した設定を戻す";

        internal sealed class Kind
        {
            public string Label;
            public string Effect;
            public Type Type;
            public string Guid;
            public string[] Fields;
        }

        internal static readonly Kind Material = new()
        {
            Label = "影・輪郭線の設定",
            Effect = "アップロードしても、体に合わせた影と輪郭線が、衣装に反映されません。",
            Type = typeof(ForKomadoMaterialMatchSettings),
            Guid = "a9f29605da7b4605a01b4c9a537d5e3b",
            Fields = new[] { "bodyRenderer", "sourceMaterialIndex", "copyShadow", "copyOutline", "targetMaterials" }
        };

        internal static readonly Kind Menu = new()
        {
            Label = "お着替えメニューの管理情報",
            Effect = "メニューは使えますが、このツールから更新や削除ができません。",
            Type = typeof(ForKomadoOutfitMenuMarker),
            Guid = "fa804bb1f4a14b76b6f27c6d28e92c38",
            Fields = new[] { "outfitRoot", "avatarRoot", "iconAssetFolder", "generatedTargets", "generatedCreators" }
        };

        internal sealed class Item
        {
            public string Path;
            public long FileId;
            public Kind Kind;
            // 設定し直したものが別にある。戻すと2つになるので、戻さない
            public bool Replaced;
            // 似ているが、このツールの設定だと確かめられない。知らせるだけで、書き換えない
            public bool Uncertain;
            public bool CanRestore => !Replaced && !Uncertain;
        }

        // どのバイトも変えずに書き戻すため、1バイトを1文字として読む。探す文字列はASCIIだけ
        private static readonly Encoding Bytes = Encoding.GetEncoding(28591);
        private static readonly Regex Document = new(@"^--- !u!114 &(-?\d+)[^\n]*\n(?:(?!--- )[^\n]*(?:\n|\z))*", RegexOptions.Multiline);
        private static readonly Regex EmptyScript = new(@"^  m_Script: \{fileID: 0\}", RegexOptions.Multiline);

        private static readonly Dictionary<int, List<Item>> Cache = new();

        static ForKomadoPrefabRecovery()
        {
            // Missing Scriptの表示は変えられないので、それが付いたオブジェクトのInspectorの上部に出す
            UnityEditor.Editor.finishedDefaultHeaderGUI += editor =>
            {
                if (editor.targets.Length != 1) return;
                if (editor.target is GameObject gameObject && !EditorUtility.IsPersistent(gameObject)) DrawNotice(gameObject);
                // Missing ScriptのあるPrefabをProjectウィンドウで選ぶと、GameObjectではなくインポーターが表示される
                else if (editor.target is AssetImporter importer && importer.assetPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                    DrawNotice(AssetDatabase.LoadAssetAtPath<GameObject>(importer.assetPath));
            };
            // 更新履歴を読んでいない人も気づけるように、更新した直後と、シーンを開いたときに知らせる
            EditorApplication.delayCall += OfferForOpenScenes;
            EditorSceneManager.sceneOpened += (_, _) => EditorApplication.delayCall += OfferForOpenScenes;
            EditorApplication.hierarchyChanged += Cache.Clear;
            EditorApplication.projectChanged += Cache.Clear;
        }

        private static void OfferForOpenScenes()
        {
            if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode) return;
            List<Item> items = FindInOpenScenes().Where(item => item.CanRestore).ToList();
            // 「あとで」を選んだPrefabは、Unityを開き直すまで聞かない
            string key = $"{nameof(ForKomadoPrefabRecovery)}:{string.Join("|", items.Select(item => $"{item.Path}:{item.FileId}"))}";
            if (items.Count == 0 || SessionState.GetBool(key, false)) return;
            SessionState.SetBool(key, true);
            ConfirmAndRestore(items);
        }

        internal static List<Item> FindInOpenScenes() =>
            Enumerable.Range(0, SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt)
                .Where(scene => scene.isLoaded)
                .SelectMany(scene => scene.GetRootGameObjects())
                .SelectMany(Find)
                .GroupBy(item => (item.Path, item.FileId, item.Kind))
                // 同じPrefabを使うアバターのどれかで設定し直してあれば、戻さない
                .Select(group => group.FirstOrDefault(item => item.Replaced) ?? group.First())
                .ToList();

        internal static void DrawNotice(GameObject gameObject)
        {
            if (gameObject == null || EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (!Cache.TryGetValue(gameObject.GetInstanceID(), out List<Item> items))
            {
                // LayoutとRepaintで表示の数を変えないため、調べるのはLayoutのときだけ
                if (Event.current.type != EventType.Layout) return;
                Cache[gameObject.GetInstanceID()] = items = Find(gameObject);
            }

            List<Item> restorable = items.Where(item => item.CanRestore).ToList();
            if (restorable.Count > 0)
            {
                EditorGUILayout.HelpBox(
                    "for こまど お着替えアシスト: 前のバージョンの不具合で、Prefabに保存した設定を読み込めなくなっています。\n" +
                    $"{Effects(restorable)}\n" +
                    "設定した値は残っているので、下のボタンで元に戻せます。",
                    MessageType.Warning);
                if (GUILayout.Button("Prefabの設定を元に戻す…"))
                {
                    ConfirmAndRestore(restorable);
                    GUIUtility.ExitGUI();
                }
            }

            List<Item> replaced = items.Where(item => item.Replaced).ToList();
            if (replaced.Count > 0)
            {
                string cleanup = replaced.Any(item => item.Kind == Menu)
                    ? "古いお着替えメニューは残っています。メニューが2つ並ぶので、使わないほうをオブジェクトごと削除してください。"
                    : "このまま使えます。";
                EditorGUILayout.HelpBox(
                    "for こまど お着替えアシスト: 前のバージョンの不具合で読み込めなくなった設定が、Prefabに残っています。\n" +
                    $"対象: {Labels(replaced)}\n" +
                    $"設定し直したものが別にあります。{cleanup}\n" +
                    "古いほうの値を使いたいときは、新しいほうを削除すると、元に戻すボタンが出ます。",
                    MessageType.Info);
            }

            List<Item> uncertain = items.Where(item => item.Uncertain).ToList();
            if (uncertain.Count > 0)
            {
                EditorGUILayout.HelpBox(
                    "for こまど お着替えアシスト: このツールの設定が、読み込めなくなっている可能性があります。\n" +
                    $"対象: {Labels(uncertain)}\n" +
                    "このツールのものだと確かめられないため、自動では戻せません。使っていた場合は、Missing Scriptを削除して、設定し直してください。",
                    MessageType.Info);
            }
        }

        private static string Labels(IEnumerable<Item> items) =>
            string.Join("、", items.Select(item => item.Kind.Label).Distinct());

        private static string Effects(IEnumerable<Item> items) =>
            string.Join("\n", items.Select(item => item.Kind).Distinct().Select(kind => $"・{kind.Label}: {kind.Effect}"));

        private static void ConfirmAndRestore(List<Item> items)
        {
            string list = string.Join("\n", items
                .GroupBy(item => item.Path)
                .Select(file => file.Key));
            if (!EditorUtility.DisplayDialog(
                    Title,
                    "「for こまど お着替えアシスト」で付けた設定が、前のバージョンの不具合で読み込めなくなっています。\n" +
                    $"{Effects(items)}\n\n" +
                    "設定した値は残っています。「元に戻す」を押すと、次のPrefabを書き換えて、元の値のまま使えるようにします。\n" +
                    $"{list}\n\n" +
                    "Prefabのほかの内容は変わりません。Undoでは戻せないので、書き換える前のPrefabを、プロジェクトの" +
                    $"「{BackupFolder}」フォルダに残します。\n\n" +
                    "あとで戻すときは、アバターか衣装を選ぶと、Inspectorの上部にボタンが出ます。",
                    "元に戻す",
                    "あとで")) return;

            try
            {
                string backup = Restore(items);
                EditorUtility.DisplayDialog(Title, $"設定を元に戻しました。\n\n書き換える前のPrefab:\n{backup}", "OK");
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorUtility.DisplayDialog(Title, $"設定を戻せませんでした。\n\n{exception.Message}", "OK");
            }
        }

        /// <summary>選んだオブジェクトか、その下に、読み込めない設定があるPrefabを調べる。</summary>
        internal static List<Item> Find(GameObject selected)
        {
            var items = new List<Item>();
            var objects = new Dictionary<string, List<(long id, GameObject gameObject)>>();
            bool hasNamedMenu = false;
            foreach (Transform transform in selected.GetComponentsInChildren<Transform>(true))
            {
                GameObject current = transform.gameObject;
                if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(current) == 0) continue;
                hasNamedMenu |= current.name == ForKomadoOutfitMenuUtility.MenuRootObjectName;

                PrefabStage stage = PrefabStageUtility.GetPrefabStage(current);
                if (stage != null) Add(stage.assetPath, 0, current);
                // Prefab VariantやPrefabの中のPrefabでは、どの段のPrefabに保存したかわからないので、元まで順に調べる
                for (GameObject source = current; source != null; source = PrefabUtility.GetCorrespondingObjectFromSource(source))
                {
                    if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string _, out long id))
                        Add(AssetDatabase.GetAssetPath(source), id, current);
                }
            }

            foreach (KeyValuePair<string, List<(long id, GameObject gameObject)>> file in objects)
            {
                string text = ReadPrefab(file.Key);
                if (text == null) continue;
                foreach ((Match document, Kind kind) in BrokenDocuments(text, 2))
                {
                    if (!HasAllFields(document.Value, kind))
                    {
                        items.Add(new Item { Path = file.Key, Kind = kind, Uncertain = true });
                        continue;
                    }

                    long owner = OwnerId(document.Value);
                    items.Add(new Item
                    {
                        Path = file.Key,
                        FileId = long.Parse(document.Groups[1].Value),
                        Kind = kind,
                        Replaced = IsReplacedInFile(text, document.Value, kind) ||
                                   file.Value.Any(entry => entry.id == owner && IsReplaced(entry.gameObject, kind))
                    });
                }
            }

            // ファイルの中身を調べられないときも、このツールが付けた名前なら知らせる
            if (hasNamedMenu && items.All(item => item.Kind != Menu)) items.Add(new Item { Kind = Menu, Uncertain = true });
            return items;

            void Add(string path, long id, GameObject gameObject)
            {
                // Packagesの中や、FBXなどは書き換えない
                if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal) ||
                    !path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) return;
                if (!objects.TryGetValue(path, out List<(long, GameObject)> list)) objects[path] = list = new List<(long, GameObject)>();
                list.Add((id, gameObject));
            }
        }

        private static bool IsReplaced(GameObject gameObject, Kind kind)
        {
            if (kind == Material) return gameObject.GetComponent<ForKomadoMaterialMatchSettings>() != null;
            Transform outfit = gameObject.transform.parent;
            return outfit != null && ForKomadoOutfitMenuUtility.FindGeneratedMarker(outfit.gameObject) != null;
        }

        // 設定し直したものが、同じPrefabの中に保存されているか
        private static bool IsReplacedInFile(string text, string broken, Kind kind)
        {
            string key = kind == Material ? "m_GameObject" : "outfitRoot";
            string value = Reference(broken, key);
            return value != "0" && Document.Matches(text).Cast<Match>().Any(document =>
                document.Value.Contains($"guid: {kind.Guid},") && Reference(document.Value, key) == value);
        }

        private static string Reference(string document, string key)
        {
            Match match = Regex.Match(document, $@"^  {key}: \{{fileID: (-?\d+)", RegexOptions.Multiline);
            return match.Success ? match.Groups[1].Value : "0";
        }

        private static long OwnerId(string document) => long.Parse(Reference(document, "m_GameObject"));

        private static IEnumerable<(Match document, Kind kind)> BrokenDocuments(string text, int minimumFields = 5)
        {
            foreach (Match document in Document.Matches(text))
            {
                if (!EmptyScript.IsMatch(document.Value)) continue;
                // ほかのツールのMissing Scriptを書き換えないよう、既定では、保存された項目がすべて揃うものだけを返す
                Kind kind = CountFields(document.Value, Material) >= CountFields(document.Value, Menu) ? Material : Menu;
                if (CountFields(document.Value, kind) >= minimumFields) yield return (document, kind);
            }
        }

        private static bool HasAllFields(string document, Kind kind) => CountFields(document, kind) == kind.Fields.Length;

        private static int CountFields(string document, Kind kind) =>
            kind.Fields.Count(field => Regex.IsMatch(document, $"^  {field}:", RegexOptions.Multiline));

        // テキスト形式でないPrefabは、値を安全に読み書きできないので扱わない
        private static string ReadPrefab(string path)
        {
            if (!File.Exists(path)) return null;
            string text = Bytes.GetString(File.ReadAllBytes(path));
            return text.StartsWith("%YAML", StringComparison.Ordinal) ? text : null;
        }

        /// <summary>Prefabを書き換えて設定を戻し、控えを置いたフォルダを返す。1つでも書き込めなければ、どのPrefabも変えない。</summary>
        internal static string Restore(IReadOnlyCollection<Item> items)
        {
            var files = new List<(string path, byte[] original, byte[] repaired, List<Item> items)>();
            foreach (IGrouping<string, Item> file in items.GroupBy(item => item.Path))
            {
                PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
                if (stage != null && stage.assetPath == file.Key && stage.scene.isDirty ||
                    AssetDatabase.LoadAllAssetsAtPath(file.Key).Any(asset => asset != null && EditorUtility.IsDirty(asset)))
                    throw new InvalidOperationException(
                        $"保存していない変更があるため、Prefabを書き換えませんでした。保存するか取り消してから、もう一度実行してください。\n{file.Key}");

                string text = ReadPrefab(file.Key) ??
                              throw new InvalidOperationException($"Prefabを読み込めません。\n{file.Key}");
                byte[] original = Bytes.GetBytes(text);
                Dictionary<long, (Match document, Kind kind)> broken = BrokenDocuments(text)
                    .ToDictionary(entry => long.Parse(entry.document.Groups[1].Value));
                // 後ろから書き換えて、前の位置をずらさない
                foreach (Item item in file.OrderByDescending(item => broken.TryGetValue(item.FileId, out var entry) ? entry.document.Index : -1))
                {
                    if (!broken.TryGetValue(item.FileId, out (Match document, Kind kind) entry))
                        throw new InvalidOperationException($"Prefabの内容が変わっています。選び直してから、もう一度実行してください。\n{file.Key}");
                    Match script = EmptyScript.Match(entry.document.Value);
                    int start = entry.document.Index + script.Index;
                    text = text.Substring(0, start) +
                           $"  m_Script: {{fileID: 11500000, guid: {entry.kind.Guid}, type: 3}}" +
                           text.Substring(start + script.Length);
                }

                files.Add((file.Key, original, Bytes.GetBytes(text), file.ToList()));
            }

            // 一部のPrefabだけが書き換わらないように、先にすべて書き込めるかを確かめる
            foreach (var file in files)
            {
                try
                {
                    using (File.Open(file.path, FileMode.Open, FileAccess.ReadWrite)) { }
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
                {
                    throw new InvalidOperationException(
                        $"Prefabに書き込めません。読み取り専用になっていないか確かめてください。\n{file.path}\n\nPrefabは元のままです。", exception);
                }
            }

            string backup = $"{BackupFolder}/{DateTime.Now:yyyyMMdd-HHmmss-fff}";
            foreach (var file in files)
            {
                string copy = $"{backup}/{file.path}";
                Directory.CreateDirectory(Path.GetDirectoryName(copy));
                File.WriteAllBytes(copy, file.original);
            }

            var written = new List<(string path, byte[] original)>();
            try
            {
                foreach (var file in files)
                {
                    written.Add((file.path, file.original));
                    File.WriteAllBytes(file.path, file.repaired);
                }
            }
            catch (Exception exception)
            {
                // まだ読み込み直していないので、ファイルを戻すだけで元どおりになる
                var failed = new List<string>();
                foreach ((string path, byte[] original) in written)
                {
                    try
                    {
                        if (!File.ReadAllBytes(path).SequenceEqual(original)) File.WriteAllBytes(path, original);
                    }
                    catch (Exception rollback)
                    {
                        Debug.LogException(rollback);
                        failed.Add(path);
                    }
                }

                throw new InvalidOperationException(
                    exception.Message + "\n\n" + (failed.Count == 0
                        ? "Prefabは元のままです。"
                        : $"元に戻せなかったPrefabがあります。Unityを閉じて、「{backup}」にある控えで上書きしてください。\n{string.Join("\n", failed)}"),
                    exception);
            }

            Cache.Clear();
            foreach (var file in files)
                AssetDatabase.ImportAsset(file.path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);

            // 読み込んだあとでm_Scriptを空に戻して読み込み直すと、Unityが異常終了する。ここからは自動で戻さない
            List<string> unloaded = files.Where(file => !file.items.All(IsLoaded)).Select(file => file.path).ToList();
            if (unloaded.Count > 0)
                throw new InvalidOperationException(
                    "Prefabを書き換えましたが、設定を読み込めたことを確かめられませんでした。Unityを開き直して確かめてください。\n" +
                    $"{string.Join("\n", unloaded)}\n\n書き換える前に戻すときは、Unityを閉じて、「{backup}」にある控えで上書きしてください。");
            return backup;
        }

        private static bool IsLoaded(Item item) =>
            AssetDatabase.LoadAllAssetsAtPath(item.Path).Any(asset =>
                asset != null && asset.GetType() == item.Kind.Type &&
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string _, out long id) && id == item.FileId);
    }
}
