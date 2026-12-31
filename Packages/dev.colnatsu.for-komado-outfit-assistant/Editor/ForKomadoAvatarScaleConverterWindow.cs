using System.Collections.Generic;
using System.Linq;
using ForKomadoTools.AvatarScale;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf.runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ForKomadoTools.AvatarScale.Editor
{
    internal sealed partial class ForKomadoAvatarScaleConverterWindow : EditorWindow
    {
        [SerializeField] private GameObject _outfitRoot;
        [SerializeField] private GameObject _targetAvatarRoot;
        [SerializeField] private SkinnedMeshRenderer _bodyRenderer;
        [SerializeField] private ForKomadoAvatar _sourceAvatar = ForKomadoAvatar.Chocolat;
        [SerializeField] private ForKomadoAvatar _targetAvatar = ForKomadoAvatar.Chiffon;
        private Vector2 _scrollPosition;
        private bool _showBlendshapeDetails;
        private bool _showMaterialDetails;
        private bool _showNotes;
        private bool _showAdvancedSettings;
        private List<GameObject> _outfitMenuObjects = new();
        private readonly HashSet<GameObject> _selectedOutfitMenuObjects = new();
        private Vector2 _outfitMenuScrollPosition;
        [SerializeField] private bool _generateOutfitMenuIcons = true;
        private List<Material> _outfitMaterials = new();
        private readonly HashSet<Material> _selectedOutfitMaterials = new();
        private Vector2 _outfitMaterialScrollPosition;
        private int _bodyMaterialIndex;
        private bool _copyShadow = true;
        private bool _copyOutline = true;
        [SerializeField] private bool _quickAddScale = true;
        [SerializeField] private bool _quickSetupOutfit = true;
        [SerializeField] private bool _quickAddBlendshapeSync;
        [SerializeField] private bool _quickAddMaterialSettings;
        [SerializeField] private bool _quickAddOutfitMenu;
        [SerializeField] private bool _quickAddPhysBoneMerge;
        private string _physBoneReport;

        private GUIStyle _pageStyle;
        private GUIStyle _headerStyle;
        private GUIStyle _headerTitleStyle;
        private GUIStyle _headerSubtitleStyle;
        private GUIStyle _sectionStyle;
        private GUIStyle _sectionTitleStyle;
        private GUIStyle _bodyLabelStyle;
        private GUIStyle _miniLabelStyle;
        private GUIStyle _miniBoldLabelStyle;
        private GUIStyle _wordWrappedMiniLabelStyle;
        private GUIStyle _detailBoxStyle;
        private GUIStyle _warningBoxStyle;
        private GUIStyle _errorBoxStyle;
        private GUIStyle _toggleStyle;
        private GUIStyle _popupStyle;
        private GUIStyle _miniSelectButtonStyle;
        private GUIStyle _primaryButtonStyle;
        private GUIStyle _secondaryButtonStyle;
        private GUIStyle _previewOnButtonStyle;
        private GUIStyle _previewOffButtonStyle;
        private GUIStyle _badgeSuccessStyle;
        private GUIStyle _badgeInfoStyle;
        private GUIStyle _badgeNeutralStyle;
        private Font _headerTitleFont;

        private Texture2D _pageTexture;
        private Texture2D _headerTexture;
        private Texture2D _sectionTexture;
        private Texture2D _detailTexture;
        private Texture2D _warningTexture;
        private Texture2D _errorTexture;
        private Texture2D _primaryTexture;
        private Texture2D _primaryHoverTexture;
        private Texture2D _secondaryTexture;
        private Texture2D _secondaryHoverTexture;
        private Texture2D _previewOnTexture;
        private Texture2D _previewOffTexture;
        private Texture2D _badgeSuccessTexture;
        private Texture2D _badgeInfoTexture;
        private Texture2D _badgeNeutralTexture;

        private static readonly Color32 TargetAccent = new(233, 113, 165, 255);
        private static readonly Color32 BlendshapeAccent = new(155, 124, 218, 255);
        private static readonly Color32 MaterialAccent = new(83, 175, 150, 255);
        private static readonly Color32 MenuAccent = new(91, 158, 211, 255);
        private static readonly Color32 QuickSetupAccent = new(196, 112, 210, 255);

        private const string MenuRoot = "GameObject/アバター改変ツール詰め合わせ/";
        private const string AllInOneMenu = MenuRoot + "衣装をまとめて設定（for こまど お着替えアシスト）…";
        private const string ScaleMenu = MenuRoot + "衣装の大きさを合わせる（こまどアバター）";
        private const string BlendshapeMenu = MenuRoot + "BlendShapeを衣装に同期する";
        private const string OutfitMenuMenu = MenuRoot + "お着替えメニューを作る";

        // 画面を出さずに右クリックから実行しているときの、ダイアログの題名
        [System.NonSerialized] private string _contextTitle;

        [MenuItem(AllInOneMenu, false, 10)]
        private static void OpenFromOutfitContext()
        {
            GameObject selected = Selection.activeGameObject;
            if (!TryResolveOutfitAndAvatar(selected, out GameObject outfitRoot, out GameObject avatarRoot))
            {
                EditorUtility.DisplayDialog(
                    "for こまど お着替えアシスト",
                    "Sceneのアバター配下にある衣装オブジェクトを選択してください。",
                    "OK");
                return;
            }

            ForKomadoAvatarScaleConverterWindow window = OpenWindow();
            window.ApplyContextSelection(outfitRoot, avatarRoot);
        }

        [MenuItem(AllInOneMenu, true)]
        private static bool ValidateOpenFromOutfitContext()
        {
            return TryResolveOutfitAndAvatar(
                Selection.activeGameObject,
                out _,
                out _);
        }

        [MenuItem(ScaleMenu, false, 11)]
        private static void AddScaleFromContext(MenuCommand command) =>
            RunFromContext(command, "衣装の大きさを合わせる", window => window.AddScaleFromContext());

        [MenuItem(BlendshapeMenu, false, 12)]
        private static void SyncBlendshapesFromContext(MenuCommand command) =>
            RunFromContext(command, "BlendShapeを衣装に同期する", window => window.SyncBlendshapesFromContext());

        [MenuItem(OutfitMenuMenu, false, 13)]
        private static void CreateOutfitMenuFromContext(MenuCommand command) =>
            RunFromContext(command, "お着替えメニューを作る", window => window.CreateOutfitMenuFromContext());

        [MenuItem(ScaleMenu, true)]
        [MenuItem(BlendshapeMenu, true)]
        [MenuItem(OutfitMenuMenu, true)]
        private static bool ValidateRunFromContext() =>
            !EditorApplication.isPlayingOrWillChangePlaymode && ValidateOpenFromOutfitContext();

        /// <summary>画面を出さずに、まとめ画面と同じ処理を1つだけ実行する。</summary>
        private static void RunFromContext(
            MenuCommand command,
            string title,
            System.Action<ForKomadoAvatarScaleConverterWindow> action)
        {
            // Hierarchyの右クリックでは、選択した数だけ呼ばれる。最後に選んだ衣装だけを扱う
            if (command.context != null && command.context != Selection.activeGameObject) return;
            if (!TryResolveOutfitAndAvatar(Selection.activeGameObject, out GameObject outfitRoot, out GameObject avatarRoot)) return;

            var window = CreateInstance<ForKomadoAvatarScaleConverterWindow>();
            try
            {
                window._contextTitle = title;
                window.ApplyContextSelection(outfitRoot, avatarRoot);
                if (window.TryValidateScaleTarget(out string error)) action(window);
                else window.ShowContextDialog(error);
            }
            finally
            {
                DestroyImmediate(window);
            }
        }

        private void AddScaleFromContext()
        {
            var existing = _outfitRoot.GetComponent<ForKomadoAvatarScaleSettings>();
            if (existing != null)
            {
                Selection.activeObject = existing;
                ShowNotification(new GUIContent("設定済みです。Inspectorで変更できます"));
                return;
            }

            bool sourceFound = DetectSourceAvatarFromOutfit();
            bool targetFound = ForKomadoAvatarScaleTable.TryDetect(_targetAvatarRoot, out _);
            // 見分けられないまま初期値で大きさを変えないように、等倍にしておく
            if (!sourceFound) _sourceAvatar = _targetAvatar;
            else if (!targetFound) _targetAvatar = _sourceAvatar;
            AddOrUpdateSettings();
            if (sourceFound && targetFound) return;

            string missing = sourceFound ? "着せるアバター" : targetFound ? "元のアバター" : "元のアバターと着せるアバター";
            ShowContextDialog(
                $"{missing}を、名前から見分けられませんでした。\n" +
                "大きさはまだ変わっていません。Inspectorで選んでください。\n\n" +
                "こまどアバター専用の機能です。");
        }

        private void SyncBlendshapesFromContext()
        {
            if (!ForKomadoBreastBlendshapeSyncUtility.TryValidateAvatarPair(
                    _outfitRoot, _targetAvatarRoot, _bodyRenderer, out string error))
            {
                ShowContextDialog(error);
                return;
            }

            int targetCount = ForKomadoBreastBlendshapeSyncUtility
                .FindOutfitTargets(_outfitRoot, _bodyRenderer, _targetAvatarRoot).Count;
            int existingCount = _outfitRoot.GetComponentsInChildren<ModularAvatarBlendshapeSync>(true).Length;
            if (targetCount == 0 && existingCount == 0)
            {
                ShowContextDialog("Bodyと衣装に、同じBlendShapeがありません。");
                return;
            }

            // 一致するものが0件のときの確認は、RepairBreastBlendshapeSyncが出す
            if (targetCount > 0 && existingCount > 0 && !EditorUtility.DisplayDialog(
                    _contextTitle,
                    "この衣装には、MA Blendshape Syncが付いています。\n" +
                    "Bodyと一致するBlendShapeだけに揃えます。一致しない同期は、手で足したものも消えます。\n\n" +
                    "この操作はUnityのUndoで元に戻せます。",
                    "続ける",
                    "キャンセル")) return;
            RepairBreastBlendshapeSync(targetCount);
        }

        private void CreateOutfitMenuFromContext()
        {
            ForKomadoOutfitMenuMarker existing = ForKomadoOutfitMenuUtility.FindGeneratedMarker(_outfitRoot);
            if (existing != null)
            {
                Selection.activeGameObject = existing.gameObject;
                ShowContextDialog(
                    "お着替えメニューは作成済みです。\n" +
                    "作り直すときは、右クリックの「衣装をまとめて設定（for こまど お着替えアシスト）…」を使ってください。");
                return;
            }

            if (ForKomadoPrefabRecovery.Find(_outfitRoot).Any(item =>
                    item.Kind == ForKomadoPrefabRecovery.Menu && item.CanRestore))
            {
                Selection.activeGameObject = _outfitRoot;
                ShowContextDialog(
                    "前に作ったお着替えメニューが、前のバージョンの不具合で読み込めなくなっています。\n" +
                    "Inspectorの上部にある「Prefabの設定を元に戻す…」を押すと、また使えます。");
                return;
            }

            string error = null;
            if (!ForKomadoOutfitMenuUtility.IsAvatarMenuCreatorAvailable(out string packageError)) error = packageError;
            else if (_selectedOutfitMenuObjects.Count == 0) error = "衣装に、表示を切り替えられるメッシュがありません。";
            else if (_selectedOutfitMenuObjects.Count > 64)
                error = "メッシュが64個を超えています。\n" +
                        "右クリックの「衣装をまとめて設定（for こまど お着替えアシスト）…」で、対象を64個までに減らしてください。";
            if (error != null) ShowContextDialog(error);
            else CreateOrUpdateOutfitMenu();
        }

        private void ShowContextDialog(string message) => EditorUtility.DisplayDialog(_contextTitle, message, "OK");

        // 右クリックから実行したときは画面がないので、Sceneビューに出す
        private new void ShowNotification(GUIContent content)
        {
            if (_contextTitle == null) base.ShowNotification(content);
            else if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.ShowNotification(content);
        }

        private static ForKomadoAvatarScaleConverterWindow OpenWindow()
        {
            var window = GetWindow<ForKomadoAvatarScaleConverterWindow>();
            window.titleContent = new GUIContent("for こまど お着替えアシスト");
            window.minSize = new Vector2(420f, 430f);
            window.Show();
            return window;
        }

        private static bool TryResolveOutfitAndAvatar(
            GameObject selected,
            out GameObject outfitRoot,
            out GameObject avatarRoot)
        {
            outfitRoot = null;
            avatarRoot = null;
            if (selected == null || EditorUtility.IsPersistent(selected) ||
                !selected.scene.IsValid() || !selected.scene.isLoaded)
            {
                return false;
            }

            Transform avatarTransform = RuntimeUtil.FindAvatarInParents(selected.transform);
            if (avatarTransform == null || selected.transform == avatarTransform)
            {
                return false;
            }

            avatarRoot = avatarTransform.gameObject;
            Transform current = selected.transform;
            while (current != null && current != avatarTransform)
            {
                ForKomadoOutfitMenuMarker marker = current.GetComponent<ForKomadoOutfitMenuMarker>();
                var atlasMarker = current.GetComponent<ForKomadoAtlasMarker>();
                if (atlasMarker != null && atlasMarker.OutfitRoot != null &&
                    atlasMarker.OutfitRoot.transform.IsChildOf(avatarTransform))
                {
                    outfitRoot = atlasMarker.OutfitRoot;
                    return true;
                }
                ForKomadoPhysBoneMergeMarker physBoneMarker = current.GetComponent<ForKomadoPhysBoneMergeMarker>();
                if (physBoneMarker != null && physBoneMarker.OutfitRoot != null &&
                    physBoneMarker.OutfitRoot.transform.IsChildOf(avatarTransform))
                {
                    outfitRoot = physBoneMarker.OutfitRoot;
                    return true;
                }
                if (marker != null && marker.OutfitRoot != null &&
                    marker.OutfitRoot.transform.IsChildOf(avatarTransform))
                {
                    outfitRoot = marker.OutfitRoot;
                    return true;
                }

                if (current.GetComponent<ForKomadoAvatarScaleSettings>() != null ||
                    current.GetComponent<ForKomadoMaterialMatchSettings>() != null)
                {
                    outfitRoot = current.gameObject;
                    return true;
                }

                current = current.parent;
            }

            GameObject prefabRoot = null;
            current = selected.transform;
            while (current != null && current != avatarTransform)
            {
                if (PrefabUtility.IsAnyPrefabInstanceRoot(current.gameObject))
                {
                    // Prefer the highest nested prefab below the avatar. This keeps a
                    // nested accessory click associated with the complete outfit prefab.
                    prefabRoot = current.gameObject;
                }

                current = current.parent;
            }

            if (prefabRoot != null)
            {
                outfitRoot = prefabRoot;
                return true;
            }

            current = selected.transform;
            while (current.parent != null && current.parent != avatarTransform)
            {
                current = current.parent;
            }

            if (current.parent == avatarTransform)
            {
                outfitRoot = current.gameObject;
                return true;
            }

            avatarRoot = null;
            return false;
        }

        private void ApplyContextSelection(GameObject outfitRoot, GameObject avatarRoot)
        {
            _physBoneReport = null;
            _targetAvatarRoot = avatarRoot;
            DetectTargetAvatarFromRoot();
            ApplyOutfitRoot(outfitRoot);
            AutoDetectBodyRenderer(false);
            Repaint();
            ShowNotification(new GUIContent("衣装とアバターを自動設定しました"));
        }

        private void OnEnable()
        {
            // GUI.skin is only available while Unity is executing OnGUI.
            // Styles are initialized lazily by EnsureStyles() on the first GUI event.
            if (_outfitRoot != null && _targetAvatarRoot != null)
            {
                DetectTargetAvatarFromRoot();
                ApplyOutfitRoot(_outfitRoot);
                AutoDetectBodyRenderer(false);
            }

            Repaint();
        }

        private void OnDisable()
        {
            ReleaseStyles();
        }

        private void ReleaseStyles()
        {
            DestroyTexture(_pageTexture);
            DestroyTexture(_headerTexture);
            DestroyTexture(_sectionTexture);
            DestroyTexture(_detailTexture);
            DestroyTexture(_warningTexture);
            DestroyTexture(_errorTexture);
            DestroyTexture(_primaryTexture);
            DestroyTexture(_primaryHoverTexture);
            DestroyTexture(_secondaryTexture);
            DestroyTexture(_secondaryHoverTexture);
            DestroyTexture(_previewOnTexture);
            DestroyTexture(_previewOffTexture);
            DestroyTexture(_badgeSuccessTexture);
            DestroyTexture(_badgeInfoTexture);
            DestroyTexture(_badgeNeutralTexture);

            if (_headerTitleFont != null)
            {
                DestroyImmediate(_headerTitleFont);
                _headerTitleFont = null;
            }

            _pageTexture = null;
            _headerTexture = null;
            _sectionTexture = null;
            _detailTexture = null;
            _warningTexture = null;
            _errorTexture = null;
            _primaryTexture = null;
            _primaryHoverTexture = null;
            _secondaryTexture = null;
            _secondaryHoverTexture = null;
            _previewOnTexture = null;
            _previewOffTexture = null;
            _badgeSuccessTexture = null;
            _badgeInfoTexture = null;
            _badgeNeutralTexture = null;

            _pageStyle = null;
            _headerStyle = null;
            _headerTitleStyle = null;
            _headerSubtitleStyle = null;
            _sectionStyle = null;
            _sectionTitleStyle = null;
            _bodyLabelStyle = null;
            _miniLabelStyle = null;
            _miniBoldLabelStyle = null;
            _wordWrappedMiniLabelStyle = null;
            _detailBoxStyle = null;
            _warningBoxStyle = null;
            _errorBoxStyle = null;
            _toggleStyle = null;
            _popupStyle = null;
            _miniSelectButtonStyle = null;
            _primaryButtonStyle = null;
            _secondaryButtonStyle = null;
            _previewOnButtonStyle = null;
            _previewOffButtonStyle = null;
            _badgeSuccessStyle = null;
            _badgeInfoStyle = null;
            _badgeNeutralStyle = null;
        }

        private void OnGUI()
        {
            EnsureStyles();
            EditorGUI.DrawRect(new Rect(Vector2.zero, position.size), new Color32(255, 247, 251, 255));

            using (var scroll = new EditorGUILayout.ScrollViewScope(_scrollPosition))
            {
                _scrollPosition = scroll.scrollPosition;

                using (new EditorGUILayout.VerticalScope(_pageStyle))
                {
                    DrawHeader();

                    if (_outfitRoot == null || _targetAvatarRoot == null)
                    {
                        EditorGUILayout.Space(7f);
                        DrawContextRequiredNotice();
                        return;
                    }

                    ForKomadoPrefabRecovery.DrawNotice(_outfitRoot);

                    EditorGUILayout.Space(7f);
                    using (new EditorGUILayout.VerticalScope(_sectionStyle))
                    {
                        DrawQuickSetup();
                    }

                    EditorGUILayout.Space(4f);
                    _showAdvancedSettings = GUILayout.Toggle(
                        _showAdvancedSettings,
                        _showAdvancedSettings ? "▲ 詳細設定を閉じる" : "▼ 詳細設定",
                        _secondaryButtonStyle);
                    if (_showAdvancedSettings)
                    {
                        EditorGUILayout.Space(7f);
                        using (new EditorGUILayout.VerticalScope(_sectionStyle))
                        {
                            DrawBreastBlendshapeSync();
                        }

                        EditorGUILayout.Space(7f);
                        using (new EditorGUILayout.VerticalScope(_sectionStyle))
                        {
                            DrawMaterialSettings();
                        }

                        EditorGUILayout.Space(7f);
                        using (new EditorGUILayout.VerticalScope(_sectionStyle))
                        {
                            DrawOutfitMenuCreator();
                        }

                        EditorGUILayout.Space(7f);
                        using (new EditorGUILayout.VerticalScope(_sectionStyle))
                        {
                            DrawPhysBoneMerge();
                        }
                        EditorGUILayout.Space(7f);
                        using (new EditorGUILayout.VerticalScope(_sectionStyle))
                        {
                            DrawAtlasSettings();
                        }
                        EditorGUILayout.Space(7f);
                        using (new EditorGUILayout.VerticalScope(_sectionStyle))
                        {
                            DrawTextureSharing();
                        }
                        EditorGUILayout.Space(7f);
                        using (new EditorGUILayout.VerticalScope(_sectionStyle))
                        {
                            DrawOptimizationDetails();
                        }
                    }

                    EditorGUILayout.Space(3f);
                    _showNotes = GUILayout.Toggle(
                        _showNotes,
                        _showNotes ? "▲ 注意事項を閉じる" : "▼ 注意事項",
                        _secondaryButtonStyle);
                    if (_showNotes)
                    {
                        DrawReadableMessage(
                            "設定を更新しても倍率は累積しません。元に戻すと設定を削除します。\n" +
                            "均一スケールのみの変換です。体型差・ウェイト・貫通は必要に応じて調整してください。",
                            MessageType.Warning);
                    }
                }
            }
        }

        private void DrawHeader()
        {
            using (new EditorGUILayout.VerticalScope(_headerStyle))
            {
                GUILayout.Label("★ for こまど お着替えアシスト ★", _headerTitleStyle);
                GUILayout.Label("衣装改変を、かんたん・きれいに", _headerSubtitleStyle);
            }
        }

        private void DrawContextRequiredNotice()
        {
            using (new EditorGUILayout.VerticalScope(_sectionStyle))
            {
                DrawSectionTitle("♡  衣装オブジェクトから開いてください", TargetAccent);
                DrawReadableMessage(
                    "Hierarchyでアバター配下の衣装オブジェクトを右クリックし、\n" +
                    "アバター改変ツール詰め合わせ → 衣装をまとめて設定（for こまど お着替えアシスト）…\n" +
                    "を選んで開き直してください。衣装とアバターは自動設定されます。",
                    MessageType.Info);
            }
        }

        private void DrawQuickSetup()
        {
            DrawSectionTitle("☆  まとめて設定", QuickSetupAccent);
            EditorGUILayout.LabelField(
                "使う機能を選び、まとめて適用します。「大きさを合わせる」がOFFなら、付いている大きさの設定を外します。",
                _wordWrappedMiniLabelStyle);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("全選択", _secondaryButtonStyle, GUILayout.Width(70f)))
                {
                    _quickAddScale = true;
                    _quickSetupOutfit = true;
                    _quickAddBlendshapeSync = true;
                    _quickAddMaterialSettings = true;
                    _quickAddOutfitMenu = true;
                    _quickAddPhysBoneMerge = true;
                    _quickAddAtlas = true;
                    _quickAddTextureShare = true;
                    _quickAutomaticOptimization = _quickTextureReduction = _quickOptimizationReport = true;
                    _quickBodyRemoval = true;
                    _quickOptimizationEnabled = _optimizationSelectionInitialized = true;
                }

                if (GUILayout.Button("選択解除", _secondaryButtonStyle, GUILayout.Width(70f)))
                {
                    _quickAddScale = false;
                    _quickSetupOutfit = false;
                    _quickAddBlendshapeSync = false;
                    _quickAddMaterialSettings = false;
                    _quickAddOutfitMenu = false;
                    _quickAddPhysBoneMerge = false;
                    _quickAddAtlas = false;
                    _quickAddTextureShare = false;
                    _quickAutomaticOptimization = _quickTextureReduction = _quickOptimizationReport = _quickBodyRemoval = false;
                    _quickOptimizationEnabled = false;
                    _optimizationSelectionInitialized = true;
                }

                GUILayout.FlexibleSpace();
                int selectedCount = (_quickAddScale ? 1 : 0) +
                                    (_quickSetupOutfit ? 1 : 0) +
                                    (_quickAddBlendshapeSync ? 1 : 0) +
                                    (_quickAddMaterialSettings ? 1 : 0) +
                                    (_quickAddOutfitMenu ? 1 : 0) + (_quickOptimizationEnabled ? OptimizationSelectionCount : 0);
                DrawStatusBadge($"ON  {selectedCount}/12", selectedCount > 0 ? BadgeKind.Info : BadgeKind.Neutral);
            }

            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("着せる", _miniBoldLabelStyle);
            _quickSetupOutfit = EditorGUILayout.ToggleLeft(
                "MA Setup Outfit（衣装セットアップ）",
                _quickSetupOutfit,
                _toggleStyle);
            _quickAddScale = EditorGUILayout.ToggleLeft(
                "大きさを合わせる",
                _quickAddScale,
                _toggleStyle);
            DrawCompactScaleSettings();
            _quickAddBlendshapeSync = EditorGUILayout.ToggleLeft(
                "BlendShape Sync 自動同期",
                _quickAddBlendshapeSync,
                _toggleStyle);
            _quickAddMaterialSettings = EditorGUILayout.ToggleLeft(
                "影・輪郭線を体に合わせる",
                _quickAddMaterialSettings,
                _toggleStyle);
            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("メニュー", _miniBoldLabelStyle);
            _quickAddOutfitMenu = EditorGUILayout.ToggleLeft(
                "お着替えメニューを作る",
                _quickAddOutfitMenu,
                _toggleStyle);

            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("軽くする", _miniBoldLabelStyle);
            DrawQuickOptimization();
            if (GUILayout.Button("まとめて設定を適用", _primaryButtonStyle))
            {
                ApplyQuickSetup();
            }
        }

        private void DrawPhysBoneMerge()
        {
            DrawSectionTitle("☆  PhysBone自動統合", QuickSetupAccent);
            EditorGUILayout.LabelField(
                "衣装内の同じRoot親・同じ設定のPhysBoneをAAOで統合します。元のPhysBoneは残り、Play／ビルド時に反映されます。",
                _wordWrappedMiniLabelStyle);
            bool available = ForKomadoPhysBoneMergeUtility.IsAvailable(out string error);
            if (!available) DrawReadableMessage(error, MessageType.Info);
            EditorGUILayout.LabelField("同じ組を同時に複数箇所掴むことはできなくなります。", _wordWrappedMiniLabelStyle);
            using (new EditorGUI.DisabledScope(!available || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("統合対象を確認", _secondaryButtonStyle))
                {
                    try
                    {
                        var plan = ForKomadoPhysBoneMergeUtility.Analyze(_outfitRoot, _targetAvatarRoot);
                        _physBoneReport = $"統合候補: {plan.Count}個 → {plan.Groups.Count}組\n" +
                            string.Join("\n", plan.Groups.Select(g => string.Join(" / ", g.Select(b => b.name)))) +
                            "\n対象外・登録済み:\n" + string.Join("\n", plan.Notes);
                    }
                    catch (System.Exception exception) { _physBoneReport = exception.Message; }
                }
                if (GUILayout.Button("PhysBone統合を追加", _primaryButtonStyle))
                {
                    try { _physBoneReport = ForKomadoPhysBoneMergeUtility.Apply(_outfitRoot, _targetAvatarRoot); }
                    catch (System.Exception exception) { _physBoneReport = exception.Message; }
                }
            }
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                if (GUILayout.Button("このツールのPhysBone統合を解除", _secondaryButtonStyle))
                    _physBoneReport = $"{ForKomadoPhysBoneMergeUtility.Remove(_outfitRoot)}組の統合設定を解除しました。";
            if (!string.IsNullOrEmpty(_physBoneReport))
                EditorGUILayout.LabelField(_physBoneReport, _wordWrappedMiniLabelStyle);
        }

        private void DrawCompactScaleSettings()
        {
            using (new EditorGUILayout.VerticalScope(_detailBoxStyle))
            {
                if (!_quickAddScale)
                {
                    EditorGUILayout.LabelField(
                        "OFF：適用時に、付いている大きさの設定を外します。",
                        _wordWrappedMiniLabelStyle);
                    return;
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("元のアバター", _miniLabelStyle, GUILayout.Width(70f));
                    _sourceAvatar = (ForKomadoAvatar)EditorGUILayout.EnumPopup(
                        _sourceAvatar,
                        _popupStyle,
                        GUILayout.MinWidth(72f));
                    EditorGUILayout.LabelField("→", _miniBoldLabelStyle, GUILayout.Width(15f));
                    EditorGUILayout.LabelField("着せるアバター", _miniLabelStyle, GUILayout.Width(82f));
                    _targetAvatar = (ForKomadoAvatar)EditorGUILayout.EnumPopup(
                        _targetAvatar,
                        _popupStyle,
                        GUILayout.MinWidth(72f));
                    if (GUILayout.Button("⇄", _secondaryButtonStyle, GUILayout.Width(30f)))
                    {
                        ForKomadoAvatar temporary = _sourceAvatar;
                        _sourceAvatar = _targetAvatar;
                        _targetAvatar = temporary;
                    }
                }

                float multiplier = ForKomadoAvatarScaleTable.GetMultiplier(_sourceAvatar, _targetAvatar);
                bool previewEnabled = ForKomadoAvatarScalePreview.PreviewEnabled;
                using (new EditorGUILayout.HorizontalScope())
                {
                    DrawStatusBadge($"倍率 ×{multiplier:0.0000}", BadgeKind.Success);
                    GUILayout.FlexibleSpace();
                    EditorGUILayout.LabelField("NDMF Preview", _miniBoldLabelStyle, GUILayout.Width(92f));
                    if (GUILayout.Button(
                            previewEnabled ? "● ON" : "○ OFF",
                            previewEnabled ? _previewOnButtonStyle : _previewOffButtonStyle,
                            GUILayout.Width(58f)))
                    {
                        ForKomadoAvatarScalePreview.SetPreviewEnabled(!previewEnabled);
                        SceneView.RepaintAll();
                        Repaint();
                    }
                }
            }
        }

        private void DrawBreastBlendshapeSync()
        {
            DrawSectionTitle("♥  BlendShape Sync 自動同期", BlendshapeAccent);

            EditorGUI.BeginChangeCheck();
            _bodyRenderer = DrawLabeledObjectField(
                new GUIContent("アバターBody", "LimeはBody_Base、その他はBody_baseを優先して検出"),
                _bodyRenderer,
                true);
            if (EditorGUI.EndChangeCheck())
            {
                EnsureBodyMaterialIndex();
            }

            if (GUILayout.Button("Bodyと衣装を自動検出", _secondaryButtonStyle))
            {
                AutoDetectBodyRenderer(true);
            }

            bool pairIsValid = ForKomadoBreastBlendshapeSyncUtility.TryValidateAvatarPair(
                _outfitRoot,
                _targetAvatarRoot,
                _bodyRenderer,
                out string pairValidationError);
            List<BreastBlendshapeTarget> targets = pairIsValid
                ? ForKomadoBreastBlendshapeSyncUtility.FindOutfitTargets(_outfitRoot, _bodyRenderer, _targetAvatarRoot)
                : new List<BreastBlendshapeTarget>();
            int matchingBindingCount = targets.Sum(target => target.MatchingShapeCount);

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawStatusBadge(
                    _bodyRenderer != null ? "✓ Body検出済み" : "Body未検出",
                    _bodyRenderer != null ? BadgeKind.Info : BadgeKind.Neutral);
                DrawStatusBadge(
                    $"{targets.Count}メッシュ／{matchingBindingCount} Binding",
                    targets.Count > 0 ? BadgeKind.Success : BadgeKind.Neutral);
            }

            _showBlendshapeDetails = GUILayout.Toggle(
                _showBlendshapeDetails,
                _showBlendshapeDetails ? "▲ 判定結果の詳細を閉じる" : "▼ 判定結果の詳細",
                _secondaryButtonStyle);
            if (_showBlendshapeDetails)
            {
                using (new EditorGUILayout.VerticalScope(_detailBoxStyle))
                {
                    DrawKeyValue("Body判定", _bodyRenderer != null ? _bodyRenderer.name : "未検出");
                    DrawKeyValue(
                        "衣装の対象メッシュ",
                        $"{targets.Count}個");
                    DrawKeyValue("同期するBinding", $"{matchingBindingCount}個");

                    if (_bodyRenderer != null && _bodyRenderer.sharedMesh != null)
                    {
                        DrawKeyValue("Body BlendShape", $"{_bodyRenderer.sharedMesh.blendShapeCount}個");
                    }

                    List<string> matchingNames = targets
                        .SelectMany(target => target.MatchingShapes)
                        .Select(match => string.Equals(
                                match.SourceShape,
                                match.LocalShape,
                                System.StringComparison.Ordinal)
                            ? match.LocalShape
                            : $"{match.SourceShape} → {match.LocalShape}")
                        .Distinct()
                        .ToList();
                    if (matchingNames.Count > 0)
                    {
                        const int visibleNameLimit = 24;
                        string visibleNames = string.Join(" / ", matchingNames.Take(visibleNameLimit));
                        if (matchingNames.Count > visibleNameLimit)
                        {
                            visibleNames += $" / …ほか{matchingNames.Count - visibleNameLimit}個";
                        }

                        EditorGUILayout.LabelField("同一判定したBlendShape", _miniBoldLabelStyle);
                        EditorGUILayout.LabelField(visibleNames, _wordWrappedMiniLabelStyle);
                    }

                    EditorGUILayout.LabelField(
                        _targetAvatar == ForKomadoAvatar.Lime
                            ? "Lime: Body_Base（Boby_Baseも許容）"
                            : "Chocolat／Chiffon／Plum: Body_base（Boby_baseも許容）",
                        _wordWrappedMiniLabelStyle);
                }
            }

            if (_outfitRoot != null && _targetAvatarRoot != null && _bodyRenderer != null && !pairIsValid)
            {
                DrawReadableMessage(pairValidationError, MessageType.Error);
            }

            string repairButtonText = targets.Count > 0
                ? "MA Blendshape Syncを追加／修復"
                : "一致しないMA Blendshape Syncを削除";
            using (new EditorGUI.DisabledScope(!pairIsValid))
            {
                if (GUILayout.Button(repairButtonText, _primaryButtonStyle))
                {
                    RepairBreastBlendshapeSync(targets.Count);
                }
            }

        }

        private void RemoveScaleSettings()
        {
            ForKomadoAvatarScaleSettings existing = _outfitRoot != null
                ? _outfitRoot.GetComponent<ForKomadoAvatarScaleSettings>()
                : null;
            if (existing != null)
            {
                Undo.DestroyObjectImmediate(existing);
                SceneView.RepaintAll();
                ShowNotification(new GUIContent("大きさの設定を外しました"));
            }
            else
            {
                ShowNotification(new GUIContent("大きさの設定は付いていません"));
            }
        }

        private void DrawMaterialSettings()
        {
            DrawSectionTitle("◇  影・輪郭線を体に合わせる", MaterialAccent);

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("NDMF Preview", _miniBoldLabelStyle);
                GUILayout.FlexibleSpace();
                bool previewEnabled = ForKomadoMaterialSettingsPreview.PreviewEnabled;
                if (GUILayout.Button(
                        previewEnabled ? "● ON" : "○ OFF",
                        previewEnabled ? _previewOnButtonStyle : _previewOffButtonStyle,
                        GUILayout.Width(58f)))
                {
                    ForKomadoMaterialSettingsPreview.SetPreviewEnabled(!previewEnabled);
                    SceneView.RepaintAll();
                    Repaint();
                }
            }

            Material[] bodyMaterials = _bodyRenderer != null
                ? _bodyRenderer.sharedMaterials
                : System.Array.Empty<Material>();
            EnsureBodyMaterialIndex();
            if (bodyMaterials.Length > 0)
            {
                string[] labels = bodyMaterials
                    .Select((material, index) =>
                        $"{index}: {(material != null ? material.name : "None")}")
                    .ToArray();
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("Body Material", _bodyLabelStyle, GUILayout.Width(120f));
                    _bodyMaterialIndex = EditorGUILayout.Popup(
                        _bodyMaterialIndex,
                        labels,
                        _popupStyle);
                }
            }
            else
            {
                DrawReadableMessage("アバターBodyのマテリアルを検出できません。", MessageType.Warning);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                _copyShadow = EditorGUILayout.ToggleLeft("影の設定", _copyShadow, _toggleStyle);
                _copyOutline = EditorGUILayout.ToggleLeft("輪郭線の設定", _copyOutline, _toggleStyle);
            }

            _outfitMaterials.RemoveAll(material => material == null);
            _selectedOutfitMaterials.RemoveWhere(material =>
                material == null || !_outfitMaterials.Contains(material));
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(
                    $"衣装マテリアル  {_selectedOutfitMaterials.Count}/{_outfitMaterials.Count}",
                    _miniBoldLabelStyle);
                if (GUILayout.Button("再検出", _secondaryButtonStyle, GUILayout.Width(58f)))
                {
                    RedetectOutfitMaterials();
                }

                if (GUILayout.Button("全選択", _secondaryButtonStyle, GUILayout.Width(62f)))
                {
                    _selectedOutfitMaterials.Clear();
                    foreach (Material material in _outfitMaterials)
                    {
                        _selectedOutfitMaterials.Add(material);
                    }
                }

                if (GUILayout.Button("選択解除", _secondaryButtonStyle, GUILayout.Width(62f)))
                {
                    _selectedOutfitMaterials.Clear();
                }
            }

            float listHeight = Mathf.Clamp(_outfitMaterials.Count * 21f + 4f, 42f, 135f);
            using (var scroll = new EditorGUILayout.ScrollViewScope(
                       _outfitMaterialScrollPosition,
                       _detailBoxStyle,
                       GUILayout.Height(listHeight)))
            {
                _outfitMaterialScrollPosition = scroll.scrollPosition;
                if (_outfitMaterials.Count == 0)
                {
                    EditorGUILayout.LabelField(
                        _outfitRoot == null
                            ? "衣装ルートを設定してください"
                            : "衣装マテリアルを検出できませんでした",
                        _wordWrappedMiniLabelStyle);
                }

                foreach (Material material in _outfitMaterials)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        bool selected = _selectedOutfitMaterials.Contains(material);
                        bool newSelected = EditorGUILayout.ToggleLeft(
                            material.name,
                            selected,
                            _toggleStyle);
                        if (newSelected != selected)
                        {
                            if (newSelected)
                            {
                                _selectedOutfitMaterials.Add(material);
                            }
                            else
                            {
                                _selectedOutfitMaterials.Remove(material);
                            }
                        }

                        if (GUILayout.Button("選択", _miniSelectButtonStyle, GUILayout.Width(44f)))
                        {
                            Selection.activeObject = material;
                            EditorGUIUtility.PingObject(material);
                        }
                    }
                }
            }

            Material sourceMaterial = GetSelectedBodyMaterial();
            int compatibleCount = sourceMaterial != null
                ? _selectedOutfitMaterials.Count(material =>
                    ForKomadoMaterialSettingsUtility.CountCompatibleProperties(
                        sourceMaterial,
                        material,
                        _copyShadow,
                        _copyOutline) > 0)
                : 0;
            using (new EditorGUILayout.HorizontalScope())
            {
                DrawStatusBadge(
                    $"{_selectedOutfitMaterials.Count}マテリアル選択中",
                    _selectedOutfitMaterials.Count > 0 ? BadgeKind.Info : BadgeKind.Neutral);
                DrawStatusBadge(
                    $"{compatibleCount}個に反映可能",
                    compatibleCount > 0 ? BadgeKind.Success : BadgeKind.Neutral);
            }

            _showMaterialDetails = GUILayout.Toggle(
                _showMaterialDetails,
                _showMaterialDetails ? "▲ 判定結果の詳細を閉じる" : "▼ 判定結果の詳細",
                _secondaryButtonStyle);
            if (_showMaterialDetails)
            {
                using (new EditorGUILayout.VerticalScope(_detailBoxStyle))
                {
                    DrawKeyValue("参照元", sourceMaterial != null ? sourceMaterial.name : "未検出");
                    DrawKeyValue("設定対象", $"{_selectedOutfitMaterials.Count}個");
                    DrawKeyValue("互換プロパティあり", $"{compatibleCount}個");
                    DrawKeyValue("Scene上", "共有Materialを変更しません");
                }
            }

            bool isValid = TryValidateMaterialSettings(out string validationError);
            if (_outfitRoot != null && !isValid)
            {
                DrawReadableMessage(validationError, MessageType.Warning);
            }
            else if (compatibleCount < _selectedOutfitMaterials.Count)
            {
                DrawReadableMessage(
                    "互換プロパティがないマテリアルは変更せず、そのまま使用します。",
                    MessageType.Info);
            }

            ForKomadoMaterialMatchSettings existing = _outfitRoot != null
                ? _outfitRoot.GetComponent<ForKomadoMaterialMatchSettings>()
                : null;
            using (new EditorGUI.DisabledScope(!isValid))
            {
                if (GUILayout.Button("影・輪郭線設定を追加／更新", _primaryButtonStyle))
                {
                    AddOrUpdateMaterialSettings();
                }
            }

            using (new EditorGUI.DisabledScope(existing == null))
            {
                if (GUILayout.Button("元に戻す", _secondaryButtonStyle))
                {
                    Undo.DestroyObjectImmediate(existing);
                    SceneView.RepaintAll();
                    ShowNotification(new GUIContent("影・輪郭線設定を削除しました"));
                }
            }
        }

        private void DrawOutfitMenuCreator()
        {
            DrawSectionTitle("♢  お着替えメニューを作る", MenuAccent);

            bool packageAvailable =
                ForKomadoOutfitMenuUtility.IsAvatarMenuCreatorAvailable(out string packageError);
            if (!packageAvailable)
            {
                DrawReadableMessage(packageError, MessageType.Warning);
            }

            _outfitMenuObjects.RemoveAll(gameObject => gameObject == null);
            _selectedOutfitMenuObjects.RemoveWhere(gameObject => gameObject == null);

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(
                    $"メッシュオブジェクト  {_selectedOutfitMenuObjects.Count}/{_outfitMenuObjects.Count}",
                    _miniBoldLabelStyle);
                if (GUILayout.Button("全選択", _secondaryButtonStyle, GUILayout.Width(70f)))
                {
                    _selectedOutfitMenuObjects.Clear();
                    foreach (GameObject gameObject in _outfitMenuObjects)
                    {
                        _selectedOutfitMenuObjects.Add(gameObject);
                    }
                }

                if (GUILayout.Button("選択解除", _secondaryButtonStyle, GUILayout.Width(70f)))
                {
                    _selectedOutfitMenuObjects.Clear();
                }
            }

            float listHeight = Mathf.Clamp(_outfitMenuObjects.Count * 21f + 4f, 42f, 150f);
            using (var scroll = new EditorGUILayout.ScrollViewScope(
                       _outfitMenuScrollPosition,
                       _detailBoxStyle,
                       GUILayout.Height(listHeight)))
            {
                _outfitMenuScrollPosition = scroll.scrollPosition;
                if (_outfitMenuObjects.Count == 0)
                {
                    EditorGUILayout.LabelField(
                        _outfitRoot == null
                            ? "衣装ルートを設定してください"
                            : "MeshRenderer／SkinnedMeshRendererを検出できませんでした",
                        _wordWrappedMiniLabelStyle);
                }

                foreach (GameObject gameObject in _outfitMenuObjects)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        bool selected = _selectedOutfitMenuObjects.Contains(gameObject);
                        string displayName = gameObject.activeInHierarchy
                            ? gameObject.name
                            : gameObject.name + "  （初期OFF）";
                        bool newSelected = EditorGUILayout.ToggleLeft(displayName, selected, _toggleStyle);
                        if (newSelected != selected)
                        {
                            if (newSelected)
                            {
                                _selectedOutfitMenuObjects.Add(gameObject);
                            }
                            else
                            {
                                _selectedOutfitMenuObjects.Remove(gameObject);
                            }
                        }

                        if (GUILayout.Button("選択", _miniSelectButtonStyle, GUILayout.Width(44f)))
                        {
                            Selection.activeGameObject = gameObject;
                            EditorGUIUtility.PingObject(gameObject);
                        }
                    }
                }
            }

            _generateOutfitMenuIcons = EditorGUILayout.ToggleLeft(
                "アイコンを自動で付ける",
                _generateOutfitMenuIcons,
                _toggleStyle);
            EditorGUILayout.LabelField(
                _generateOutfitMenuIcons
                    ? "アイコンが空の項目に、アップロードするときと再生するときに作って付けます（Inspectorでは空のままです）"
                    : "自動では付けません。今付いているアイコンは残ります",
                _wordWrappedMiniLabelStyle);

            ForKomadoOutfitMenuMarker existingMarker =
                ForKomadoOutfitMenuUtility.FindGeneratedMarker(_outfitRoot);
            using (new EditorGUILayout.HorizontalScope())
            {
                DrawStatusBadge(
                    existingMarker != null
                        ? $"✓ {existingMarker.GeneratedTargets.Count}項目を生成済み"
                        : $"{_selectedOutfitMenuObjects.Count}項目を選択中",
                    existingMarker != null ? BadgeKind.Success : BadgeKind.Info);
                DrawStatusBadge(
                    _generateOutfitMenuIcons ? "自動アイコン ON" : "自動アイコン OFF",
                    _generateOutfitMenuIcons ? BadgeKind.Info : BadgeKind.Neutral);
            }

            bool canCreate = packageAvailable &&
                             _targetAvatarRoot != null &&
                             _outfitRoot != null &&
                             _selectedOutfitMenuObjects.Count > 0 &&
                             _selectedOutfitMenuObjects.Count <= 64;
            using (new EditorGUI.DisabledScope(!canCreate))
            {
                if (GUILayout.Button("お着替えメニューを作成／更新", _primaryButtonStyle))
                {
                    CreateOrUpdateOutfitMenu();
                }
            }

            using (new EditorGUI.DisabledScope(existingMarker == null))
            {
                if (GUILayout.Button("生成したお着替えメニューを削除", _secondaryButtonStyle))
                {
                    DeleteOutfitMenu(existingMarker);
                }
            }
        }

        private bool LoadExistingSettings()
        {
            if (_outfitRoot == null)
            {
                return false;
            }

            ForKomadoAvatarScaleSettings settings = _outfitRoot.GetComponent<ForKomadoAvatarScaleSettings>();
            if (settings == null)
            {
                return false;
            }

            _sourceAvatar = settings.SourceAvatar;
            _targetAvatar = settings.TargetAvatar;
            _quickAddScale = true;
            return true;
        }

        private void ApplyOutfitRoot(GameObject outfitRoot)
        {
            bool rootChanged = _outfitRoot != outfitRoot;
            if (rootChanged) ResetAtlasContext();
            if (rootChanged) ResetOptimizationSelections();
            if (rootChanged) { _textureSharePlan = null; _textureShareReport = null; }
            _outfitRoot = outfitRoot;
            if (!LoadExistingSettings())
            {
                if (rootChanged)
                {
                    _quickAddScale = true;
                }

                DetectSourceAvatarFromOutfit();
            }

            RefreshOutfitMenuObjects(rootChanged);
            RefreshOutfitMaterials(rootChanged);
        }

        private void ApplyQuickSetup()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            RemoveStaleSelections();
            var errors = new List<string>();
            bool zeroMatchRemovalConfirmed = false;
            if (!TryValidateScaleTarget(out string targetError))
            {
                errors.Add(targetError);
            }
            if (errors.Count == 0 && _quickSetupOutfit)
            {
                try { ForKomadoSetupOutfitUtility.Validate(_outfitRoot, _targetAvatarRoot); }
                catch (System.Exception exception) { errors.Add("MA Setup Outfit: " + exception.Message); }
            }

            List<BreastBlendshapeTarget> blendshapeTargets = new();
            if (errors.Count == 0 && _quickAddBlendshapeSync)
            {
                if (!ForKomadoBreastBlendshapeSyncUtility.TryValidateAvatarPair(
                        _outfitRoot,
                        _targetAvatarRoot,
                        _bodyRenderer,
                        out string blendshapeError))
                {
                    errors.Add("BlendShape Sync: " + blendshapeError);
                }
                else
                {
                    blendshapeTargets = ForKomadoBreastBlendshapeSyncUtility.FindOutfitTargets(
                        _outfitRoot,
                        _bodyRenderer,
                        _targetAvatarRoot);
                    if (blendshapeTargets.Count == 0)
                    {
                        int existingSyncCount = _outfitRoot
                            .GetComponentsInChildren<ModularAvatarBlendshapeSync>(true)
                            .Length;
                        if (existingSyncCount == 0)
                        {
                            errors.Add("BlendShape Sync: Bodyと同一判定できる衣装BlendShapeがありません。");
                        }
                        else
                        {
                            zeroMatchRemovalConfirmed = EditorUtility.DisplayDialog(
                                "一致しないMA Blendshape Syncを削除",
                                $"Bodyと同一判定できるBlendShapeは0件です。\n" +
                                $"衣装ルート配下のMA Blendshape Sync {existingSyncCount}個を削除します。\n\n" +
                                "ほかのまとめて設定を変更する前に確認しています。",
                                "削除して続ける",
                                "キャンセル");
                            if (!zeroMatchRemovalConfirmed)
                            {
                                return;
                            }
                        }
                    }
                }
            }

            if (errors.Count == 0 && _quickAddMaterialSettings &&
                !TryValidateMaterialSettings(out string materialError))
            {
                errors.Add("影・輪郭線: " + materialError);
            }

            if (errors.Count == 0 && _quickAddOutfitMenu)
            {
                if (!ForKomadoOutfitMenuUtility.IsAvatarMenuCreatorAvailable(out string menuError))
                {
                    errors.Add("お着替えメニュー: " + menuError);
                }
                else if (_selectedOutfitMenuObjects.Count == 0)
                {
                    errors.Add("お着替えメニュー: 対象オブジェクトを1つ以上選択してください。");
                }
                else if (_selectedOutfitMenuObjects.Count > 64)
                {
                    errors.Add("お着替えメニュー: 作成できる項目は最大64個です。");
                }
            }

            if (errors.Count == 0 && _quickOptimizationEnabled && _quickAddPhysBoneMerge)
            {
                try { ForKomadoPhysBoneMergeUtility.Analyze(_outfitRoot, _targetAvatarRoot); }
                catch (System.Exception exception) { errors.Add("PhysBone統合: " + exception.Message); }
            }

            if (errors.Count == 0 && _quickOptimizationEnabled && _quickAddAtlas)
            {
                try
                {
                    if (!ForKomadoAtlasUtility.Available(out string atlasError))
                        throw new System.InvalidOperationException(atlasError);
                    var plan = ForKomadoAtlasUtility.Analyze(_outfitRoot, _targetAvatarRoot,
                        _atlasAutomatic ? null : _atlasSelected, _atlasSize);
                    _atlasPlan = plan;
                }
                catch (System.Exception exception) { errors.Add("アトラス化: " + exception.Message); }
            }

            try { ValidateNewOptimization(_quickOptimizationEnabled && _quickAutomaticOptimization, _quickOptimizationEnabled && _quickTextureReduction, _quickOptimizationEnabled && _quickBodyRemoval); }
            catch (System.Exception exception) { errors.Add("軽量化: " + exception.Message); }

            if (errors.Count > 0)
            {
                EditorUtility.DisplayDialog(
                    "まとめて設定を確認してください",
                    string.Join("\n\n", errors),
                    "OK");
                return;
            }

            if (!ConfirmOptimization(_quickOptimizationEnabled && _quickTextureReduction, _quickOptimizationEnabled && _quickBodyRemoval)) return;
            Undo.IncrementCurrentGroup();
            int batchUndoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Apply for こまど Outfit Settings");
            int appliedCount = 0;
            try
            {
                if (_quickSetupOutfit)
                {
                    ForKomadoSetupOutfitUtility.Apply(_outfitRoot, _targetAvatarRoot);
                    appliedCount++;
                }
                if (_quickAddScale)
                {
                    AddOrUpdateSettings();
                    appliedCount++;
                }
                else
                {
                    if (_outfitRoot.GetComponent<ForKomadoAvatarScaleSettings>() != null) appliedCount++;
                    RemoveScaleSettings();
                }

                if (_quickAddBlendshapeSync)
                {
                    if (!RepairBreastBlendshapeSync(
                            blendshapeTargets.Count,
                            zeroMatchRemovalConfirmed))
                    {
                        RevertQuickSetup(batchUndoGroup);
                        return;
                    }

                    appliedCount++;
                }

                if (_quickAddMaterialSettings)
                {
                    AddOrUpdateMaterialSettings();
                    appliedCount++;
                }

                if (_quickOptimizationEnabled && _quickAddAtlas)
                {
                    var atlasPlan = ForKomadoAtlasUtility.Analyze(_outfitRoot, _targetAvatarRoot,
                        _atlasAutomatic ? null : _atlasSelected, _atlasSize);
                    _atlasReport = ForKomadoAtlasUtility.Apply(_outfitRoot, _targetAvatarRoot,
                        _atlasAutomatic ? null : _atlasSelected, _atlasSize);
                    _atlasPlan = atlasPlan;
                    if (atlasPlan.Groups.Count > 0) appliedCount++;
                }

                if (_quickAddOutfitMenu)
                {
                    if (!CreateOrUpdateOutfitMenu())
                    {
                        RevertQuickSetup(batchUndoGroup);
                        return;
                    }

                    appliedCount++;
                }

                // Menu creation must precede analysis: newly generated toggles can make a bone unsafe to merge.
                if (_quickOptimizationEnabled && _quickAddPhysBoneMerge)
                {
                    var physBonePlan = ForKomadoPhysBoneMergeUtility.Analyze(_outfitRoot, _targetAvatarRoot);
                    _physBoneReport = ForKomadoPhysBoneMergeUtility.Apply(_outfitRoot, _targetAvatarRoot);
                    if (physBonePlan.Groups.Count > 0) appliedCount++;
                }

                if (_quickOptimizationEnabled && _quickAddTextureShare)
                {
                    ForKomadoTextureShareUtility.Configure(_targetAvatarRoot);
                    appliedCount++;
                }

                if (_quickOptimizationEnabled)
                {
                    ApplyNewOptimization(_quickAutomaticOptimization, _quickTextureReduction, _quickOptimizationReport, _quickBodyRemoval);
                    appliedCount += (_quickAutomaticOptimization ? 1 : 0) + (_quickTextureReduction ? 1 : 0) + (_quickOptimizationReport ? 1 : 0) + (_quickBodyRemoval ? 1 : 0);
                }
                Selection.activeGameObject = _outfitRoot;
                Undo.CollapseUndoOperations(batchUndoGroup);
                ShowNotification(new GUIContent(appliedCount > 0 ? $"{appliedCount}機能の設定を変更しました" : "変更対象の設定はありませんでした"));
            }
            catch (System.Exception exception)
            {
                RevertQuickSetup(batchUndoGroup);
                EditorUtility.DisplayDialog(
                    "まとめて設定",
                    $"設定中にエラーが発生しました。\n\n{exception.Message}",
                    "OK");
            }
        }

        private void RemoveStaleSelections()
        {
            _outfitMaterials.RemoveAll(material => material == null);
            _selectedOutfitMaterials.RemoveWhere(material =>
                material == null || !_outfitMaterials.Contains(material));

            _outfitMenuObjects.RemoveAll(gameObject => gameObject == null);
            _selectedOutfitMenuObjects.RemoveWhere(gameObject =>
                gameObject == null || !_outfitMenuObjects.Contains(gameObject));
        }

        private static void RevertQuickSetup(int undoGroup)
        {
            try
            {
                Undo.RevertAllDownToGroup(undoGroup);
            }
            catch (System.Exception exception)
            {
                Debug.LogError($"まとめて設定のScene変更を元に戻せませんでした:\n{exception}");
            }
        }

        private void RefreshOutfitMaterials(bool selectAllForNewRoot)
        {
            var previousSelection = new HashSet<Material>(_selectedOutfitMaterials);
            _outfitMaterials = ForKomadoMaterialSettingsUtility.FindOutfitMaterials(_outfitRoot);
            _selectedOutfitMaterials.Clear();

            ForKomadoMaterialMatchSettings existing = _outfitRoot != null
                ? _outfitRoot.GetComponent<ForKomadoMaterialMatchSettings>()
                : null;
            if (existing != null)
            {
                if (existing.BodyRenderer != null)
                {
                    _bodyRenderer = existing.BodyRenderer;
                }

                _bodyMaterialIndex = existing.SourceMaterialIndex;
                _copyShadow = existing.CopyShadow;
                _copyOutline = existing.CopyOutline;
                foreach (Material material in existing.TargetMaterials)
                {
                    if (material != null && _outfitMaterials.Contains(material))
                    {
                        _selectedOutfitMaterials.Add(material);
                    }
                }

                EnsureBodyMaterialIndex();
                return;
            }

            if (!selectAllForNewRoot && previousSelection.Count > 0)
            {
                foreach (Material material in previousSelection)
                {
                    if (_outfitMaterials.Contains(material))
                    {
                        _selectedOutfitMaterials.Add(material);
                    }
                }
            }
            else
            {
                foreach (Material material in _outfitMaterials)
                {
                    _selectedOutfitMaterials.Add(material);
                }
            }

            EnsureBodyMaterialIndex();
        }

        private void RedetectOutfitMaterials()
        {
            var previousSelection = new HashSet<Material>(_selectedOutfitMaterials);
            _outfitMaterials = ForKomadoMaterialSettingsUtility.FindOutfitMaterials(_outfitRoot);
            _selectedOutfitMaterials.Clear();
            foreach (Material material in previousSelection)
            {
                if (material != null && _outfitMaterials.Contains(material))
                {
                    _selectedOutfitMaterials.Add(material);
                }
            }
        }

        private void RefreshOutfitMenuObjects(bool selectAllForNewRoot)
        {
            var previousSelection = new HashSet<GameObject>(_selectedOutfitMenuObjects);
            _outfitMenuObjects = ForKomadoOutfitMenuUtility.FindMeshObjects(_outfitRoot);
            _selectedOutfitMenuObjects.Clear();

            ForKomadoOutfitMenuMarker marker =
                ForKomadoOutfitMenuUtility.FindGeneratedMarker(_outfitRoot);
            if (marker != null)
            {
                foreach (GameObject target in marker.GeneratedTargets)
                {
                    if (target != null && _outfitMenuObjects.Contains(target))
                    {
                        _selectedOutfitMenuObjects.Add(target);
                    }
                }

                return;
            }

            if (!selectAllForNewRoot && previousSelection.Count > 0)
            {
                foreach (GameObject target in previousSelection)
                {
                    if (_outfitMenuObjects.Contains(target))
                    {
                        _selectedOutfitMenuObjects.Add(target);
                    }
                }
            }
            else
            {
                foreach (GameObject target in _outfitMenuObjects)
                {
                    _selectedOutfitMenuObjects.Add(target);
                }
            }
        }

        private bool CreateOrUpdateOutfitMenu()
        {
            try
            {
                List<GameObject> selectedTargets = _outfitMenuObjects
                    .Where(_selectedOutfitMenuObjects.Contains)
                    .ToList();
                ForKomadoOutfitMenuResult result = ForKomadoOutfitMenuUtility.CreateOrUpdate(
                    _targetAvatarRoot,
                    _outfitRoot,
                    selectedTargets,
                    _generateOutfitMenuIcons);
                RefreshOutfitMenuObjects(false);
                string iconStatus = result.RendersIconsOnBuild ? "／アイコンはビルド時に付きます" : "";
                ShowNotification(new GUIContent(
                    $"お着替えメニュー {result.ToggleCount}項目を作成しました{iconStatus}"));
                Debug.Log(
                    $"[ForKomado Outfit] お着替えメニューを作成しました: " +
                    $"{result.ToggleCount}項目{iconStatus}",
                    result.MenuRoot);
                return true;
            }
            catch (System.Exception exception)
            {
                EditorUtility.DisplayDialog(
                    "お着替えメニューの作成",
                    exception.Message,
                    "OK");
                return false;
            }
        }

        private void DeleteOutfitMenu(ForKomadoOutfitMenuMarker marker)
        {
            if (marker == null)
            {
                return;
            }

            bool deleteIcons = false;
            if (string.IsNullOrEmpty(marker.IconAssetFolder))
            {
                if (!EditorUtility.DisplayDialog(
                        "生成したお着替えメニューを削除",
                        "ツールが生成したメニュー階層を削除します。\n\n" +
                        "Scene上の衣装メッシュは変更しません。",
                        "削除",
                        "キャンセル"))
                {
                    return;
                }
            }
            else
            {
                int choice = EditorUtility.DisplayDialogComplex(
                    "生成したお着替えメニューを削除",
                    "ツールが生成したメニュー階層を削除します。\n" +
                    "以前のバージョンが保存したアイコンも、一緒に削除できます。\n\n" +
                    "Scene上の衣装メッシュは変更しません。",
                    "メニューとアイコンを削除",
                    "キャンセル",
                    "メニューだけ削除");
                if (choice == 1)
                {
                    return;
                }

                deleteIcons = choice == 0;
            }

            if (ForKomadoOutfitMenuUtility.DeleteGeneratedMenu(_outfitRoot, deleteIcons))
            {
                RefreshOutfitMenuObjects(true);
                Selection.activeGameObject = _outfitRoot;
                ShowNotification(new GUIContent("生成したお着替えメニューを削除しました"));
            }
        }

        private bool DetectSourceAvatarFromOutfit()
        {
            if (_outfitRoot == null)
            {
                return false;
            }

            if (ForKomadoAvatarScaleTable.TryDetectText(_outfitRoot.name, out ForKomadoAvatar detected))
            {
                _sourceAvatar = detected;
                return true;
            }

            GameObject prefabSource = PrefabUtility.GetCorrespondingObjectFromSource(_outfitRoot);
            if (prefabSource != null &&
                ForKomadoAvatarScaleTable.TryDetectText(prefabSource.name, out detected))
            {
                _sourceAvatar = detected;
                return true;
            }

            string prefabPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(_outfitRoot);
            if (string.IsNullOrWhiteSpace(prefabPath))
            {
                return false;
            }

            string[] pathSegments = prefabPath.Split('/');
            for (int index = pathSegments.Length - 1; index >= 0; index--)
            {
                if (ForKomadoAvatarScaleTable.TryDetectText(pathSegments[index], out detected))
                {
                    _sourceAvatar = detected;
                    return true;
                }
            }

            return false;
        }

        private void DetectTargetAvatarFromRoot()
        {
            if (ForKomadoAvatarScaleTable.TryDetect(_targetAvatarRoot, out ForKomadoAvatar detected))
            {
                _targetAvatar = detected;
            }

            AutoDetectBodyRenderer(false);
        }

        private void AddOrUpdateSettings()
        {
            if (!TryValidateScaleTarget(out string validationError))
            {
                EditorUtility.DisplayDialog("大きさを合わせる", validationError, "OK");
                return;
            }

            ForKomadoAvatarScaleSettings settings = _outfitRoot.GetComponent<ForKomadoAvatarScaleSettings>();
            if (settings == null)
            {
                settings = Undo.AddComponent<ForKomadoAvatarScaleSettings>(_outfitRoot);
            }

            Undo.RecordObject(settings, "Configure ForKomado Avatar Scale");
            settings.SourceAvatar = _sourceAvatar;
            settings.TargetAvatar = _targetAvatar;
            EditorUtility.SetDirty(settings);
            PrefabUtility.RecordPrefabInstancePropertyModifications(settings);

            Selection.activeObject = settings;
            ShowNotification(new GUIContent($"大きさを合わせました ×{settings.Multiplier:0.0000}"));
        }

        private void AddOrUpdateMaterialSettings()
        {
            if (!TryValidateMaterialSettings(out string validationError))
            {
                EditorUtility.DisplayDialog("影・輪郭線を体に合わせる", validationError, "OK");
                return;
            }

            ForKomadoMaterialMatchSettings settings =
                _outfitRoot.GetComponent<ForKomadoMaterialMatchSettings>();
            if (settings == null)
            {
                settings = Undo.AddComponent<ForKomadoMaterialMatchSettings>(_outfitRoot);
            }

            Undo.RecordObject(settings, "Configure ForKomado Material Settings");
            settings.BodyRenderer = _bodyRenderer;
            settings.SourceMaterialIndex = _bodyMaterialIndex;
            settings.CopyShadow = _copyShadow;
            settings.CopyOutline = _copyOutline;
            settings.TargetMaterials.Clear();
            foreach (Material material in _outfitMaterials.Where(_selectedOutfitMaterials.Contains))
            {
                settings.TargetMaterials.Add(material);
            }

            EditorUtility.SetDirty(settings);
            PrefabUtility.RecordPrefabInstancePropertyModifications(settings);
            SceneView.RepaintAll();
            ShowNotification(new GUIContent($"影・輪郭線 {settings.TargetMaterials.Count}マテリアル"));
        }

        private bool TryValidateMaterialSettings(out string errorMessage)
        {
            if (!TryValidateScaleTarget(out errorMessage))
            {
                return false;
            }

            if (!ForKomadoBreastBlendshapeSyncUtility.TryValidateAvatarPair(
                    _outfitRoot,
                    _targetAvatarRoot,
                    _bodyRenderer,
                    out errorMessage))
            {
                return false;
            }

            Material source = GetSelectedBodyMaterial();
            if (source == null)
            {
                errorMessage = "参照するBodyマテリアルを選択してください。";
                return false;
            }

            if (!_copyShadow && !_copyOutline)
            {
                errorMessage = "影の設定または輪郭線の設定を1つ以上有効にしてください。";
                return false;
            }

            if (_selectedOutfitMaterials.Count == 0)
            {
                errorMessage = "設定を適用する衣装マテリアルを1つ以上選択してください。";
                return false;
            }

            bool hasCompatibleMaterial = _selectedOutfitMaterials.Any(material =>
                ForKomadoMaterialSettingsUtility.CountCompatibleProperties(
                    source,
                    material,
                    _copyShadow,
                    _copyOutline) > 0);
            if (!hasCompatibleMaterial)
            {
                errorMessage =
                    "選択した衣装マテリアルに互換性のある影・輪郭線プロパティがありません。";
                return false;
            }

            errorMessage = null;
            return true;
        }

        private Material GetSelectedBodyMaterial()
        {
            if (_bodyRenderer == null)
            {
                return null;
            }

            Material[] materials = _bodyRenderer.sharedMaterials;
            return _bodyMaterialIndex >= 0 && _bodyMaterialIndex < materials.Length
                ? materials[_bodyMaterialIndex]
                : null;
        }

        private void EnsureBodyMaterialIndex()
        {
            int materialCount = _bodyRenderer != null
                ? _bodyRenderer.sharedMaterials.Length
                : 0;
            _bodyMaterialIndex = materialCount > 0
                ? Mathf.Clamp(_bodyMaterialIndex, 0, materialCount - 1)
                : 0;
        }

        private bool TryValidateScaleTarget(out string errorMessage)
        {
            if (_outfitRoot == null)
            {
                errorMessage = "衣装ルートを設定してください。";
                return false;
            }

            if (_targetAvatarRoot == null)
            {
                errorMessage = "着せるアバターを設定してください。";
                return false;
            }

            if (EditorUtility.IsPersistent(_outfitRoot) ||
                EditorUtility.IsPersistent(_targetAvatarRoot) ||
                !_outfitRoot.scene.IsValid() ||
                !_outfitRoot.scene.isLoaded ||
                !_targetAvatarRoot.scene.IsValid() ||
                !_targetAvatarRoot.scene.isLoaded)
            {
                errorMessage =
                    "ProjectビューのPrefabアセットには設定できません。" +
                    "通常のScene Hierarchyに配置したアバターと衣装を指定してください。";
                return false;
            }

            PrefabStage prefabStage = PrefabStageUtility.GetCurrentPrefabStage();
            if (prefabStage != null &&
                (_outfitRoot.scene == prefabStage.scene ||
                 _targetAvatarRoot.scene == prefabStage.scene))
            {
                errorMessage =
                    "Prefab Modeでは変換できません。通常のScene Hierarchyに配置したアバターと衣装を指定してください。";
                return false;
            }

            Transform detectedAvatarRoot = RuntimeUtil.FindAvatarInParents(_targetAvatarRoot.transform);
            if (detectedAvatarRoot == null || detectedAvatarRoot.gameObject != _targetAvatarRoot)
            {
                errorMessage = "着せるアバターにはAvatar Descriptorが付いたルートを指定してください。";
                return false;
            }

            Transform outfitAvatarRoot = RuntimeUtil.FindAvatarInParents(_outfitRoot.transform);
            if (_outfitRoot == _targetAvatarRoot ||
                outfitAvatarRoot == null ||
                outfitAvatarRoot.gameObject != _targetAvatarRoot)
            {
                errorMessage = "衣装ルートは着せるアバターの子階層から選んでください。";
                return false;
            }

            errorMessage = null;
            return true;
        }

        private void AutoDetectBodyRenderer(bool notify)
        {
            _bodyRenderer = null;
            if (ForKomadoBreastBlendshapeSyncUtility.TryFindBodyRenderer(
                    _targetAvatarRoot,
                    _outfitRoot,
                    _targetAvatar,
                    out SkinnedMeshRenderer detected,
                    out _,
                    out _))
            {
                _bodyRenderer = detected;
                EnsureBodyMaterialIndex();
                if (notify)
                {
                    ShowNotification(new GUIContent($"Body: {detected.name}"));
                }
            }
            else if (notify)
            {
                ShowNotification(new GUIContent("Bodyメッシュを検出できませんでした"));
            }
        }

        private bool RepairBreastBlendshapeSync(
            int matchingTargetCount,
            bool zeroMatchRemovalConfirmed = false)
        {
            try
            {
                if (matchingTargetCount == 0 && !zeroMatchRemovalConfirmed)
                {
                    int existingSyncCount = _outfitRoot
                        .GetComponentsInChildren<ModularAvatarBlendshapeSync>(true)
                        .Length;
                    if (existingSyncCount == 0)
                    {
                        ShowNotification(new GUIContent("削除対象のMA Blendshape Syncはありません"));
                        return true;
                    }

                    bool confirmed = EditorUtility.DisplayDialog(
                        "一致しないMA Blendshape Syncを削除",
                        $"Bodyと同一判定できるBlendShapeは0件です。\n" +
                        $"衣装ルート配下のMA Blendshape Sync {existingSyncCount}個を削除します。\n\n" +
                        "この操作はUnityのUndoで元に戻せます。",
                        "削除する",
                        "キャンセル");
                    if (!confirmed)
                    {
                        return false;
                    }
                }

                BreastBlendshapeRepairResult result =
                    ForKomadoBreastBlendshapeSyncUtility.Repair(
                        _outfitRoot,
                        _targetAvatarRoot,
                        _bodyRenderer);
                ShowNotification(new GUIContent(result.ToString()));
                Debug.Log($"[ForKomado Scale] MA Blendshape Sync: {result}", _outfitRoot);
                return true;
            }
            catch (System.Exception exception)
            {
                EditorUtility.DisplayDialog("MA Blendshape Sync 自動追加／修復", exception.Message, "OK");
                return false;
            }
        }

        private enum BadgeKind
        {
            Success,
            Info,
            Neutral
        }

        private void DrawSectionTitle(string title, Color accent)
        {
            Rect rect = EditorGUILayout.GetControlRect(false, 24f);
            EditorGUI.DrawRect(
                new Rect(rect.x, rect.y + 3f, 5f, rect.height - 6f),
                accent);
            GUI.Label(
                new Rect(rect.x + 12f, rect.y, rect.width - 12f, rect.height),
                title,
                _sectionTitleStyle);
        }

        private void DrawStatusBadge(string text, BadgeKind kind)
        {
            GUIStyle style = kind == BadgeKind.Success
                ? _badgeSuccessStyle
                : kind == BadgeKind.Info
                    ? _badgeInfoStyle
                    : _badgeNeutralStyle;
            GUILayout.Label(
                text,
                style,
                GUILayout.ExpandWidth(false),
                GUILayout.Height(21f));
            GUILayout.Space(3f);
        }

        private T DrawLabeledObjectField<T>(GUIContent label, T value, bool allowSceneObjects)
            where T : Object
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(label, _bodyLabelStyle, GUILayout.Width(120f));
                return (T)EditorGUILayout.ObjectField(value, typeof(T), allowSceneObjects);
            }
        }

        private void DrawKeyValue(string label, string value)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(label, _bodyLabelStyle, GUILayout.Width(150f));
                EditorGUILayout.LabelField(value, _bodyLabelStyle);
            }
        }

        private void DrawReadableMessage(string message, MessageType messageType)
        {
            GUIStyle style = messageType == MessageType.Error
                ? _errorBoxStyle
                : messageType == MessageType.Warning
                    ? _warningBoxStyle
                    : _detailBoxStyle;
            GUILayout.Label(message, style);
        }

        private void EnsureStyles()
        {
            bool complete = _pageStyle != null &&
                            _headerStyle != null &&
                            _headerTitleStyle != null &&
                            _headerSubtitleStyle != null &&
                            _sectionStyle != null &&
                            _sectionTitleStyle != null &&
                            _bodyLabelStyle != null &&
                            _miniLabelStyle != null &&
                            _miniBoldLabelStyle != null &&
                            _wordWrappedMiniLabelStyle != null &&
                            _detailBoxStyle != null &&
                            _warningBoxStyle != null &&
                            _errorBoxStyle != null &&
                            _toggleStyle != null &&
                            _popupStyle != null &&
                            _miniSelectButtonStyle != null &&
                            _primaryButtonStyle != null &&
                            _secondaryButtonStyle != null &&
                            _previewOnButtonStyle != null &&
                            _previewOffButtonStyle != null &&
                            _badgeSuccessStyle != null &&
                            _badgeInfoStyle != null &&
                            _badgeNeutralStyle != null &&
                            _pageTexture != null &&
                            _headerTexture != null &&
                            _sectionTexture != null &&
                            _detailTexture != null &&
                            _warningTexture != null &&
                            _errorTexture != null &&
                            _primaryTexture != null &&
                            _primaryHoverTexture != null &&
                            _secondaryTexture != null &&
                            _secondaryHoverTexture != null &&
                            _previewOnTexture != null &&
                            _previewOffTexture != null &&
                            _badgeSuccessTexture != null &&
                            _badgeInfoTexture != null &&
                            _badgeNeutralTexture != null;

            if (!complete)
            {
                ReleaseStyles();
                InitializeStyles();
            }
        }

        private void InitializeStyles()
        {
            _pageTexture = MakeTexture(new Color32(255, 247, 251, 255));
            _headerTexture = MakeRoundedPanelTexture(
                new Color32(241, 128, 178, 255),
                new Color32(190, 153, 231, 255),
                new Color32(255, 224, 241, 255),
                new Color32(128, 63, 103, 55),
                48,
                12);
            _sectionTexture = MakeRoundedPanelTexture(
                new Color32(255, 253, 254, 255),
                new Color32(255, 247, 252, 255),
                new Color32(247, 205, 226, 255),
                new Color32(178, 105, 144, 36));
            _detailTexture = MakeRoundedPanelTexture(
                new Color32(255, 255, 255, 255),
                new Color32(250, 246, 255, 255),
                new Color32(222, 208, 242, 255),
                new Color32(113, 90, 154, 24));
            _warningTexture = MakeRoundedPanelTexture(
                new Color32(255, 250, 226, 255),
                new Color32(255, 245, 207, 255),
                new Color32(236, 199, 111, 255),
                new Color32(132, 97, 24, 25));
            _errorTexture = MakeRoundedPanelTexture(
                new Color32(255, 240, 244, 255),
                new Color32(255, 226, 235, 255),
                new Color32(235, 154, 178, 255),
                new Color32(137, 52, 79, 28));
            _primaryTexture = MakeRoundedPanelTexture(
                new Color32(235, 91, 153, 255),
                new Color32(210, 70, 135, 255),
                new Color32(255, 177, 212, 255),
                new Color32(124, 45, 82, 45));
            _primaryHoverTexture = MakeRoundedPanelTexture(
                new Color32(246, 121, 174, 255),
                new Color32(224, 83, 148, 255),
                new Color32(255, 211, 231, 255),
                new Color32(124, 45, 82, 45));
            _secondaryTexture = MakeRoundedPanelTexture(
                new Color32(255, 235, 246, 255),
                new Color32(248, 215, 234, 255),
                new Color32(239, 183, 213, 255),
                new Color32(126, 68, 99, 25));
            _secondaryHoverTexture = MakeRoundedPanelTexture(
                new Color32(255, 245, 251, 255),
                new Color32(252, 226, 241, 255),
                new Color32(232, 155, 197, 255),
                new Color32(126, 68, 99, 30));
            _previewOnTexture = MakeRoundedPanelTexture(
                new Color32(112, 204, 169, 255),
                new Color32(72, 170, 138, 255),
                new Color32(180, 238, 216, 255),
                new Color32(38, 104, 82, 35));
            _previewOffTexture = MakeRoundedPanelTexture(
                new Color32(205, 194, 203, 255),
                new Color32(174, 159, 170, 255),
                new Color32(231, 222, 229, 255),
                new Color32(76, 60, 70, 25));
            _badgeSuccessTexture = MakeRoundedPanelTexture(
                new Color32(222, 250, 239, 255),
                new Color32(206, 242, 228, 255),
                new Color32(145, 215, 190, 255),
                new Color32(58, 122, 101, 18),
                24,
                9);
            _badgeInfoTexture = MakeRoundedPanelTexture(
                new Color32(239, 231, 255, 255),
                new Color32(229, 219, 251, 255),
                new Color32(190, 169, 229, 255),
                new Color32(90, 65, 137, 18),
                24,
                9);
            _badgeNeutralTexture = MakeRoundedPanelTexture(
                new Color32(255, 245, 250, 255),
                new Color32(250, 235, 244, 255),
                new Color32(228, 199, 216, 255),
                new Color32(95, 64, 81, 15),
                24,
                9);
            _headerTitleFont = CreateCuteTitleFont();

            _pageStyle = new GUIStyle
            {
                normal = { background = _pageTexture },
                padding = new RectOffset(10, 10, 9, 12)
            };

            _headerStyle = new GUIStyle
            {
                normal = { background = _headerTexture },
                border = new RectOffset(14, 14, 14, 14),
                padding = new RectOffset(12, 12, 10, 11),
                margin = new RectOffset(1, 1, 1, 2)
            };

            _headerTitleStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                font = _headerTitleFont != null ? _headerTitleFont : EditorStyles.boldLabel.font,
                fontSize = 25,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = Color.white }
            };

            _headerSubtitleStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                fontSize = 12,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color32(255, 245, 250, 255) }
            };

            _sectionStyle = new GUIStyle
            {
                normal = { background = _sectionTexture },
                border = new RectOffset(11, 11, 11, 11),
                padding = new RectOffset(12, 12, 9, 11),
                margin = new RectOffset(1, 1, 0, 1)
            };

            _sectionTitleStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = new Color32(156, 42, 98, 255) },
                margin = new RectOffset(0, 0, 0, 3)
            };

            Color bodyTextColor = new Color32(78, 25, 53, 255);
            Color secondaryTextColor = new Color32(104, 42, 73, 255);
            Color inputTextColor = EditorGUIUtility.isProSkin
                ? new Color32(255, 245, 250, 255)
                : bodyTextColor;

            _bodyLabelStyle = new GUIStyle(EditorStyles.label)
            {
                fontSize = 12,
                normal = { textColor = bodyTextColor },
                hover = { textColor = bodyTextColor },
                active = { textColor = bodyTextColor },
                focused = { textColor = bodyTextColor }
            };

            _miniLabelStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                normal = { textColor = secondaryTextColor },
                hover = { textColor = secondaryTextColor },
                active = { textColor = secondaryTextColor },
                focused = { textColor = secondaryTextColor }
            };

            _miniBoldLabelStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                normal = { textColor = bodyTextColor },
                hover = { textColor = bodyTextColor },
                active = { textColor = bodyTextColor },
                focused = { textColor = bodyTextColor }
            };

            _wordWrappedMiniLabelStyle = new GUIStyle(EditorStyles.wordWrappedMiniLabel)
            {
                normal = { textColor = secondaryTextColor },
                hover = { textColor = secondaryTextColor },
                active = { textColor = secondaryTextColor },
                focused = { textColor = secondaryTextColor }
            };

            _detailBoxStyle = CreateReadableBoxStyle(_detailTexture, bodyTextColor);
            _warningBoxStyle = CreateReadableBoxStyle(_warningTexture, new Color32(91, 57, 0, 255));
            _errorBoxStyle = CreateReadableBoxStyle(_errorTexture, new Color32(124, 25, 45, 255));

            // ToggleLeft draws its checkbox separately; this style is only for the label.
            _toggleStyle = new GUIStyle(EditorStyles.label)
            {
                fontSize = 12,
                normal = { textColor = bodyTextColor },
                hover = { textColor = new Color32(140, 42, 91, 255) },
                active = { textColor = new Color32(140, 42, 91, 255) },
                focused = { textColor = bodyTextColor },
                onNormal = { textColor = bodyTextColor },
                onHover = { textColor = new Color32(140, 42, 91, 255) },
                onActive = { textColor = new Color32(140, 42, 91, 255) },
                onFocused = { textColor = bodyTextColor }
            };

            _popupStyle = new GUIStyle(EditorStyles.popup)
            {
                normal = { textColor = inputTextColor },
                hover = { textColor = Color.white },
                active = { textColor = Color.white },
                focused = { textColor = inputTextColor }
            };

            _primaryButtonStyle = new GUIStyle(EditorStyles.miniButton)
            {
                fixedHeight = 30f,
                border = new RectOffset(10, 10, 10, 10),
                fontStyle = FontStyle.Bold,
                fontSize = 12,
                normal = { background = _primaryTexture, textColor = Color.white },
                hover = { background = _primaryHoverTexture, textColor = Color.white },
                active = { background = _primaryHoverTexture, textColor = Color.white },
                focused = { background = _primaryTexture, textColor = Color.white }
            };

            _secondaryButtonStyle = new GUIStyle(EditorStyles.miniButton)
            {
                fixedHeight = 21f,
                border = new RectOffset(8, 8, 8, 8),
                normal = { background = _secondaryTexture, textColor = new Color32(105, 40, 73, 255) },
                hover = { background = _secondaryHoverTexture, textColor = new Color32(105, 40, 73, 255) },
                active = { background = _secondaryHoverTexture, textColor = new Color32(105, 40, 73, 255) },
                focused = { background = _secondaryTexture, textColor = new Color32(105, 40, 73, 255) }
            };

            _miniSelectButtonStyle = new GUIStyle(_secondaryButtonStyle)
            {
                fixedHeight = 19f,
                fontSize = 10
            };

            _previewOnButtonStyle = new GUIStyle(EditorStyles.miniButton)
            {
                fixedHeight = 19f,
                border = new RectOffset(9, 9, 9, 9),
                fontSize = 10,
                fontStyle = FontStyle.Bold,
                normal = { background = _previewOnTexture, textColor = Color.white },
                hover = { background = _previewOnTexture, textColor = Color.white },
                active = { background = _previewOnTexture, textColor = Color.white },
                focused = { background = _previewOnTexture, textColor = Color.white }
            };

            _previewOffButtonStyle = new GUIStyle(_previewOnButtonStyle)
            {
                normal = { background = _previewOffTexture, textColor = Color.white },
                hover = { background = _previewOffTexture, textColor = Color.white },
                active = { background = _previewOffTexture, textColor = Color.white },
                focused = { background = _previewOffTexture, textColor = Color.white }
            };

            _badgeSuccessStyle = CreateBadgeStyle(
                _badgeSuccessTexture,
                new Color32(42, 111, 87, 255));
            _badgeInfoStyle = CreateBadgeStyle(
                _badgeInfoTexture,
                new Color32(91, 67, 139, 255));
            _badgeNeutralStyle = CreateBadgeStyle(
                _badgeNeutralTexture,
                new Color32(118, 80, 101, 255));

        }

        private static Font CreateCuteTitleFont()
        {
            string[] preferredFonts =
            {
                "HGS創英角ﾎﾟｯﾌﾟ体",
                "HG創英角ポップ体",
                "UD デジタル 教科書体 NP-B",
                "BIZ UDPGothic",
                "Yu Gothic UI"
            };

            var installedFonts = new HashSet<string>(
                Font.GetOSInstalledFontNames(),
                System.StringComparer.OrdinalIgnoreCase);
            foreach (string fontName in preferredFonts.Where(installedFonts.Contains))
            {
                Font candidate = Font.CreateDynamicFontFromOSFont(fontName, 24);
                if (candidate == null)
                {
                    continue;
                }

                candidate.hideFlags = HideFlags.HideAndDontSave;
                if (candidate.HasCharacter('★'))
                {
                    return candidate;
                }

                DestroyImmediate(candidate);
            }

            return null;
        }

        private static Texture2D MakeTexture(Color color)
        {
            var texture = new Texture2D(1, 1)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            texture.SetPixel(0, 0, color);
            texture.Apply();
            return texture;
        }

        private static Texture2D MakeRoundedPanelTexture(
            Color topColor,
            Color bottomColor,
            Color borderColor,
            Color shadowColor,
            int size = 32,
            int radius = 8)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            float mainLeft = 2f;
            float mainBottom = 3f;
            float mainRight = size - 2f;
            float mainTop = size - 1f;
            float shadowLeft = 3f;
            float shadowBottom = 1f;
            float shadowRight = size - 1f;
            float shadowTop = size - 3f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float pixelX = x + 0.5f;
                    float pixelY = y + 0.5f;
                    bool insideMain = IsInsideRoundedRect(
                        pixelX,
                        pixelY,
                        mainLeft,
                        mainBottom,
                        mainRight,
                        mainTop,
                        radius);
                    bool insideInner = IsInsideRoundedRect(
                        pixelX,
                        pixelY,
                        mainLeft + 1f,
                        mainBottom + 1f,
                        mainRight - 1f,
                        mainTop - 1f,
                        Mathf.Max(1f, radius - 1f));
                    bool insideShadow = IsInsideRoundedRect(
                        pixelX,
                        pixelY,
                        shadowLeft,
                        shadowBottom,
                        shadowRight,
                        shadowTop,
                        radius);

                    Color pixel = Color.clear;
                    if (insideMain)
                    {
                        float gradient = Mathf.InverseLerp(mainBottom, mainTop, pixelY);
                        pixel = insideInner
                            ? Color.Lerp(bottomColor, topColor, gradient)
                            : borderColor;
                    }
                    else if (insideShadow)
                    {
                        pixel = shadowColor;
                    }

                    texture.SetPixel(x, y, pixel);
                }
            }

            texture.Apply(false, false);
            return texture;
        }

        private static bool IsInsideRoundedRect(
            float x,
            float y,
            float left,
            float bottom,
            float right,
            float top,
            float radius)
        {
            if (x < left || x > right || y < bottom || y > top)
            {
                return false;
            }

            float nearestX = Mathf.Clamp(x, left + radius, right - radius);
            float nearestY = Mathf.Clamp(y, bottom + radius, top - radius);
            float deltaX = x - nearestX;
            float deltaY = y - nearestY;
            return deltaX * deltaX + deltaY * deltaY <= radius * radius;
        }

        private static GUIStyle CreateBadgeStyle(Texture2D background, Color textColor)
        {
            return new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 10,
                border = new RectOffset(9, 9, 9, 9),
                padding = new RectOffset(8, 8, 2, 2),
                margin = new RectOffset(0, 0, 1, 2),
                normal = { background = background, textColor = textColor },
                hover = { background = background, textColor = textColor },
                active = { background = background, textColor = textColor },
                focused = { background = background, textColor = textColor }
            };
        }

        private static GUIStyle CreateReadableBoxStyle(Texture2D background, Color textColor)
        {
            return new GUIStyle(EditorStyles.helpBox)
            {
                wordWrap = true,
                fontSize = 11,
                border = new RectOffset(10, 10, 10, 10),
                padding = new RectOffset(10, 10, 7, 8),
                normal = { background = background, textColor = textColor },
                hover = { background = background, textColor = textColor },
                active = { background = background, textColor = textColor },
                focused = { background = background, textColor = textColor }
            };
        }

        private static void DestroyTexture(Texture2D texture)
        {
            if (texture != null)
            {
                DestroyImmediate(texture);
            }
        }
    }
}
