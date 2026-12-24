using System;
using System.Linq;
using System.Reflection;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ForKomadoTools.AvatarScale.Editor
{
    internal static class ForKomadoSetupOutfitUtility
    {
        private const string TypeName = "nadena.dev.modular_avatar.core.editor.SetupOutfit";

        private static Type GetSetupType() => AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(TypeName, false)).FirstOrDefault(type => type != null)
            ?? throw new InvalidOperationException("Modular AvatarのSetup Outfit処理が見つかりません。MAを確認してください。");

        private static MethodInfo Method(Type type, string name, BindingFlags flags) =>
            type.GetMethod(name, flags, null, new[] { typeof(GameObject) }, null)
            ?? throw new InvalidOperationException("MA Setup Outfitの呼び出し形式に対応していません。チェックをOFFにして、MAから設定してください。");

        private static object Invoke(MethodInfo method, GameObject outfit)
        {
            try { return method.Invoke(null, new object[] { outfit }); }
            catch (TargetInvocationException exception)
            { throw new InvalidOperationException("MA Setup Outfit: " + (exception.InnerException ?? exception).Message, exception.InnerException ?? exception); }
        }

        internal static void Validate(GameObject outfit, GameObject avatar)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || outfit == null || avatar == null ||
                EditorUtility.IsPersistent(outfit) || EditorUtility.IsPersistent(avatar) ||
                !outfit.scene.IsValid() || !outfit.scene.isLoaded || !avatar.scene.IsValid() ||
                outfit.scene != avatar.scene || outfit == avatar || !outfit.transform.IsChildOf(avatar.transform))
                throw new InvalidOperationException("Scene上のアバター内にある衣装からMA Setup Outfitを実行してください。");

            Type type = GetSetupType();
            Method(type, "SetupOutfitUI", BindingFlags.Static | BindingFlags.Public);
            // The public UI returns void even when it refuses a target. Use MA's own read-only
            // validation first, so a refused setup cannot silently commit the remaining batch.
            // Unsupported validation signatures stop before any scene changes.
            var validator = Method(type, "ValidateSetupOutfit", BindingFlags.Static | BindingFlags.NonPublic);
            if (validator.ReturnType != typeof(bool)) throw new InvalidOperationException("MA Setup Outfitの対象判定形式に対応していません。");
            if (Invoke(validator, outfit) is bool valid && valid) return;

            var messages = type.GetField("errorMessageGroups", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) as string[];
            string reason = messages == null ? "衣装またはアバターのボーンを認識できませんでした。" : string.Join("\n", messages);
            throw new InvalidOperationException(reason + "\nMA Setup Outfitを使用しない場合はチェックをOFFにしてください。");
        }

        internal static void Apply(GameObject outfit, GameObject avatar)
        {
            Validate(outfit, avatar);
            // MA records its added components. Also record the whole outfit because some supported
            // versions rename the armature directly, without recording that GameObject themselves.
            Undo.RegisterFullObjectHierarchyUndo(outfit, "MA Setup Outfit");
            var animator = avatar.GetComponent<Animator>();
            if (animator != null) Undo.RecordObject(animator, "MA Setup Outfit");
            Invoke(Method(GetSetupType(), "SetupOutfitUI", BindingFlags.Static | BindingFlags.Public), outfit);

            bool hasMerge = outfit.GetComponentsInChildren<ModularAvatarMergeArmature>(true).Any(merge =>
            {
                GameObject target = merge.mergeTarget?.Get(merge);
                return target != null && target.transform.IsChildOf(avatar.transform) && !target.transform.IsChildOf(outfit.transform);
            });
            if (!hasMerge || outfit.GetComponent<ModularAvatarMeshSettings>() == null)
                throw new InvalidOperationException("MA Setup Outfitの完了を確認できませんでした。設定を元に戻します。");

            foreach (Transform transform in outfit.GetComponentsInChildren<Transform>(true))
            {
                PrefabUtility.RecordPrefabInstancePropertyModifications(transform.gameObject);
                PrefabUtility.RecordPrefabInstancePropertyModifications(transform);
            }
            EditorSceneManager.MarkSceneDirty(outfit.scene);
        }
    }
}
