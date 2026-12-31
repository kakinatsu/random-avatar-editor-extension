using System;
using System.Collections.Generic;
using System.Linq;
using ForKomadoTools.AvatarScale;
using UnityEditor;
using UnityEngine;

namespace ForKomadoTools.AvatarScale.Editor
{
    internal sealed partial class ForKomadoAvatarScaleConverterWindow
    {
        [SerializeField] private bool _quickAutomaticOptimization, _quickTextureReduction, _quickOptimizationReport, _quickBodyRemoval;
        [SerializeField] private bool _quickOptimizationEnabled;
        [SerializeField] private bool _optimizationSelectionInitialized;
        private bool _showQuickOptimizationList;
        private int OptimizationSelectionCount => (_quickAddPhysBoneMerge ? 1 : 0) + (_quickAddAtlas ? 1 : 0) +
            (_quickAddTextureShare ? 1 : 0) + (_quickAutomaticOptimization ? 1 : 0) + (_quickTextureReduction ? 1 : 0) +
            (_quickOptimizationReport ? 1 : 0) + (_quickBodyRemoval ? 1 : 0);
        [SerializeField] private int _textureMaxSize = 2048;
        [SerializeField] private bool _textureAutomaticSelection = true;
        private readonly HashSet<Material> _textureReductionMaterials = new();
        private readonly HashSet<string> _bodyRemovalShapes = new();
        private SkinnedMeshRenderer _bodyRemovalTarget;
        private Mesh _bodyRemovalMesh;
        private double _bodyRemovalTolerance = 0.001;
        private string _optimizationReport;
        private bool _comparisonShowAfter;
        private Vector2 _textureReductionScroll, _bodyRemovalScroll;

