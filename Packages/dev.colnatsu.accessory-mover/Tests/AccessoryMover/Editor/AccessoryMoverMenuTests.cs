using System;
using System.IO;
using Kakinatsu.AccessoryMover.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;
using Adjuster = Kakinatsu.SkinnedMeshAdjuster.SkinnedMeshAdjuster;
using Pivot = Kakinatsu.VirtualPivot.VirtualPivot;

namespace Kakinatsu.AccessoryMover.Tests
{
    public sealed class AccessoryMoverMenuTests
    {
        private const string TempScene = "Assets/AccessoryMoverSavedScene.unity";
        private GameObject skinned, plain;

        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            skinned = new GameObject("Skinned", typeof(SkinnedMeshRenderer));
            plain = new GameObject("Plain", typeof(MeshRenderer));
            Undo.ClearAll();
        }

        [TearDown]
        public void TearDown()
        {
            Selection.objects = Array.Empty<Object>();
            Undo.ClearAll();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(TempScene);
        }

        [Test]
        public void MenuPicksComponentPerObjectAndUndoesOnce()
        {
            Selection.objects = new Object[] { skinned, plain };
            Assert.IsTrue(EditorApplication.ExecuteMenuItem(AccessoryMoverMenu.Menu));
            Assert.AreSame(skinned.GetComponent<SkinnedMeshRenderer>(), skinned.GetComponent<Adjuster>().target);
            Assert.IsNull(skinned.GetComponent<Pivot>());
            Assert.IsNotNull(plain.GetComponent<Pivot>());
            Assert.IsNull(plain.GetComponent<Adjuster>());
            Undo.PerformUndo();
            Assert.IsNull(skinned.GetComponent<Adjuster>());
            Assert.IsNull(plain.GetComponent<Pivot>());
        }

        [Test]
        public void ExistingVirtualPivotOnSkinnedMeshIsKept()
        {
            skinned.AddComponent<Pivot>();
            Assert.IsEmpty(AccessoryMoverMenu.Add(new[] { skinned }));
            Assert.IsNull(skinned.GetComponent<Adjuster>());
            Assert.AreEqual(1, skinned.GetComponents<Pivot>().Length);
        }

        // 統合前の Virtual Pivot 0.3.1 と 衣装の小物だけ動かすくん 0.1.0 で保存した設定を読み込めるか
        [Test]
        public void SettingsSavedBeforeMergeAreKept()
        {
            File.WriteAllText(TempScene, SavedScene);
            AssetDatabase.ImportAsset(TempScene);
            EditorSceneManager.OpenScene(TempScene, OpenSceneMode.Single);
            var item = GameObject.Find("Saved item");
            Assert.IsNotNull(item);
            Assert.AreEqual(new Vector3(1, 2, 3), item.GetComponent<Pivot>().localPivotPosition);
            var adjuster = item.GetComponent<Adjuster>();
            Assert.AreSame(item.GetComponent<SkinnedMeshRenderer>(), adjuster.target);
            Assert.AreEqual(new Vector3(0.1f, 0.2f, 0.3f), adjuster.adjustment.position);
            Assert.AreEqual(new Vector3(10, 20, 30), adjuster.adjustment.rotation);
            Assert.AreEqual(new Vector3(1.5f, 1.25f, 0.5f), adjuster.adjustment.scale);
            Assert.IsFalse(adjuster.uniformScale);
            Assert.IsTrue(adjuster.pivotInitialized);
            Assert.AreEqual(new Vector3(4, 5, 6), adjuster.boneLocalPivot);
            Assert.AreSame(item.transform, adjuster.referenceBone);
        }

        private const string SavedScene = @"%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!1 &100
GameObject:
  m_ObjectHideFlags: 0
  serializedVersion: 6
  m_Component:
  - component: {fileID: 101}
  - component: {fileID: 102}
  - component: {fileID: 103}
  - component: {fileID: 104}
  m_Layer: 0
  m_Name: Saved item
  m_TagString: Untagged
  m_IsActive: 1
--- !u!4 &101
Transform:
  m_GameObject: {fileID: 100}
  serializedVersion: 2
  m_LocalRotation: {x: 0, y: 0, z: 0, w: 1}
  m_LocalPosition: {x: 0, y: 0, z: 0}
  m_LocalScale: {x: 1, y: 1, z: 1}
  m_Children: []
  m_Father: {fileID: 0}
--- !u!137 &102
SkinnedMeshRenderer:
  m_GameObject: {fileID: 100}
  m_Enabled: 1
  serializedVersion: 2
  m_Mesh: {fileID: 0}
  m_Bones: []
--- !u!114 &103
MonoBehaviour:
  m_GameObject: {fileID: 100}
  m_Enabled: 1
  m_Script: {fileID: 11500000, guid: edd41c446e88d059b7ff769925d5cd08, type: 3}
  localPivotPosition: {x: 1, y: 2, z: 3}
--- !u!114 &104
MonoBehaviour:
  m_GameObject: {fileID: 100}
  m_Enabled: 1
  m_Script: {fileID: 11500000, guid: a3b2a2abc905b4249bd2fa277c8f2013, type: 3}
  target: {fileID: 102}
  adjustment:
    position: {x: 0.1, y: 0.2, z: 0.3}
    rotation: {x: 10, y: 20, z: 30}
    scale: {x: 1.5, y: 1.25, z: 0.5}
  uniformScale: 0
  pivotInitialized: 1
  boneLocalPivot: {x: 4, y: 5, z: 6}
  referenceBone: {fileID: 101}
";
    }
}
