using System.Linq;
using Kakinatsu.ShapeChangerShortcut.Editor;
using nadena.dev.modular_avatar.core;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace Kakinatsu.ShapeChangerShortcut.Tests
{
    public sealed class ShapeChangerShortcutTests
    {
        private const string TestPrefs = "Kakinatsu.ShapeChangerShortcut.Tests";
        private GameObject avatar, skirt, shoes;
        private SkinnedMeshRenderer body;

        [SetUp]
        public void SetUp()
        {
            ShapeChangerShortcutMemory.PrefsKey = TestPrefs;
            EditorPrefs.DeleteKey(TestPrefs);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            avatar = new GameObject("Avatar", typeof(Animator), typeof(VRCAvatarDescriptor));
            var outfit = Child(avatar, "Outfit");
            // 衣装に付属する素体は、階層が深いので選ばれない
            AddMesh(Child(outfit, "Body_base"), "Hip_OFF");
            body = AddMesh(Child(avatar, "Body_Base"), "Breast_big", "Hip_OFF", "Foot_HighHeel");
            skirt = Child(outfit, "Skirt");
            AddMesh(skirt, "Skirt_long");
            shoes = Child(outfit, "HighHeels");
            AddMesh(shoes, "Dummy");
            Undo.ClearAll();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var window in Resources.FindObjectsOfTypeAll<ShapeChangerShortcutWindow>()) window.Close();
            EditorPrefs.DeleteKey(TestPrefs);
            ShapeChangerShortcutMemory.PrefsKey = ShapeChangerShortcutMemory.DefaultPrefsKey;
            Selection.objects = System.Array.Empty<Object>();
            Undo.ClearAll();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [Test]
        public void MenuOpensWindowAndFindsBody()
        {
            Selection.objects = new Object[] { skirt, shoes };
            Assert.IsTrue(EditorApplication.ExecuteMenuItem(ShapeChangerShortcutWindow.Menu));
            Assert.AreEqual(1, Resources.FindObjectsOfTypeAll<ShapeChangerShortcutWindow>().Length);
            Assert.AreSame(body, ShapeChangerShortcutOperations.FindBody(avatar.transform, new[] { skirt }));
        }

        [Test]
        public void ApplyAddsToEverySelectedClothesAndUndoesOnce()
        {
            var added = Apply(new[] { skirt, shoes }, Hide("Hip_OFF"), Set("Foot_HighHeel", 100));
            Assert.AreEqual(4, added);
            foreach (var clothes in new[] { skirt, shoes })
            {
                var changer = clothes.GetComponent<ModularAvatarShapeChanger>();
                Assert.AreEqual(new[] { "Hip_OFF", "Foot_HighHeel" }, changer.Shapes.Select(s => s.ShapeName));
                Assert.AreEqual(new[] { ShapeChangeType.Delete, ShapeChangeType.Set }, changer.Shapes.Select(s => s.ChangeType));
                Assert.AreEqual(100, changer.Shapes[1].Value);
                Assert.IsTrue(changer.Shapes.All(s => s.Object.Get(changer) == body.gameObject));
            }
            Undo.PerformUndo();
            Assert.IsNull(skirt.GetComponent<ModularAvatarShapeChanger>());
            Assert.IsNull(shoes.GetComponent<ModularAvatarShapeChanger>());
        }

        [Test]
        public void ExistingSettingsAreKept()
        {
            Apply(new[] { skirt }, Set("Hip_OFF", 30));
            Assert.AreEqual(1, Apply(new[] { skirt }, Hide("Hip_OFF"), Set("Foot_HighHeel", 100)));
            var changer = skirt.GetComponents<ModularAvatarShapeChanger>().Single();
            Assert.AreEqual(2, changer.Shapes.Count);
            Assert.AreEqual(ShapeChangeType.Set, changer.Shapes[0].ChangeType);
            Assert.AreEqual(30, changer.Shapes[0].Value);
            Assert.IsTrue(Row(new[] { skirt }, false, "Hip_OFF").configured);
            // 片方だけに付いているなら、もう片方に足せる
            Assert.IsFalse(Row(new[] { skirt, shoes }, false, "Hip_OFF").configured);
        }

        [Test]
        public void InvertedChangerIsNotReused()
        {
            var inverted = skirt.AddComponent<ModularAvatarShapeChanger>();
            inverted.Inverted = true;
            Apply(new[] { skirt }, Hide("Hip_OFF"));
            Assert.IsEmpty(inverted.Shapes);
            Assert.AreEqual(2, skirt.GetComponents<ModularAvatarShapeChanger>().Length);
        }

        [Test]
        public void LastKeysAreRememberedSeparatelyForShoes()
        {
            ShapeChangerShortcutMemory.Remember(false, new[] { Hide("hip_off") });
            ShapeChangerShortcutMemory.Remember(true, new[] { Set("Foot_HighHeel", 80) });

            var first = ShapeChangerShortcutOperations.BuildRows(new[] { skirt }, body, false)[0];
            Assert.AreEqual("Hip_OFF", first.setting.name);
            Assert.IsTrue(first.selected);
            Assert.IsFalse(Row(new[] { skirt }, false, "Foot_HighHeel").selected);

            first = ShapeChangerShortcutOperations.BuildRows(new[] { shoes }, body, true)[0];
            Assert.AreEqual("Foot_HighHeel", first.setting.name);
            Assert.AreEqual(80, first.setting.value);
            Assert.IsTrue(first.selected);
            Assert.IsFalse(Row(new[] { shoes }, true, "Hip_OFF").selected);

            // もっと前に使ったキーは、上に並ぶだけでチェックは付かない
            ShapeChangerShortcutMemory.Remember(false, new[] { Set("Breast_big", 50) });
            var rows = ShapeChangerShortcutOperations.BuildRows(new[] { skirt }, body, false);
            Assert.AreEqual(new[] { "Breast_big", "Hip_OFF", "Foot_HighHeel" }, rows.Select(r => r.setting.name));
            Assert.AreEqual(new[] { true, false, false }, rows.Select(r => r.selected));
        }

        [Test]
        public void FirstUseChecksNothingAndPicksTypeFromName()
        {
            var rows = ShapeChangerShortcutOperations.BuildRows(new[] { skirt }, body, false);
            Assert.IsFalse(rows.Any(r => r.selected));
            Assert.AreEqual("Hip_OFF", rows[0].setting.name);
            Assert.AreEqual(ShapeChangeType.Delete, rows[0].setting.type);
            Assert.AreEqual(ShapeChangeType.Set, rows.Single(r => r.setting.name == "Foot_HighHeel").setting.type);
        }

        [TestCase("Hip_OFF", true)]
        [TestCase("hip_off", true)]
        [TestCase("HipOFF", true)]
        [TestCase("Waist_offset", false)]
        [TestCase("Foot_HighHeel", false)]
        public void HideNames(string name, bool expected) =>
            Assert.AreEqual(expected, ShapeChangerShortcutOperations.LooksLikeHide(name));

        [TestCase("Mesh", new[] { "Foot.L", "Toe.L" }, true)]
        [TestCase("Mesh", new[] { "LowerLeg.L", "Foot.L" }, true)]
        [TestCase("Mesh", new[] { "Hips", "UpperLeg.L", "Foot.L" }, false)]
        [TestCase("Socks", new[] { "Foot.L" }, false)]
        [TestCase("Boots", new string[0], true)]
        [TestCase("Skirt", new string[0], false)]
        public void ShoesAreGuessed(string name, string[] bones, bool expected)
        {
            var clothes = Child(avatar, name);
            var renderer = clothes.AddComponent<SkinnedMeshRenderer>();
            renderer.bones = bones.Select(b => Child(avatar, b).transform).ToArray();
            Assert.AreEqual(expected, ShapeChangerShortcutOperations.LooksLikeShoes(clothes));
        }

        [Test]
        public void UnusableSelectionsAreExplained()
        {
            Assert.IsNotNull(ShapeChangerShortcutOperations.FindAvatar(new[] { avatar }, out _));
            Assert.IsNotNull(ShapeChangerShortcutOperations.FindAvatar(new[] { new GameObject("Outside") }, out _));
            Assert.IsNull(ShapeChangerShortcutOperations.FindAvatar(new[] { skirt, shoes }, out var found));
            Assert.AreSame(avatar.transform, found);
            Assert.IsNotNull(ShapeChangerShortcutOperations.CheckBody(found, new[] { body.gameObject }, body));
            Assert.IsTrue(ShapeChangerShortcutOperations.HoldsSeveralClothes(skirt.transform.parent.gameObject));
            Assert.IsFalse(ShapeChangerShortcutOperations.HoldsSeveralClothes(skirt));
        }

        private int Apply(GameObject[] targets, params ShapeSetting[] settings) =>
            ShapeChangerShortcutOperations.Apply(targets, body, settings);

        private ShapeRow Row(GameObject[] targets, bool forShoes, string name) =>
            ShapeChangerShortcutOperations.BuildRows(targets, body, forShoes).Single(r => r.setting.name == name);

        private static ShapeSetting Hide(string name) => new ShapeSetting { name = name, type = ShapeChangeType.Delete };

        private static ShapeSetting Set(string name, float value) =>
            new ShapeSetting { name = name, type = ShapeChangeType.Set, value = value };

        private static GameObject Child(GameObject parent, string name)
        {
            var child = new GameObject(name);
            child.transform.SetParent(parent.transform, false);
            return child;
        }

        private static SkinnedMeshRenderer AddMesh(GameObject target, params string[] shapes)
        {
            var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }, triangles = new[] { 0, 1, 2 } };
            foreach (var shape in shapes) mesh.AddBlendShapeFrame(shape, 100, new Vector3[3], null, null);
            var renderer = target.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            return renderer;
        }
    }
}
