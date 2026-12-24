using System;
using ForKomadoTools.AvatarScale;
using UnityEditor;
using UnityEngine;

namespace ForKomadoTools.AvatarScale.Editor
{
    internal sealed partial class ForKomadoAvatarScaleConverterWindow
    {
        [SerializeField] private bool _quickAddTextureShare;
        private ForKomadoTextureShareUtility.Plan _textureSharePlan;
        private string _textureShareReport;
        private bool _textureShareDetails;
        private Vector2 _textureShareScroll;

        private void DrawTextureSharing()
        {
            DrawSectionTitle("◇  重複テクスチャの自動共有", MaterialAccent);
            EditorGUILayout.LabelField("アバター全体が対象です。同じ元画像・インポート設定・内容の静的テクスチャだけを、ビルド時に共有します。", _wordWrappedMiniLabelStyle);
            var setting = _targetAvatarRoot.GetComponent<ForKomadoTextureShareSettings>();
            EditorGUILayout.LabelField(setting != null && setting.enabled ? "ビルド時の自動共有：ON" : "ビルド時の自動共有：OFF", _bodyLabelStyle);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("重複を検査する（変更なし）", _secondaryButtonStyle))
                {
                    try
                    {
                        _textureSharePlan = ForKomadoTextureShareUtility.Analyze(_targetAvatarRoot);
                        _textureShareReport = $"{_textureSharePlan.Scanned}枚を検査。" + _textureSharePlan.Summary;
                    }
                    catch (Exception exception) { _textureSharePlan = null; _textureShareReport = exception.Message; }
                }
                if (GUILayout.Button("ビルド時の自動共有を有効化", _primaryButtonStyle))
                {
                    try
                    {
                        ForKomadoTextureShareUtility.Configure(_targetAvatarRoot);
                        _textureShareReport = "設定しました。Play／ビルド時に再検査し、該当する重複だけを共有します。";
                    }
                    catch (Exception exception) { _textureShareReport = exception.Message; }
                }
                if (GUILayout.Button("自動共有を解除", _secondaryButtonStyle))
                {
                    ForKomadoTextureShareUtility.Remove(_targetAvatarRoot);
                    _textureShareReport = "アバター全体の自動共有を解除しました。";
                }
            }
            if (!string.IsNullOrEmpty(_textureShareReport)) DrawReadableMessage(_textureShareReport, MessageType.Info);
            EditorGUILayout.LabelField("元画像・Material・Importerは変更しません。解像度低下・再圧縮は行いません。Sceneの検査結果と最終ビルド結果は、AAO・TTT等の処理により異なる場合があります。", _wordWrappedMiniLabelStyle);
            _textureShareDetails = GUILayout.Toggle(_textureShareDetails, _textureShareDetails ? "▲ 検査結果の詳細" : "▼ 検査結果の詳細", _secondaryButtonStyle);
            if (!_textureShareDetails || _textureSharePlan == null) return;
            using (var scroll = new EditorGUILayout.ScrollViewScope(_textureShareScroll, GUILayout.Height(170)))
            {
                _textureShareScroll = scroll.scrollPosition;
                foreach (var group in _textureSharePlan.Groups)
                {
                    EditorGUILayout.LabelField($"{group.Textures.Count}枚 → 1枚", _bodyLabelStyle);
                    foreach (var texture in group.Textures)
                        EditorGUILayout.LabelField(texture == null ? "削除済み（再検査してください）" : AssetDatabase.GetAssetPath(texture), _wordWrappedMiniLabelStyle);
                }
                foreach (string note in _textureSharePlan.Notes) EditorGUILayout.LabelField(note, _wordWrappedMiniLabelStyle);
            }
        }
    }
}
