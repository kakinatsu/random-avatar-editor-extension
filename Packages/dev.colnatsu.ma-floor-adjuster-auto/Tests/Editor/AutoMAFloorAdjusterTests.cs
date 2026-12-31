using System.Collections.Generic;
using System.Linq;
using nadena.dev.modular_avatar.core;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace COLCOLCOLCOL.MAFloorAdjusterAuto.Tests
{
    public sealed class AutoMAFloorAdjusterTests
    {
        private const string NewName = "MA Floor Adjuster Auto";
        // 1.2.0-alpha.1までの名前。利用者のアバターに残っているので、変えない
        private const string OldName = "COLCOLCOLCOL Floor Adjuster";
        private const string TemplateGuid = "3d42ba35d9ff1284ab2067facd65e037";

        private VRCAvatarDescriptor avatar;
        private GameObject template;
        private Avatar human;

        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            template = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(TemplateGuid));
            var root = new GameObject("Avatar");
            human = BuildHuman(root);
            root.AddComponent<Animator>().avatar = human;
            avatar = root.AddComponent<VRCAvatarDescriptor>();
            // 最下点は y = 0.05
            var shoe = GameObject.CreatePrimitive(PrimitiveType.Cube);
            shoe.transform.SetParent(root.transform, false);
            shoe.transform.localScale = Vector3.one * 0.1f;
            shoe.transform.localPosition = Vector3.up * 0.1f;
        }

        [TearDown]
        public void TearDown()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Object.DestroyImmediate(human);
        }

        [Test]
        public void ApplyAddsNewNameAndRemoveDeletesIt()
        {
            Apply();
            Assert.AreEqual(NewName, Adjusters().Single().name);
            Assert.AreEqual(0.05f, Adjusters().Single().transform.position.y, 0.001f);
            Assert.IsTrue(AutoMAFloorAdjuster.Remove(avatar, out _));
            Assert.IsEmpty(Adjusters());
        }

        [Test]
        public void ApplyKeepsOldNamedObjectAndRenamesIt()
        {
            GameObject old = AddAdjuster(OldName);
            Apply();
            Assert.AreSame(old, Adjusters().Single().gameObject);
            Assert.AreEqual(NewName, old.name);
            Assert.AreEqual(0.05f, old.transform.position.y, 0.001f);
        }

        [Test]
        public void RemoveDeletesOldNamedObject()
        {
            AddAdjuster(OldName);
            Assert.IsTrue(AutoMAFloorAdjuster.Remove(avatar, out _));
            Assert.IsEmpty(Adjusters());
        }

        [Test]
        public void OtherFloorAdjusterIsNotTouched()
        {
            AddAdjuster("Mine");
            Assert.IsFalse(AutoMAFloorAdjuster.Apply(avatar, template, false, out _));
            Assert.IsFalse(AutoMAFloorAdjuster.Remove(avatar, out _));
            Assert.AreEqual("Mine", Adjusters().Single().name);
        }

        private void Apply() =>
            Assert.IsTrue(AutoMAFloorAdjuster.Apply(avatar, template, false, out string result), result);

        private ModularAvatarFloorAdjuster[] Adjusters() =>
            avatar.GetComponentsInChildren<ModularAvatarFloorAdjuster>(true);

        private GameObject AddAdjuster(string name)
        {
            var target = new GameObject(name, typeof(ModularAvatarFloorAdjuster));
            target.transform.SetParent(avatar.transform, false);
            return target;
        }

        private static Avatar BuildHuman(GameObject root)
        {
            var bones = new Dictionary<HumanBodyBones, Transform>();
            Transform Bone(HumanBodyBones bone, Transform parent, float x, float y)
            {
                Transform transform = new GameObject(bone.ToString()).transform;
                transform.SetParent(parent, false);
                transform.localPosition = new Vector3(x, y, 0f);
                bones.Add(bone, transform);
                return transform;
            }

            Transform hips = Bone(HumanBodyBones.Hips, root.transform, 0f, 1f);
            Transform spine = Bone(HumanBodyBones.Spine, hips, 0f, 0.2f);
            Bone(HumanBodyBones.Head, spine, 0f, 0.5f);
            Transform arm = Bone(HumanBodyBones.LeftUpperArm, spine, -0.2f, 0.3f);
            Bone(HumanBodyBones.LeftHand, Bone(HumanBodyBones.LeftLowerArm, arm, -0.3f, 0f), -0.25f, 0f);
            arm = Bone(HumanBodyBones.RightUpperArm, spine, 0.2f, 0.3f);
            Bone(HumanBodyBones.RightHand, Bone(HumanBodyBones.RightLowerArm, arm, 0.3f, 0f), 0.25f, 0f);
            Transform leg = Bone(HumanBodyBones.LeftUpperLeg, hips, -0.09f, -0.05f);
            Bone(HumanBodyBones.LeftFoot, Bone(HumanBodyBones.LeftLowerLeg, leg, 0f, -0.45f), 0f, -0.45f);
            leg = Bone(HumanBodyBones.RightUpperLeg, hips, 0.09f, -0.05f);
            Bone(HumanBodyBones.RightFoot, Bone(HumanBodyBones.RightLowerLeg, leg, 0f, -0.45f), 0f, -0.45f);

            Avatar human = AvatarBuilder.BuildHumanAvatar(root, new HumanDescription
            {
                human = bones.Select(pair => new HumanBone
                {
                    boneName = pair.Value.name,
                    humanName = HumanTrait.BoneName[(int)pair.Key],
                    limit = new HumanLimit { useDefaultValues = true }
                }).ToArray(),
                skeleton = root.GetComponentsInChildren<Transform>().Select(transform => new SkeletonBone
                {
                    name = transform.name,
                    position = transform.localPosition,
                    rotation = transform.localRotation,
                    scale = transform.localScale
                }).ToArray(),
                upperArmTwist = 0.5f, lowerArmTwist = 0.5f, upperLegTwist = 0.5f, lowerLegTwist = 0.5f,
                armStretch = 0.05f, legStretch = 0.05f
            });
            Assert.IsTrue(human.isValid && human.isHuman);
            return human;
        }
    }
}
