using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace FolderNameResolver
{
    [InitializeOnLoad]
    internal static class FolderNameResolverExtension
    {
        // Unity imports a few ticks after its window closes. Do not wait longer than this many polls,
        // or an unrelated import with the same name could save the history of an abandoned one.
        private const int PendingPolls = 20;
        private static readonly UnityImportBridge bridge;
        private static readonly string unavailable;
        private static WindowConnection connection;
        private static int pendingPolls;
        private static double nextPoll;
        private static bool reported;
        private static EditorWindow failedWindow;
        private static Array failedItems;

        static FolderNameResolverExtension()
        {
            try { bridge = new UnityImportBridge(); }
            catch (Exception ex) { unavailable = "この Unity（" + Application.unityVersion + "）のインポート画面には対応していません: " + ex.Message; }
            EditorApplication.update += Poll;
            EditorApplication.projectChanged += ProjectChanged;
            AssemblyReloadEvents.beforeAssemblyReload += BeforeReload;
            // importPackageStarted is of no use here: Unity raises it before the window opens, not on Import.
            AssetDatabase.importPackageCompleted += ImportCompleted;
            AssetDatabase.importPackageFailed += (name, error) => RenameHistory.CompletePending(name, false);
            AssetDatabase.importPackageCancelled += ImportCancelled;
        }

        [MenuItem("Tools/Folder Name Resolver/接続状態")]
        private static void Diagnostics()
        {
            EditorUtility.DisplayDialog("Folder Name Resolver", unavailable ??
                "使用できます。\nAssets > Import Package > Custom Package でパッケージを開き、「フォルダ名を変更」を押してください。" +
                (UnityImportBridge.IsTestedVersion ? "" : "\n\n" + UntestedNotice), "OK");
        }

        private static string UntestedNotice => "動作を確認した Unity は " + UnityImportBridge.TestedVersion + " です（現在: " + Application.unityVersion + "）。";

        private static void Poll()
        {
            if (EditorApplication.timeSinceStartup < nextPoll || EditorApplication.isCompiling) return;
            nextPoll = EditorApplication.timeSinceStartup + .2;
            if (bridge == null)
            {
                if (!reported) { reported = true; Debug.LogWarning("[Folder Name Resolver] " + unavailable); }
                return;
            }
            EditorWindow window = null;
            try
            {
                window = bridge.FindWindow();
                if (pendingPolls > 0 && --pendingPolls == 0) RenameHistory.ClearPending();
                if (connection != null && (!window || connection.Window != window || !connection.Session.Matches(window)))
                {
                    RememberClosedWindow();
                    Disconnect();
                }
                if (!window) return;
                if (connection == null)
                {
                    Array items = bridge.GetItems(window);
                    if (window == failedWindow && ReferenceEquals(items, failedItems)) return;
                    if (bridge.IsSettingsOnly(items) || !bridge.HasContent(items)) return;
                    pendingPolls = 0;
                    RenameHistory.ClearPending();
                    connection = new WindowConnection(window, new ImportSession(bridge, window));
                }
                connection.Update();
            }
            catch (Exception ex) { Fail(window, ex); }
        }

        internal static void Disconnect()
        {
            connection?.Dispose();
            connection = null;
        }

        // Unity's own window keeps working without us, but it must not run a half-applied plan.
        private static void Fail(EditorWindow window, Exception ex)
        {
            bool modified = connection != null && connection.Session.Modified;
            Disconnect();
            modified |= !window;
            if (window && modified) window.Close();
            else if (window)
            {
                failedWindow = window;
                failedItems = bridge.GetItems(window);
            }
            Debug.LogError("[Folder Name Resolver] " + (modified ? "変更したインポートを中止しました。パッケージを開き直してください: " :
                "インポート画面に接続できません。標準の機能だけで続けられます: ") + ex);
        }

        private static void ProjectChanged() => connection?.MarkProjectChanged();
        private static void BeforeReload()
        {
            if (connection == null) return;
            // The plan does not survive a reload. Never leave renamed items behind without it.
            RememberClosedWindow();
            if (connection.Window && connection.Session.Modified)
            {
                Debug.LogWarning("[Folder Name Resolver] スクリプトの再読込のため、編集中のインポートを中止しました。パッケージを開き直してください。");
                connection.Window.Close();
            }
            Disconnect();
        }

        // A window that closed without being cancelled means that the import is about to run. It can reload
        // scripts, so the history is kept outside the session until Unity reports the result.
        private static void RememberClosedWindow()
        {
            if (connection == null || connection.Window || connection.Session.Cancelled) return;
            RenameHistory.BeginPending(connection.Session.PackageName, connection.Session.CaptureHistory());
            pendingPolls = PendingPolls;
        }
        private static void ImportCompleted(string name)
        {
            // The import may finish before the next poll notices that the window has closed.
            if (connection != null && !connection.Window)
            {
                RememberClosedWindow();
                Disconnect();
            }
            RenameHistory.CompletePending(name, true);
        }
        private static void ImportCancelled(string name)
        {
            RenameHistory.CompletePending(name, false);
            if (connection != null && connection.Session.IsPackage(name)) connection.Session.Cancelled = true;
        }

        // Moves Unity's own GUI down and draws ours in the space above it. Unity draws the whole window
        // inside one IMGUIContainer next to rootVisualElement, and lays it out to that container's size.
        internal sealed class WindowConnection : IDisposable
        {
            private const float FooterHeight = 40;
            public readonly EditorWindow Window;
            public readonly ImportSession Session;
            internal int DrawCount { get; private set; }
            internal PlanIssue SummaryIssue => Session.Validation?.Issues.FirstOrDefault(x => x.IsError) ??
                Session.Validation?.Issues.FirstOrDefault(x => !x.IsError);
            private const string NativeKey = "Dockarea";
            private readonly VisualElement parent;
            private readonly IMGUIContainer native;
            private readonly StyleLength originalTop;
            private readonly Vector2 originalMinimum;
            private readonly IMGUIContainer panel;
            private readonly IMGUIContainer cover;
            private ValidationResult drawn;
            private bool projectChanged;
            private bool showsAssets = true;
            private bool showDetails;
            private Vector2 scroll;

            public WindowConnection(EditorWindow window, ImportSession session)
            {
                Window = window;
                Session = session;
                parent = window.rootVisualElement.parent ?? throw new InvalidOperationException("インポート画面の表示欄がありません。");
                native = parent.Children().OfType<IMGUIContainer>().FirstOrDefault(x => x.viewDataKey == NativeKey) ??
                    throw new InvalidOperationException("インポート画面の標準の表示欄が見つかりません。");
                originalTop = native.style.top;
                originalMinimum = window.minSize;
                panel = new IMGUIContainer(DrawPanel);
                cover = new IMGUIContainer(DrawCover);
                foreach (var element in new[] { panel, cover })
                {
                    element.style.position = Position.Absolute;
                    element.style.left = 0;
                    element.style.right = 0;
                    element.style.backgroundColor = EditorGUIUtility.isProSkin ? new Color(.22f, .22f, .22f) : new Color(.78f, .78f, .78f);
                }
                panel.style.top = 0;
                cover.style.bottom = 0;
                cover.style.height = FooterHeight;
                panel.RegisterCallback<GeometryChangedEvent>(evt => Place());
                try
                {
                    Session.Apply(window);
                    window.minSize = new Vector2(Mathf.Max(480, originalMinimum.x), Mathf.Max(520, originalMinimum.y));
                    Attach();
                }
                catch
                {
                    Dispose();
                    if (Session.Modified) Window.Close();
                    throw;
                }
            }

            private void Attach()
            {
                parent.Add(panel);
                parent.Add(cover);
                parent.RegisterCallback<MouseUpEvent>(InputEnded, TrickleDown.TrickleDown);
                parent.RegisterCallback<KeyUpEvent>(InputEnded, TrickleDown.TrickleDown);
            }
            private void Place()
            {
                float height = panel.layout.height;
                if (float.IsNaN(height) || native.style.top.value.value == height) return;
                native.style.top = height;
                Window.Repaint();
            }
            // A toggle may have changed what is imported. Check it right after Unity has handled the event.
            private static void InputEnded(EventBase evt) => nextPoll = 0;

            // Import must stay out of reach while the plan is invalid or does something the user has not seen.
            internal bool IsBlocked => HasErrors || NeedsConfirmation;
            internal bool HasErrors => !Session.Validation.Valid || !Session.KeepsEveryExistingFolder;
            internal bool NeedsConfirmation => Session.UnseenMerges.Length > 0;
            internal bool IsCovered => cover.style.display.value == DisplayStyle.Flex;
            internal void MarkProjectChanged() => projectChanged = true;

            internal void Update()
            {
                if (panel.parent != parent || native.parent != parent || Window.rootVisualElement.parent != parent)
                    throw new InvalidOperationException("インポート画面への接続が失われました。");
                showsAssets = Session.ShowsAssets(Window);
                if (projectChanged) { projectChanged = false; Session.Refresh(Window); }
                ValidationResult result = Session.Validate();
                if (showsAssets && !Session.KeepsEveryExistingFolder) { Session.Apply(Window); result = Session.Validation; }
                if (!ReferenceEquals(result, drawn)) { drawn = result; panel.MarkDirtyRepaint(); }
                cover.style.display = IsBlocked ? DisplayStyle.Flex : DisplayStyle.None;
                cover.MarkDirtyRepaint();
            }

            internal bool OpenRenameDialog()
            {
                if (!showsAssets || Session.Plan.Folders.Count == 0) return false;
                RenameFolderWindow.Open(Window, Session, Session.Plan.Folders.OrderBy(x => x, StringComparer.Ordinal).First());
                return true;
            }

            private void DrawPanel()
            {
                DrawCount++;
                if (!Window || Session.Validation == null) return;
                DrawToolbar();
                DrawNotices();
                DrawSummary();
            }

            private void DrawToolbar()
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(!showsAssets || Session.Plan.Folders.Count == 0))
                        if (GUILayout.Button("フォルダ名を変更") && OpenRenameDialog()) GUIUtility.ExitGUI();
                    using (new EditorGUI.DisabledScope(!showsAssets || Session.Plan.Renames.Count == 0))
                        if (GUILayout.Button("変更をリセット")) { Session.Plan.Reset(); Session.Apply(Window); Update(); GUIUtility.ExitGUI(); }
                    showDetails = GUILayout.Toggle(showDetails, "変更一覧", "Button");
                    if (GUILayout.Button("履歴", GUILayout.Width(50))) RenameHistoryWindow.Open();
                }
            }

            private void DrawNotices()
            {
                if (!UnityImportBridge.IsTestedVersion) EditorGUILayout.HelpBox(UntestedNotice, MessageType.Info);
                if (showsAssets && Session.Plan.Folders.Count == 0)
                    EditorGUILayout.HelpBox("名前を変更できる Assets 直下の最上位フォルダがありません。", MessageType.Info);
                if (Session.HistoryError != null) EditorGUILayout.HelpBox(Session.HistoryError, MessageType.Warning);
                PlanIssue first = SummaryIssue;
                if (first == null) return;
                string message = first.ToString();
                int warnings = Session.Validation.Issues.Count(x => !x.IsError);
                if (!first.IsError && warnings > 1) message += "\nほか " + (warnings - 1) + " 件の警告があります。「変更一覧」で確認できます。";
                EditorGUILayout.HelpBox(message, first.IsError ? MessageType.Error : MessageType.Warning);
            }

            private void DrawSummary()
            {
                int errors = Session.Validation.Issues.Count(x => x.IsError);
                int warnings = Session.Validation.Issues.Count(x => !x.IsError);
                EditorGUILayout.LabelField("変更: " + Session.Plan.Renames.Count + " フォルダ / 対象: " + Session.Plan.Items.Count(x => x.Selected) +
                    " 項目 / エラー: " + errors + " / 警告: " + warnings + " / 更新: " + Session.Validation.Updates.Count, EditorStyles.miniLabel);
                foreach (var rename in Session.Plan.Renames.OrderBy(x => x.Key, StringComparer.Ordinal).Take(3))
                    EditorGUILayout.LabelField(rename.Key + " → " + Session.Plan.Destination(rename.Key, true), EditorStyles.wordWrappedMiniLabel);
                if (Session.Plan.Renames.Count > 3) EditorGUILayout.LabelField("ほか " + (Session.Plan.Renames.Count - 3) + " フォルダ", EditorStyles.miniLabel);
                if (Session.Plan.Renames.Count > 0)
                    EditorGUILayout.LabelField("文字列で指定したパスは自動更新されません。", EditorStyles.miniLabel);
                if (Session.AutomaticRenames > 0) EditorGUILayout.LabelField("履歴から自動適用: " + Session.AutomaticRenames + " 件（変更をリセットで今回だけ解除できます）。", EditorStyles.wordWrappedMiniLabel);
                if (Session.Resolution.AdjustedItems > 0) EditorGUILayout.LabelField("既存 GUID の配置に取り込み先を統一: " + Session.Resolution.AdjustedItems + " 項目。", EditorStyles.wordWrappedMiniLabel);
                string[] merged = Session.Validation.Merges.Select(x => ImportPlan.RootFolder(x.Path, true)).Distinct().ToArray();
                if (merged.Length > 0) EditorGUILayout.LabelField("既存のフォルダに合流: " + string.Join("、", merged.Take(3)) +
                    (merged.Length > 3 ? " ほか " + (merged.Length - 3) + " 個" : ""), EditorStyles.wordWrappedMiniLabel);
                if (!showDetails) return;
                scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.Height(Mathf.Min(200, Window.position.height * .3f)));
                foreach (var issue in Session.Validation.Issues)
                    EditorGUILayout.HelpBox(issue.ToString(), issue.IsError ? MessageType.Error : MessageType.Warning);
                if (Session.Validation.Merges.Count > 0)
                    EditorGUILayout.HelpBox("次の既存フォルダに合流します。既存フォルダの GUID と meta は残します。パッケージ側のフォルダを GUID で直接参照する情報は引き継げません。\n" +
                        string.Join("\n", Session.Validation.Merges.Select(x => x.Path).Distinct()), MessageType.Info);
                foreach (var item in Session.Plan.Items)
                {
                    EditorGUILayout.LabelField((item.Selected ? "☑ " : "☐ ") + (item.ExportedPath ?? ""), EditorStyles.wordWrappedMiniLabel);
                    string target = Session.Plan.Destination(item.OriginalPath, item.IsFolder);
                    EditorGUILayout.LabelField("基準: " + item.OriginalPath + "\n変更後: " + target + "\n既存: " + ProjectValidation.ExistingPath(item.Guid), EditorStyles.wordWrappedMiniLabel);
                }
                EditorGUILayout.EndScrollView();
            }

            private void DrawCover()
            {
                if (!Window || Session.Validation == null) return;
                bool errors = HasErrors;
                GUILayout.FlexibleSpace();
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(10);
                    string[] unseen = Session.UnseenMerges;
                    GUILayout.Label(!Session.KeepsEveryExistingFolder ? "取り込み先のフォルダが変わりました。パッケージを開き直してください。" :
                        errors ? "エラーがあるため、インポートできません。" :
                        MergeText(unseen), EditorStyles.wordWrappedLabel);
                    if (!errors && GUILayout.Button("確認した", GUILayout.Width(70))) { AcknowledgeMerges(); GUIUtility.ExitGUI(); }
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("Cancel", GUILayout.Width(55))) { Session.Cancelled = true; Window.Close(); GUIUtility.ExitGUI(); }
                    // Keep the place of Unity's Import or Next empty, so that a double click cannot reach it.
                    GUILayout.Space(70);
                }
                GUILayout.FlexibleSpace();
            }

            // Two lines fit at the minimum width. The panel above always shows the full names.
            private static string MergeText(string[] roots) => roots.Length == 1 && ImportPlan.Name(roots[0]).Length <= 12
                ? "既存の " + ImportPlan.Name(roots[0]) + " に合流します。" : "既存のフォルダに合流します。";

            internal void AcknowledgeMerges()
            {
                foreach (string root in Session.UnseenMerges) Session.Acknowledge(root);
                Update();
            }

            public void Dispose()
            {
                panel.RemoveFromHierarchy();
                cover.RemoveFromHierarchy();
                parent.UnregisterCallback<MouseUpEvent>(InputEnded, TrickleDown.TrickleDown);
                parent.UnregisterCallback<KeyUpEvent>(InputEnded, TrickleDown.TrickleDown);
                native.style.top = originalTop;
                if (Window) Window.minSize = originalMinimum;
            }
        }
    }
}
