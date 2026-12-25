using System.Collections.Generic;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Kakinatsu.VirtualPivot.Editor
{
    internal enum MultipleRotationMode { Group, IndividualPivots }

    [FilePath(SettingsFile, FilePathAttribute.Location.ProjectFolder)]
    internal sealed class VirtualPivotProjectSettings : ScriptableSingleton<VirtualPivotProjectSettings>
    {
        internal const string SettingsFile = "ProjectSettings/KakinatsuVirtualPivotSettings.asset";
        internal const string SettingsPath = "Project/kakinatsu/Virtual Pivot";
        private static readonly string[] RotationNames = { "まとめて回転", "個別Pivotで回転" };
        [SerializeField] private MultipleRotationMode multipleRotationMode = MultipleRotationMode.Group;

        internal static MultipleRotationMode RotationMode => instance.multipleRotationMode == MultipleRotationMode.IndividualPivots
            ? MultipleRotationMode.IndividualPivots : MultipleRotationMode.Group;

        internal static bool TrySetRotationMode(MultipleRotationMode mode)
        {
            if (VirtualPivotSession.IsDragging || (mode != MultipleRotationMode.Group && mode != MultipleRotationMode.IndividualPivots))
                return false;
            if (RotationMode == mode) return true;
            instance.multipleRotationMode = mode;
            instance.Save(true);
            InternalEditorUtility.RepaintAllViews();
            return true;
        }

        internal static void DrawSettings(bool inspector, bool singleSelection = false)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("プロジェクト共通", EditorStyles.miniBoldLabel);
                using (new EditorGUI.DisabledScope(VirtualPivotSession.IsDragging))
                {
                    EditorGUI.BeginChangeCheck();
                    var mode = (MultipleRotationMode)EditorGUILayout.Popup("複数選択の回転", (int)RotationMode, RotationNames);
                    if (EditorGUI.EndChangeCheck()) TrySetRotationMode(mode);
                    if (inspector && EditorGUILayout.LinkButton("共通設定を開く"))
                        SettingsService.OpenProjectSettings(SettingsPath);
                }
                EditorGUILayout.LabelField("この設定は、このプロジェクトの全Virtual Pivotで共通です。", EditorStyles.wordWrappedMiniLabel);
                if (singleSelection) EditorGUILayout.LabelField("複数選択時に使用します。", EditorStyles.miniLabel);
                EditorGUILayout.LabelField(RotationMode == MultipleRotationMode.Group
                    ? "Pivot / Centerにかかわらず、選択全体の中心で回転します。"
                    : "Pivot / Centerにかかわらず、それぞれの仮想Pivotを中心に回転します。", EditorStyles.wordWrappedMiniLabel);
            }
        }

        [SettingsProvider]
        private static SettingsProvider CreateSettingsProvider()
        {
            return new SettingsProvider(SettingsPath, SettingsScope.Project)
            {
                label = "Virtual Pivot",
                guiHandler = search => DrawSettings(false),
                keywords = new HashSet<string> { "Virtual Pivot", "kakinatsu", "回転", "まとめて回転", "個別Pivotで回転" }
            };
        }
    }
}
