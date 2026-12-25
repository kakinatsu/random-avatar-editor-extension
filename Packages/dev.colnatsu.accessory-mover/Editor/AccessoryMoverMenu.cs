using System.Linq;
using Kakinatsu.SkinnedMeshAdjuster.Editor;
using Kakinatsu.VirtualPivot.Editor;
using UnityEditor;
using UnityEngine;
using Adjuster = Kakinatsu.SkinnedMeshAdjuster.SkinnedMeshAdjuster;
using Pivot = Kakinatsu.VirtualPivot.VirtualPivot;

namespace Kakinatsu.AccessoryMover.Editor
{
    internal static class AccessoryMoverMenu
    {
        internal const string Menu = "GameObject/kakinatsu/小物を動かすくんを追加";

        [MenuItem(Menu, false, 10)]
        private static void Add(MenuCommand command)
        {
            // Hierarchyの右クリックでは、選択した数だけ呼ばれる。1回で全部に付けるので、2回目からは何もしない
            if (command.context && command.context != Selection.activeGameObject) return;
            var problem = Add(Selection.gameObjects);
            if (problem.Length != 0) EditorUtility.DisplayDialog("小物を動かすくん", problem, "閉じる");
        }

        [MenuItem(Menu, true)]
        private static bool CanAdd() => Selection.gameObjects.Length != 0 && !EditorApplication.isPlayingOrWillChangePlaymode;

        /// <summary>選択したものに合うコンポーネントを付け、付けられなかった理由を返す。</summary>
        internal static string Add(GameObject[] selected)
        {
            var undoGroup = Undo.GetCurrentGroup();
            var skinned = selected.Where(UsesAdjuster).ToArray();
            var adjusters = AdjusterOperations.AddMany(skinned, out var reason);
            var pivots = VirtualPivotOperations.AddMany(selected.Except(skinned).ToArray(), out var skipped);
            // どちらも自分のUndoを作るので、1回で取り消せるようにまとめる
            if (adjusters.Length != 0 && pivots.Length != 0) Undo.CollapseUndoOperations(undoGroup + 1);
            if (selected.Length == 1 && pivots.Length == 1) VirtualPivotInspector.ShowSettingsAfterAdd(pivots[0]);

            var problems = skipped.ToList();
            if (reason != null) problems.Insert(0, reason);
            return string.Join("\n", problems);
        }

        // 付け済みのVirtual Pivotがあれば、そちらを使い続ける
        private static bool UsesAdjuster(GameObject target) => target.GetComponent<Adjuster>() ||
            (target.GetComponent<SkinnedMeshRenderer>() && !target.GetComponent<Pivot>());
    }
}
