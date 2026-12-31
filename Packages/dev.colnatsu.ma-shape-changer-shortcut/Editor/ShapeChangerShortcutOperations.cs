using System;
using System.Collections.Generic;
using System.Linq;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf.runtime;
using UnityEditor;
using UnityEngine;

namespace Kakinatsu.ShapeChangerShortcut.Editor
{
    /// <summary>一覧の1行。</summary>
    internal sealed class ShapeRow
    {
        public ShapeSetting setting;
        public bool selected;
        /// <summary>選んだ服すべてに、すでに設定されている。</summary>
        public bool configured;
    }

    internal static class ShapeChangerShortcutOperations
    {
        private static readonly string[] ShoeWords =
            { "shoe", "boot", "heel", "sneaker", "sandal", "loafer", "pumps", "slipper", "靴", "シューズ", "ブーツ", "ヒール", "スニーカー", "サンダル", "ローファー", "パンプス" };
        private static readonly string[] SockWords =
            { "sock", "stocking", "tights", "kneehigh", "ソックス", "靴下", "ストッキング", "タイツ", "ニーハイ" };
        private static readonly string[] FootBones = { "foot", "toe", "ankle" };
        private static readonly string[] UpperBones = { "hip", "pelvis", "spine", "chest", "upperleg", "upleg", "thigh" };
        private static readonly string[] HideWords = { "hide", "delete", "remove", "shrink", "kill", "非表示", "消", "シュリンク" };

        /// <summary>選んだものが使えるかを調べ、使えない理由を返す。使えるならnull。</summary>
        internal static string FindAvatar(IReadOnlyList<GameObject> targets, out Transform avatar)
        {
            avatar = null;
            if (targets.Count == 0) return "服を選んでください。";
            foreach (var target in targets)
            {
                if (EditorUtility.IsPersistent(target)) return "Hierarchyで、アバターに着せた服を選んでください。";
                var found = RuntimeUtil.FindAvatarInParents(target.transform);
                if (!found) return $"「{target.name}」は、アバターの中にありません。先にアバターに着せてください。";
                if (found == target.transform) return "アバターではなく、着せた服を選んでください。";
                if (avatar && avatar != found) return "別々のアバターの服が選ばれています。アバターごとに分けて選んでください。";
                avatar = found;
            }
            return null;
        }

        /// <summary>素体のメッシュを名前で探す。衣装に付属する素体を選ばないように、階層の浅いものを優先する。</summary>
        internal static SkinnedMeshRenderer FindBody(Transform avatar, IReadOnlyList<GameObject> targets) => avatar
            .GetComponentsInChildren<SkinnedMeshRenderer>(true)
            .Where(r => Normalize(r.name) == "bodybase" && CheckBody(avatar, targets, r) == null)
            .OrderBy(r => Depth(r.transform, avatar))
            .FirstOrDefault();

        /// <summary>素体として使えない理由を返す。使えるならnull。</summary>
        internal static string CheckBody(Transform avatar, IReadOnlyList<GameObject> targets, SkinnedMeshRenderer body)
        {
            if (!body) return "素体のメッシュを選んでください。";
            if (!body.transform.IsChildOf(avatar)) return "選んだ服と同じアバターのメッシュを選んでください。";
            if (targets.Any(t => t && body.transform.IsChildOf(t.transform))) return "選んだ服ではなく、素体のメッシュを選んでください。";
            if (!body.sharedMesh || body.sharedMesh.blendShapeCount == 0) return "このメッシュには、シェイプキーがありません。";
            return null;
        }

        /// <summary>靴らしいかを、名前と付いている骨から推測する。外れることがあるので、画面で直せるようにする。</summary>
        internal static bool LooksLikeShoes(GameObject target)
        {
            if (ContainsAny(target.name, SockWords)) return false;
            if (ContainsAny(target.name, ShoeWords)) return true;
            var renderers = target.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            return renderers.Length != 0 && renderers.All(r =>
            {
                if (ContainsAny(r.name, SockWords)) return false;
                if (ContainsAny(r.name, ShoeWords)) return true;
                var bones = r.bones.Where(b => b).Select(b => b.name).ToArray();
                return bones.Any(b => ContainsAny(b, FootBones)) && !bones.Any(b => ContainsAny(b, UpperBones));
            });
        }

