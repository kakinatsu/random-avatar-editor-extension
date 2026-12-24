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
        [SerializeField] private bool _quickAddAtlas;
        [SerializeField] private bool _atlasAutomatic = true;
        [SerializeField] private int _atlasSize;
        [SerializeField] private List<Material> _atlasSelected = new();
        private ForKomadoAtlasUtility.Plan _atlasPlan;
        private string _atlasReport;
        private Vector2 _atlasScroll;
        private bool _atlasDetails;

        private void ResetAtlasContext()
        {
            _atlasAutomatic = true;
            _atlasSelected.Clear();
            _atlasPlan = null;
            _atlasReport = null;
        }

        private void RefreshAtlas()
        {
            _atlasPlan = ForKomadoAtlasUtility.Analyze(_outfitRoot, _targetAvatarRoot,
                _atlasAutomatic ? null : _atlasSelected, _atlasSize);
            _atlasReport = null;
        }

        private void DrawAtlasSettings()
        {
            // Assets can be removed while the window stays open. Never dereference a stale preview list.
            if (_atlasPlan != null && _atlasPlan.Candidates.Any(c => c.Material == null)) _atlasPlan = null;
            DrawSectionTitle("◇  マテリアル自動アトラス化", MaterialAccent);
            EditorGUILayout.LabelField("対象・組分け・基準マテリアル・解像度を自動設定。描画設定が一致する不透明マテリアルだけを結合します。", _wordWrappedMiniLabelStyle);
            bool available = ForKomadoAtlasUtility.Available(out string error);
            if (!available) DrawReadableMessage(error, MessageType.Info);

            using (new EditorGUI.DisabledScope(!available || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                bool automatic = EditorGUILayout.ToggleLeft("対象をすべて自動で選ぶ", _atlasAutomatic, _toggleStyle);
                if (automatic != _atlasAutomatic)
                {
                    if (!automatic && _atlasPlan != null)
                        _atlasSelected = _atlasPlan.Candidates.Where(c => c.Reason == null).Select(c => c.Material).ToList();
                    _atlasAutomatic = automatic;
                    _atlasPlan = null;
                }
                int[] sizes = { 0, 2048, 4096, 8192 };
                int index = Mathf.Max(0, Array.IndexOf(sizes, _atlasSize));
                int next;
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("解像度", _bodyLabelStyle, GUILayout.Width(70));
                    next = EditorGUILayout.Popup(index,
                        new[] { "自動（見た目優先）", "2048", "4096", "8192" }, _popupStyle);
                }
                if (next != index) { _atlasSize = sizes[next]; _atlasPlan = null; }
                if (GUILayout.Button("対象を自動判定", _secondaryButtonStyle))
                {
                    try { RefreshAtlas(); }
                    catch (Exception exception) { _atlasPlan = null; _atlasReport = exception.Message; }
                }
                if (GUILayout.Button("自動アトラス化を適用／更新", _primaryButtonStyle))
                {
                    try
                    {
                        _atlasReport = ForKomadoAtlasUtility.Apply(_outfitRoot, _targetAvatarRoot,
                            _atlasAutomatic ? null : _atlasSelected, _atlasSize);
                        _atlasPlan = null;
                    }
                    catch (Exception exception) { _atlasReport = exception.Message; }
                }
                if (GUILayout.Button("このツールのアトラス化を解除", _secondaryButtonStyle))
                {
                    ForKomadoAtlasUtility.Remove(_outfitRoot);
                    _atlasPlan = null;
                    _atlasReport = "本ツールのTTT設定を解除しました。";
                }
            }

            var preview = ForKomadoAtlasUtility.PreviewNode();
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("TTTプレビュー", _bodyLabelStyle, GUILayout.Width(108));
                using (new EditorGUI.DisabledScope(preview == null))
                {
                    bool on = preview != null && preview.IsEnabled.Value;
                    if (GUILayout.Button(on ? "● ON" : "○ OFF", on ? _previewOnButtonStyle : _previewOffButtonStyle, GUILayout.Width(65)))
                        preview.IsEnabled.Value = !on;
                }
                if (GUILayout.Button("TTT設定を開く", _secondaryButtonStyle))
                {
                    var marker = ForKomadoAtlasUtility.Markers(_outfitRoot).FirstOrDefault();
                    if (marker != null) { Selection.activeGameObject = marker.gameObject; EditorGUIUtility.PingObject(marker.gameObject); }
                }
            }
            EditorGUILayout.LabelField("プレビューON/OFFはTTTの最適化フェーズ全体に作用します。適用後に柄・影・輪郭線を確認してください。", _wordWrappedMiniLabelStyle);
            if (preview == null)
                EditorGUILayout.LabelField("TTTのInspectorからプレビューを操作できます。", _wordWrappedMiniLabelStyle);
            if (!string.IsNullOrEmpty(_atlasReport)) DrawReadableMessage(_atlasReport, MessageType.Info);
            if (_atlasPlan != null) EditorGUILayout.LabelField(_atlasPlan.Summary, _bodyLabelStyle);

            _atlasDetails = GUILayout.Toggle(_atlasDetails, _atlasDetails ? "▲ 判定・対象の詳細" : "▼ 判定・対象の詳細", _secondaryButtonStyle);
            if (!_atlasDetails) return;
            if (_atlasPlan == null)
            {
                EditorGUILayout.LabelField("「対象を自動判定」で一覧を表示します。", _wordWrappedMiniLabelStyle);
                return;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("全選択（対象候補）", _secondaryButtonStyle))
                {
                    _atlasSelected = _atlasPlan.Candidates.Where(c => c.Reason == null).Select(c => c.Material).ToList();
                    _atlasAutomatic = false;
                }
                if (GUILayout.Button("選択解除", _secondaryButtonStyle)) { _atlasSelected.Clear(); _atlasAutomatic = false; }
            }
            using (var scroll = new EditorGUILayout.ScrollViewScope(_atlasScroll, GUILayout.Height(160)))
            {
                _atlasScroll = scroll.scrollPosition;
                foreach (var candidate in _atlasPlan.Candidates)
                {
                    bool chosen = candidate.Reason == null && (_atlasAutomatic || _atlasSelected.Contains(candidate.Material));
                    using (new EditorGUI.DisabledScope(candidate.Reason != null))
                    {
                        bool next = EditorGUILayout.ToggleLeft(candidate.Material.name, chosen, _toggleStyle);
                        if (next != chosen)
                        {
                            if (_atlasAutomatic)
                                _atlasSelected = _atlasPlan.Candidates.Where(c => c.Reason == null).Select(c => c.Material).ToList();
                            _atlasAutomatic = false;
                            if (next) _atlasSelected.Add(candidate.Material); else _atlasSelected.Remove(candidate.Material);
                        }
                    }
                    if (candidate.Reason != null) EditorGUILayout.LabelField(candidate.Reason, _wordWrappedMiniLabelStyle);
                }
            }
            foreach (var group in _atlasPlan.Groups)
                EditorGUILayout.LabelField($"基準（自動）: {group.Reference.name} / {group.Size}px\n" +
                    string.Join("、", group.Materials.Select(m => m.name)), _wordWrappedMiniLabelStyle);
            foreach (var note in _atlasPlan.Notes) EditorGUILayout.LabelField(note, _wordWrappedMiniLabelStyle);
            EditorGUILayout.LabelField("一覧は判定時点の結果です。適用時に再検査します。設定差・透過・UVアニメーション等は結合せず、低解像度に無理に詰め込みません。", _wordWrappedMiniLabelStyle);
        }
    }
}
