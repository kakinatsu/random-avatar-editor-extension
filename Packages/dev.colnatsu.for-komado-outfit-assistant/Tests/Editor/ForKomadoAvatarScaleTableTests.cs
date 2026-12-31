using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace ForKomadoTools.AvatarScale.Tests
{
    public class ForKomadoAvatarScaleTableTests
    {
        // 倍率がないと、GetMultiplierがエラーを出し、Test Runnerが失敗にする
        [Test]
        public void EveryPairHasMultiplier([Values] ForKomadoAvatar source, [Values] ForKomadoAvatar target)
        {
            Assert.That(ForKomadoAvatarScaleTable.GetMultiplier(source, target), Is.GreaterThan(0f));
        }
    }

    public class ForKomadoContextMenuTests
    {
        private const string ScaleMenu = "GameObject/アバター改変ツール詰め合わせ/衣装の大きさを合わせる（こまどアバター）";

        [TearDown]
        public void TearDown()
        {
            Selection.activeObject = null;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [Test]
        public void ScaleIsAddedToOutfitRootFromNamesAndUndone()
        {
            GameObject outfit = CreateOutfit("Lime", "Dress_Chocolat");
            Assert.IsTrue(EditorApplication.ExecuteMenuItem(ScaleMenu));
            var settings = outfit.GetComponent<ForKomadoAvatarScaleSettings>();
            Assert.AreEqual(ForKomadoAvatar.Chocolat, settings.SourceAvatar);
            Assert.AreEqual(ForKomadoAvatar.Lime, settings.TargetAvatar);
            Undo.PerformUndo();
            Assert.IsTrue(outfit.GetComponent<ForKomadoAvatarScaleSettings>() == null);
        }

        // 名前で見分けられないときに、初期値の倍率で大きさを変えない
        [TestCase("Lime", "Dress")]
        [TestCase("My avatar", "Dress_Chocolat")]
        [TestCase("My avatar", "Dress")]
        public void UnknownNamesDoNotChangeSize(string avatar, string outfitName)
        {
            GameObject outfit = CreateOutfit(avatar, outfitName);
            // 画面なしの実行では、案内のダイアログがAssertのログになる
            if (Application.isBatchMode) LogAssert.Expect(LogType.Assert, new Regex("名前から見分けられませんでした"));
            Assert.IsTrue(EditorApplication.ExecuteMenuItem(ScaleMenu));
            Assert.AreEqual(1f, outfit.GetComponent<ForKomadoAvatarScaleSettings>().Multiplier);
        }

        [Test]
        public void ExistingScaleSettingsAreKept()
        {
            GameObject outfit = CreateOutfit("Lime", "Dress_Chocolat");
            var settings = outfit.AddComponent<ForKomadoAvatarScaleSettings>();
            settings.SourceAvatar = ForKomadoAvatar.Plum;
            settings.TargetAvatar = ForKomadoAvatar.Chiffon;
            Assert.IsTrue(EditorApplication.ExecuteMenuItem(ScaleMenu));
            Assert.AreEqual(1, outfit.GetComponents<ForKomadoAvatarScaleSettings>().Length);
            Assert.AreEqual(ForKomadoAvatar.Plum, settings.SourceAvatar);
            Assert.AreEqual(ForKomadoAvatar.Chiffon, settings.TargetAvatar);
        }

        // 衣装の中のメッシュを選んだ状態にして、衣装のルートを返す
        private static GameObject CreateOutfit(string avatarName, string outfitName)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var descriptor = Type.GetType("VRC.SDK3.Avatars.Components.VRCAvatarDescriptor, VRCSDK3A", true);
            var avatar = new GameObject(avatarName, descriptor);
            var outfit = new GameObject(outfitName);
            outfit.transform.SetParent(avatar.transform);
            var mesh = new GameObject("Mesh", typeof(SkinnedMeshRenderer));
            mesh.transform.SetParent(outfit.transform);
            Undo.ClearAll();
            Selection.activeGameObject = mesh;
            return outfit;
        }
    }
}