        /// <summary>中の服を1つだけ消しても素体が戻らない、衣装のルートのようなものか。</summary>
        internal static bool HoldsSeveralClothes(GameObject target) =>
            !target.GetComponent<Renderer>() && target.GetComponentsInChildren<Renderer>(true).Length > 1;

        internal static List<ShapeRow> BuildRows(IReadOnlyList<GameObject> targets, SkinnedMeshRenderer body, bool forShoes)
        {
            var mesh = body.sharedMesh;
            var remembered = ShapeChangerShortcutMemory.Load().Get(forShoes);
            return Enumerable.Range(0, mesh.blendShapeCount).Select(mesh.GetBlendShapeName).Distinct().Select(name =>
                {
                    var index = remembered.FindIndex(s => string.Equals(s.name, name, StringComparison.OrdinalIgnoreCase));
                    var used = index < 0 ? null : remembered[index];
                    var hides = LooksLikeHide(name);
                    var configured = targets.All(t => FindShape(t, body.gameObject, name) != null);
                    var row = new ShapeRow
                    {
                        setting = new ShapeSetting
                        {
                            name = name,
                            type = used?.type ?? (hides ? ShapeChangeType.Delete : ShapeChangeType.Set),
                            value = used?.value ?? 100,
                        },
                        selected = used != null && used.last && !configured,
                        configured = configured,
                    };
                    // 前回使ったキー、前に使ったキー、よく使いそうなキー、残りの順
                    var likely = forShoes ? ContainsAny(name, new[] { "heel", "ヒール" }) : hides;
                    var order = index >= 0 ? index : remembered.Count + (likely ? 0 : 1);
                    return (row, order);
                })
                .OrderBy(x => x.order).Select(x => x.row).ToList();
        }

        /// <summary>選んだ服に足りないキーだけを足す。すでにある設定は変えない。足したキーの数を返す。</summary>
        internal static int Apply(IReadOnlyList<GameObject> targets, SkinnedMeshRenderer body, IReadOnlyList<ShapeSetting> settings)
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("MA Shape Changerを付ける");
            var undoGroup = Undo.GetCurrentGroup();
            var added = 0;
            foreach (var target in targets.Where(t => t))
            {
                var missing = settings.Where(s => FindShape(target, body.gameObject, s.name) == null).ToArray();
                if (missing.Length == 0) continue;
                var changer = ActiveChangers(target).FirstOrDefault();
                if (!changer) changer = Undo.AddComponent<ModularAvatarShapeChanger>(target);
                Undo.RecordObject(changer, "MA Shape Changerを付ける");
                foreach (var setting in missing)
                {
                    var reference = new AvatarObjectReference();
                    reference.Set(body.gameObject);
                    changer.Shapes.Add(new ChangedShape
                    {
                        Object = reference,
                        ShapeName = setting.name,
                        ChangeType = setting.type,
                        Value = setting.value,
                    });
                    added++;
                }
                EditorUtility.SetDirty(changer);
                PrefabUtility.RecordPrefabInstancePropertyModifications(changer);
            }
            Undo.CollapseUndoOperations(undoGroup);
            return added;
        }

        // 条件を反転したものと無効なものは、服を着ている間に効かないので、足す先にも設定済みの判定にも使わない
        private static IEnumerable<ModularAvatarShapeChanger> ActiveChangers(GameObject target) =>
            target.GetComponents<ModularAvatarShapeChanger>().Where(c => c.enabled && !c.Inverted);

        private static ChangedShape FindShape(GameObject target, GameObject body, string name) => ActiveChangers(target)
            .SelectMany(c => c.Shapes.Where(s => s.ShapeName == name && s.Object?.Get(c) == body))
            .FirstOrDefault();

        internal static bool LooksLikeHide(string name)
        {
            // 「Offset」などを含めないように、OFFは区切られた単語か、末尾の大文字だけを見る
            var words = name.Split('_', '-', ' ', '.');
            return words.Any(w => string.Equals(w, "off", StringComparison.OrdinalIgnoreCase)) ||
                name.EndsWith("OFF", StringComparison.Ordinal) || ContainsAny(name, HideWords);
        }

        private static bool ContainsAny(string name, IEnumerable<string> words)
        {
            var normalized = Normalize(name);
            return words.Any(normalized.Contains);
        }

        private static string Normalize(string name) =>
            new string(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

        private static int Depth(Transform child, Transform root)
        {
            var depth = 0;
            for (var t = child; t && t != root; t = t.parent) depth++;
            return depth;
        }
    }
}
