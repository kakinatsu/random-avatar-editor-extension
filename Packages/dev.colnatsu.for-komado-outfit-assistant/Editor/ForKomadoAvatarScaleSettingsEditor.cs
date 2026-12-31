using ForKomadoTools.AvatarScale;
using UnityEditor;
using UnityEngine;

namespace ForKomadoTools.AvatarScale.Editor
{
    [CustomEditor(typeof(ForKomadoAvatarScaleSettings))]
    internal sealed class ForKomadoAvatarScaleSettingsEditor : UnityEditor.Editor
    {
        private SerializedProperty _sourceAvatar;
        private SerializedProperty _targetAvatar;

        private void OnEnable()
        {
            _sourceAvatar = serializedObject.FindProperty("sourceAvatar");
            _targetAvatar = serializedObject.FindProperty("targetAvatar");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.HelpBox(
                "元の衣装は変わりません。大きさは、プレビューとアップロードするアバターにだけ反映します。",
                MessageType.Info);

            EditorGUILayout.PropertyField(_sourceAvatar, new GUIContent("元のアバター"));
            EditorGUILayout.PropertyField(_targetAvatar, new GUIContent("着せるアバター"));

            serializedObject.ApplyModifiedProperties();

            var settings = (ForKomadoAvatarScaleSettings)target;
            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("適用倍率", $"×{settings.Multiplier:0.0000}");
            EditorGUILayout.LabelField("NDMF Preview", "for こまど お着替えアシスト Scale");
        }
    }

    [CustomEditor(typeof(ForKomadoMaterialMatchSettings))]
    internal sealed class ForKomadoMaterialMatchSettingsEditor : UnityEditor.Editor
    {
        private SerializedProperty _bodyRenderer;
        private SerializedProperty _sourceMaterialIndex;
        private SerializedProperty _copyShadow;
        private SerializedProperty _copyOutline;
        private SerializedProperty _targetMaterials;

        private void OnEnable()
        {
            _bodyRenderer = serializedObject.FindProperty("bodyRenderer");
            _sourceMaterialIndex = serializedObject.FindProperty("sourceMaterialIndex");
            _copyShadow = serializedObject.FindProperty("copyShadow");
            _copyOutline = serializedObject.FindProperty("copyOutline");
            _targetMaterials = serializedObject.FindProperty("targetMaterials");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            EditorGUILayout.HelpBox(
                "元のマテリアルは変わりません。Bodyの影・輪郭線の設定は、プレビューとアップロードするアバターにだけ反映します。",
                MessageType.Info);
            EditorGUILayout.PropertyField(_bodyRenderer, new GUIContent("アバターBody"));
            EditorGUILayout.PropertyField(_sourceMaterialIndex, new GUIContent("Body Materialスロット"));
            EditorGUILayout.PropertyField(_copyShadow, new GUIContent("影の設定をコピー"));
            EditorGUILayout.PropertyField(_copyOutline, new GUIContent("輪郭線の設定をコピー"));
            EditorGUILayout.PropertyField(_targetMaterials, new GUIContent("衣装マテリアル"), true);
            serializedObject.ApplyModifiedProperties();

            var settings = (ForKomadoMaterialMatchSettings)target;
            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField(
                "参照Material",
                settings.SourceMaterial != null ? settings.SourceMaterial.name : "未設定");
            EditorGUILayout.LabelField("NDMF Preview", "for こまど お着替えアシスト 影・輪郭線");
        }
    }
}