        private void ResetOptimizationSelections()
        {
            _textureReductionMaterials.Clear(); _bodyRemovalShapes.Clear();
            _bodyRemovalTarget = null; _bodyRemovalMesh = null; _optimizationReport = null;
            _textureAutomaticSelection = true; _quickBodyRemoval = false;
        }
        private HashSet<Material> TextureSelection()
        {
            var renderers = ForKomadoOptimizationUtility.Renderers(_outfitRoot);
            if (!_textureAutomaticSelection)
                return new HashSet<Material>(_textureReductionMaterials.Where(m => m != null && renderers.Any(r => r.sharedMaterials.Contains(m))));
            var selected = new HashSet<Material>(renderers.Where(ForKomadoOptimizationUtility.SafeDefault).SelectMany(r => r.sharedMaterials).Where(m => m != null));
            // Shared materials used by an excluded mesh must remain untouched there as well.
            selected.ExceptWith(renderers.Where(r => !ForKomadoOptimizationUtility.SafeDefault(r)).SelectMany(r => r.sharedMaterials));
            return selected;
        }
        private void DrawQuickOptimization()
        {
            if (!_optimizationSelectionInitialized)
            {
                if (OptimizationSelectionCount == 0)
                {
                    _quickAddPhysBoneMerge = _quickAddAtlas = _quickAddTextureShare = true;
                    _quickAutomaticOptimization = _quickTextureReduction = _quickOptimizationReport = true;
                }
                _optimizationSelectionInitialized = true;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                _quickOptimizationEnabled = EditorGUILayout.ToggleLeft("まとめて軽くする", _quickOptimizationEnabled, _toggleStyle);
                _showQuickOptimizationList = GUILayout.Toggle(_showQuickOptimizationList,
                    _showQuickOptimizationList ? "▲ 詳細一覧" : "▼ 詳細一覧", _secondaryButtonStyle, GUILayout.Width(100f));
            }
            if (!_showQuickOptimizationList) return;
            using (new EditorGUILayout.VerticalScope(_detailBoxStyle))
            {
            EditorGUILayout.LabelField(_quickOptimizationEnabled ? $"適用対象：{OptimizationSelectionCount}/7" : "親チェックOFF：下の選択は保持し、適用をスキップします。", _wordWrappedMiniLabelStyle);
            _optimizationSelectionInitialized = true;
            _quickAddPhysBoneMerge = EditorGUILayout.ToggleLeft("PhysBone自動統合（AAO）", _quickAddPhysBoneMerge, _toggleStyle);
            _quickAddAtlas = EditorGUILayout.ToggleLeft("マテリアル自動アトラス化（TTT）", _quickAddAtlas, _toggleStyle);
            _quickAddTextureShare = EditorGUILayout.ToggleLeft("重複テクスチャの自動共有（アバター全体）", _quickAddTextureShare, _toggleStyle);
            _quickAutomaticOptimization = EditorGUILayout.ToggleLeft("使われない処理の自動整理（AAO・アバター全体）", _quickAutomaticOptimization, _toggleStyle);
            _quickTextureReduction = EditorGUILayout.ToggleLeft("衣装テクスチャ軽量化（画質変更あり）", _quickTextureReduction, _toggleStyle);
            _quickOptimizationReport = EditorGUILayout.ToggleLeft("軽量化レポート", _quickOptimizationReport, _toggleStyle);
            _quickBodyRemoval = EditorGUILayout.ToggleLeft("服に隠れる素体の削除（詳細で範囲指定）", _quickBodyRemoval, _toggleStyle);
            if (_quickBodyRemoval) EditorGUILayout.LabelField($"削除指定：{_bodyRemovalShapes.Count}個。脱衣時に必要な肌は指定しないでください。", _wordWrappedMiniLabelStyle);
            if (_quickAddPhysBoneMerge) EditorGUILayout.LabelField("PhysBone統合後、同じ組で同時に掴める箇所は1つになります。", _wordWrappedMiniLabelStyle);
            EditorGUILayout.LabelField("下の「まとめて設定を適用」で実行します。対象・画質・削除範囲・解除は詳細設定へ。親OFFだけでは登録済み設定は解除されません。", _wordWrappedMiniLabelStyle);
            if (!string.IsNullOrEmpty(_optimizationReport)) DrawReadableMessage(_optimizationReport, MessageType.Info);
            if (!string.IsNullOrEmpty(_atlasReport)) DrawReadableMessage(_atlasReport, MessageType.Info);
            if (!string.IsNullOrEmpty(_physBoneReport)) DrawReadableMessage(_physBoneReport, MessageType.Info);
            }
        }
        private bool ConfirmOptimization(bool textures, bool body)
        {
            if (body && (_bodyRemovalTarget == null || _bodyRemovalTarget.sharedMesh != _bodyRemovalMesh ||
                         !_bodyRemovalTarget.transform.IsChildOf(_targetAvatarRoot.transform) || _bodyRemovalShapes.Count == 0))
            {
                EditorUtility.DisplayDialog("素体削除の範囲が未設定です", "詳細設定でBodyと削除用BlendShapeを選んでください。自動で肌を削除することはありません。", "OK"); return false;
            }
            if (!textures && !body) return true;
            return EditorUtility.DisplayDialog("見た目に関わる設定の確認",
                (textures ? $"選択した衣装画像を最大{_textureMaxSize}pxへ制限します。細かい柄・文字・法線などの画質が変わる場合があります。\n\n" : "") +
                (body ? "選択したBlendShapeが動かす頂点を削除します。衣装OFF・着替え・すべてのポーズでも不要な部分だけを選んだことを確認してください。貫通防止以外のBlendShapeを選ぶと体に穴が開きます。\n\n" : "") +
                "PhysBone統合も適用する場合、同じ組で同時に掴める箇所は1つになります。\n元アセットは変更しません。適用後に必ずプレビュー／Playで確認してください。", "確認して適用", "キャンセル");
        }
        private void ValidateNewOptimization(bool automatic, bool textures, bool body)
        {
            if (automatic) ForKomadoOptimizationUtility.Require(ForKomadoOptimizationUtility.TraceType);
            if (textures) ForKomadoOptimizationUtility.Require(ForKomadoOptimizationUtility.SizeType);
            if (body) ForKomadoOptimizationUtility.Require(ForKomadoOptimizationUtility.RemoveType);
        }
        private void ApplyNewOptimization(bool automatic, bool textures, bool report, bool body)
        {
            var messages = new List<string>();
            if (automatic) messages.Add(ForKomadoOptimizationUtility.ConfigureAutomatic(_targetAvatarRoot));
            if (textures) messages.Add(ForKomadoOptimizationUtility.ConfigureTextures(_outfitRoot, _targetAvatarRoot, TextureSelection(), _textureMaxSize));
            if (report) { ForKomadoOptimizationUtility.ConfigureReport(_targetAvatarRoot); messages.Add("次回Play／ビルド時のレポートを有効化しました。"); }
            if (body) messages.Add(ForKomadoOptimizationUtility.ConfigureBody(_bodyRemovalTarget, _bodyRemovalShapes, _bodyRemovalTolerance));
            _optimizationReport = string.Join("\n", messages);
        }
        private void RunOptimizationEdit(Action action)
        {
            Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Configure avatar optimization");
            try { action(); Undo.CollapseUndoOperations(group); }
            catch (Exception e) { Undo.RevertAllDownToGroup(group); _optimizationReport = "設定を元に戻しました：" + e.Message; }
        }
        private void DrawOptimizationDetails()
        {
            DrawSectionTitle("☆  軽量化の詳細設定", QuickSetupAccent);
            EditorGUILayout.LabelField("自動整理はAAO標準設定で追加。既存AAOは上書きしません。チェックOFFだけでは登録済み設定は解除されません。", _wordWrappedMiniLabelStyle);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("AAO自動整理の設定をInspectorで開く", _secondaryButtonStyle))
                {
                    Type type = ForKomadoOptimizationUtility.Find(ForKomadoOptimizationUtility.TraceType);
                    Component existing = type == null ? null : _targetAvatarRoot.GetComponent(type);
                    if (existing != null) { Selection.activeObject = existing; EditorGUIUtility.PingObject(existing); }
                    else _optimizationReport = "まだAAO自動整理は追加されていません。まとめて設定から追加できます。";
                }
                if (GUILayout.Button("このツールが追加したAAO自動整理を解除", _secondaryButtonStyle))
                    RunOptimizationEdit(() => _optimizationReport = ForKomadoOptimizationUtility.RemoveOwned(_targetAvatarRoot, "automatic") + "個解除しました。");

