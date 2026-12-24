using UnityEditor;

namespace Kakinatsu.VirtualPivot.Editor
{
    internal static class VirtualPivotMenu
    {
        private const string Menu = "GameObject/kakinatsu/Virtual Pivot/仮想Pivotを追加";

        [MenuItem(Menu, false, 10)]
        private static void Add(MenuCommand command)
        {
            var selected = Selection.gameObjects;
            var added = VirtualPivotOperations.AddMany(selected, out var skipped);
            if (selected.Length == 1 && added.Length == 1)
                VirtualPivotInspector.ShowSettingsAfterAdd(added[0]);
            if (skipped.Length != 0)
                EditorUtility.DisplayDialog("Virtual Pivot", "次の対象をスキップしました。\n" + string.Join("\n", skipped), "閉じる");
            // Keep the selection, existing settings, mode and Undo history intact on a no-op.
        }

        [MenuItem(Menu, true)]
        private static bool ValidateAdd()
        {
            return Selection.gameObjects.Length != 0 && !EditorApplication.isPlayingOrWillChangePlaymode;
        }
    }
}