                EditorGUILayout.Space(5);
                EditorGUILayout.LabelField("衣装テクスチャの軽量化", _bodyLabelStyle);
                int index = Array.IndexOf(new[] { 4096, 2048, 1024 }, _textureMaxSize);
                _textureMaxSize = new[] { 4096, 2048, 1024 }[EditorGUILayout.Popup("最大サイズ", Math.Max(0, index), new[] { "4096（控えめ）", "2048（標準）", "1024（画質を要確認）" })];
                _textureAutomaticSelection = EditorGUILayout.ToggleLeft("対象を自動選択（顔・髪・透明等を除外）", _textureAutomaticSelection, _toggleStyle);
                var materials = ForKomadoOptimizationUtility.Renderers(_outfitRoot).SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct().ToArray();
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("全選択", _secondaryButtonStyle)) { _textureAutomaticSelection = false; _textureReductionMaterials.UnionWith(materials); }
                    if (GUILayout.Button("選択解除", _secondaryButtonStyle)) { _textureAutomaticSelection = false; _textureReductionMaterials.Clear(); }
                }
                HashSet<Material> effective = TextureSelection();
                using (var scroll = new EditorGUILayout.ScrollViewScope(_textureReductionScroll, GUILayout.Height(125)))
                {
                    _textureReductionScroll = scroll.scrollPosition;
                    foreach (Material material in materials)
                    {
                        bool before = effective.Contains(material);
                        bool after = EditorGUILayout.ToggleLeft(material.name, before, _toggleStyle);
                        if (after != before)
                        {
                            if (_textureAutomaticSelection) { _textureReductionMaterials.Clear(); _textureReductionMaterials.UnionWith(effective); _textureAutomaticSelection = false; }
                            if (after) _textureReductionMaterials.Add(material); else _textureReductionMaterials.Remove(material);
                        }
                    }
                }
                EditorGUILayout.LabelField("AAOはメッシュ単位で処理します。同じメッシュに未選択Materialがある場合・子メッシュがある場合・既存設定がある場合は除外。再圧縮はせず既存Mipを使用し、対応しない画像はAAOがスキップします。", _wordWrappedMiniLabelStyle);
                if (GUILayout.Button("このツールのテクスチャ軽量化を解除", _secondaryButtonStyle))
                    RunOptimizationEdit(() => _optimizationReport = ForKomadoOptimizationUtility.RemoveOwned(_outfitRoot, "texture") + "個解除しました。");

                EditorGUILayout.Space(5);
                DrawSectionTitle("◇  素体削除の範囲", MaterialAccent);
                var next = (SkinnedMeshRenderer)EditorGUILayout.ObjectField("Body", _bodyRemovalTarget != null ? _bodyRemovalTarget : _bodyRenderer, typeof(SkinnedMeshRenderer), true);
                if (_bodyRemovalTarget != next || _bodyRemovalMesh != (next != null ? next.sharedMesh : null))
                { _bodyRemovalTarget = next; _bodyRemovalMesh = next != null ? next.sharedMesh : null; _bodyRemovalShapes.Clear(); }
                _bodyRemovalTolerance = EditorGUILayout.DoubleField("AAO許容値", _bodyRemovalTolerance);
                EditorGUILayout.LabelField("自動推測では削除しません。貫通防止用の縮小BlendShapeだけを選択してください。胸サイズ・表情などは選ばないでください。", _wordWrappedMiniLabelStyle);
                using (var scroll = new EditorGUILayout.ScrollViewScope(_bodyRemovalScroll, GUILayout.Height(125)))
                {
                    _bodyRemovalScroll = scroll.scrollPosition;
                    if (_bodyRemovalMesh != null)
                        for (int i = 0; i < _bodyRemovalMesh.blendShapeCount; i++)
                        {
                            string name = _bodyRemovalMesh.GetBlendShapeName(i);
                            bool selected = EditorGUILayout.ToggleLeft(name, _bodyRemovalShapes.Contains(name), _toggleStyle);
                            if (selected) _bodyRemovalShapes.Add(name); else _bodyRemovalShapes.Remove(name);
                        }
                }
                if (GUILayout.Button("素体の削除設定を解除", _secondaryButtonStyle) && _bodyRemovalTarget != null)
                    RunOptimizationEdit(() => _optimizationReport = ForKomadoOptimizationUtility.RemoveOwned(_bodyRemovalTarget.gameObject, "body") + "個解除しました。");
                EditorGUILayout.LabelField("適用後はAAOのプレビューで確認してください。脱衣・表情・揺れ・各ポーズで見える部分は削除できません。元メッシュとBlendShapeの値は変更しません。", _wordWrappedMiniLabelStyle);

                EditorGUILayout.Space(5);
                DrawSectionTitle("◇  軽量化の比較", QuickSetupAccent);
                if (GUILayout.Button("設定済み軽量化のOFF／ONを比較（NDMFを2回実行）", _secondaryButtonStyle) &&
                    EditorUtility.DisplayDialog("比較用ビルド", "一時的な複製に対してNDMFを2回実行します。時間がかかります。既存AAOと素体削除は両方に残し、このツールの軽量化設定の追加効果を比較します。SDKアップロード処理や実測FPSの測定は行いません。", "比較する", "キャンセル"))
                {
                    try { _optimizationReport = ForKomadoOptimizationReport.Compare(_targetAvatarRoot); }
                    catch (Exception e) { _optimizationReport = "比較に失敗しました：" + e.Message; }
                }
                if (GUILayout.Button("次回ビルドの自動レポートを解除", _secondaryButtonStyle))
                {
                    var report = _targetAvatarRoot.GetComponent<ForKomadoOptimizationReportSettings>();
                    if (report != null) Undo.DestroyObjectImmediate(report);
                }
                if (!string.IsNullOrEmpty(ForKomadoOptimizationReport.LastReport))
                    EditorGUILayout.LabelField(ForKomadoOptimizationReport.LastReport, _wordWrappedMiniLabelStyle);
                if (ForKomadoOptimizationReport.BeforeImage != null && ForKomadoOptimizationReport.AfterImage != null)
                {
                    _comparisonShowAfter = GUILayout.Toggle(_comparisonShowAfter, _comparisonShowAfter ? "比較画像：ON版（クリックでOFF版）" : "比較画像：OFF版（クリックでON版）", _secondaryButtonStyle);
                    Texture2D picture = _comparisonShowAfter ? ForKomadoOptimizationReport.AfterImage : ForKomadoOptimizationReport.BeforeImage;
                    Rect rect = GUILayoutUtility.GetAspectRect(1f);
                    GUI.DrawTexture(rect, picture, ScaleMode.ScaleToFit);
                    EditorGUILayout.LabelField("直前に比較したアバターの静止画です。設定変更後は再比較してください。全ポーズ・透過・ワールド照明の一致を保証するものではありません。", _wordWrappedMiniLabelStyle);
                    if (GUILayout.Button("比較画像を閉じる", _secondaryButtonStyle)) ForKomadoOptimizationReport.ClearImages();
                }
            }
        }
    }
}
