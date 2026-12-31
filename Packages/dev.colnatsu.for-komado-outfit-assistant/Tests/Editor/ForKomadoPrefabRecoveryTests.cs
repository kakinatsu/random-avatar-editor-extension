using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ForKomadoTools.AvatarScale.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ForKomadoTools.AvatarScale.Tests
{
    public class ForKomadoPrefabRecoveryTests
    {
        private const string Folder = "Assets/ForKomadoPrefabRecoveryTests";
        private const string BasePath = Folder + "/Avatar.prefab";
        private const string VariantPath = Folder + "/Variant.prefab";
        private const string SecondPath = Folder + "/Second.prefab";
        private string _backup;

        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Folder);
            AssetDatabase.CreateFolder("Assets", "ForKomadoPrefabRecoveryTests");
        }

        [TearDown]
        public void TearDown()
        {
            StageUtility.GoToMainStage();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Folder);
            if (_backup != null) Directory.Delete(_backup, true);
            _backup = null;
        }

        [Test]
        public void ScriptGuidsMatch()
        {
            foreach (ForKomadoPrefabRecovery.Kind kind in new[] { ForKomadoPrefabRecovery.Material, ForKomadoPrefabRecovery.Menu })
            {
                var script = AssetDatabase.LoadAssetAtPath<MonoScript>(AssetDatabase.GUIDToAssetPath(kind.Guid));
                Assert.AreEqual(kind.Type, script.GetClass());
            }
        }

        [Test]
        public void RestoresValuesFromSceneInstanceAndKeepsOriginal([Values("\n", "\r\n")] string newLine)
        {
            SaveBase();
            string healthy = File.ReadAllText(BasePath).Replace("\r\n", "\n").Replace("\n", newLine);
            string broken = Break(BasePath, newLine);
            GameObject instance = Instantiate(BasePath);
            Assert.AreEqual(2, MissingCount(instance));

            List<ForKomadoPrefabRecovery.Item> items = ForKomadoPrefabRecovery.Find(instance);
            Assert.AreEqual(2, items.Count);
            Assert.IsFalse(items.Any(item => item.Replaced));
            _backup = ForKomadoPrefabRecovery.Restore(items);

            Assert.AreEqual(healthy, File.ReadAllText(BasePath));
            Assert.AreEqual(broken, File.ReadAllText($"{_backup}/{BasePath}"));
            AssertValues(instance);
            AssertValues(AssetDatabase.LoadAssetAtPath<GameObject>(BasePath));
            Assert.IsEmpty(ForKomadoPrefabRecovery.Find(instance));
        }

        [Test]
        public void RestoresFromPrefabAsset()
        {
            SaveBase();
            Break(BasePath);
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(BasePath);
            _backup = ForKomadoPrefabRecovery.Restore(ForKomadoPrefabRecovery.Find(asset));
            AssertValues(AssetDatabase.LoadAssetAtPath<GameObject>(BasePath));
        }

        [Test]
        public void RestoresInPrefabStage()
        {
            SaveBase();
            Break(BasePath);
            PrefabStage stage = PrefabStageUtility.OpenPrefab(BasePath);
            List<ForKomadoPrefabRecovery.Item> items = ForKomadoPrefabRecovery.Find(stage.prefabContentsRoot);
            Assert.AreEqual(2, items.Count);
            _backup = ForKomadoPrefabRecovery.Restore(items);
            AssertValues(AssetDatabase.LoadAssetAtPath<GameObject>(BasePath));
        }

        // Variantで足した設定は、元のPrefabでなくVariantのファイルにある
        [Test]
        public void RestoresComponentsAddedInVariant()
        {
            GameObject avatar = CreateAvatar();
            PrefabUtility.SaveAsPrefabAsset(avatar, BasePath);
            UnityEngine.Object.DestroyImmediate(avatar);
            GameObject variant = Instantiate(BasePath);
            AddSettings(variant);
            PrefabUtility.SaveAsPrefabAsset(variant, VariantPath);
            UnityEngine.Object.DestroyImmediate(variant);
            string original = File.ReadAllText(BasePath);
            Break(VariantPath);

            GameObject instance = Instantiate(VariantPath);
            List<ForKomadoPrefabRecovery.Item> items = ForKomadoPrefabRecovery.Find(instance);
            Assert.AreEqual(2, items.Count);
            Assert.IsTrue(items.All(item => item.Path == VariantPath));
            _backup = ForKomadoPrefabRecovery.Restore(items);
            AssertValues(instance);
            Assert.AreEqual(original, File.ReadAllText(BasePath));
        }

        // 設定し直した人のアバターで、設定やメニューを2つにしない
        [Test]
        public void ReplacedSettingsAreNotOffered([Values] bool inVariant)
        {
            if (inVariant)
            {
                GameObject avatar = CreateAvatar();
                PrefabUtility.SaveAsPrefabAsset(avatar, BasePath);
                UnityEngine.Object.DestroyImmediate(avatar);
                GameObject variant = Instantiate(BasePath);
                AddSettings(variant);
                PrefabUtility.SaveAsPrefabAsset(variant, VariantPath);
                UnityEngine.Object.DestroyImmediate(variant);
            }
            else SaveBase();

            string path = inVariant ? VariantPath : BasePath;
            Break(path);
            GameObject instance = Instantiate(path);
            Transform outfit = instance.transform.Find("Outfit");
            outfit.gameObject.AddComponent<ForKomadoMaterialMatchSettings>();
            Assert.IsTrue(ForKomadoPrefabRecovery.Find(instance).Single(item => item.Kind == ForKomadoPrefabRecovery.Material).Replaced);
            Assert.IsFalse(ForKomadoPrefabRecovery.Find(instance).Single(item => item.Kind == ForKomadoPrefabRecovery.Menu).Replaced);

            // 同じPrefabを使う別のアバターが古いままでも、戻す対象にしない
            Instantiate(path);
            Assert.IsTrue(ForKomadoPrefabRecovery.FindInOpenScenes().Single(item => item.Kind == ForKomadoPrefabRecovery.Material).Replaced);

            var menu = new GameObject("New menu").AddComponent<ForKomadoOutfitMenuMarker>();
            menu.transform.SetParent(outfit);
            menu.OutfitRoot = outfit.gameObject;
            Assert.IsTrue(ForKomadoPrefabRecovery.Find(instance).All(item => item.Replaced));
        }

        [Test]
        public void SimilarMissingScriptIsReportedButNotRewritten()
        {
            SaveBase();
            Break(BasePath);
            Edit(text => text.Replace("  copyOutline:", "  otherField:"));
            string before = File.ReadAllText(BasePath);
            List<ForKomadoPrefabRecovery.Item> items = ForKomadoPrefabRecovery.Find(Instantiate(BasePath));
            ForKomadoPrefabRecovery.Item material = items.Single(item => item.Kind == ForKomadoPrefabRecovery.Material);
            Assert.IsTrue(material.Uncertain);
            Assert.IsFalse(material.CanRestore);
            Assert.IsTrue(items.Single(item => item.Kind == ForKomadoPrefabRecovery.Menu).CanRestore);
            Assert.Throws<InvalidOperationException>(() => ForKomadoPrefabRecovery.Restore(items));
            Assert.AreEqual(before, File.ReadAllText(BasePath));
        }

        // 手がかりが名前だけなら知らせ、何もなければ何も出さない
        [TestCase("お着替えメニュー [for こまど自動生成]", 1)]
        [TestCase("Other", 0)]
        public void UnrelatedMissingScriptIsIgnoredUnlessNamed(string name, int expected)
        {
            SaveBase();
            Break(BasePath);
            Edit(text =>
            {
                foreach (string field in ForKomadoPrefabRecovery.Material.Fields.Concat(ForKomadoPrefabRecovery.Menu.Fields))
                    text = text.Replace($"  {field}:", $"  other{field}:");
                return text;
            });
            GameObject instance = Instantiate(BasePath);
            instance.transform.Find("Outfit").GetChild(0).name = name;
            List<ForKomadoPrefabRecovery.Item> items = ForKomadoPrefabRecovery.Find(instance);
            Assert.AreEqual(expected, items.Count);
            Assert.IsTrue(items.All(item => item.Uncertain));
        }

        [Test]
        public void ChangedPrefabIsLeftAsIs()
        {
            SaveBase();
            Break(BasePath);
            List<ForKomadoPrefabRecovery.Item> items = ForKomadoPrefabRecovery.Find(Instantiate(BasePath));
            string changed = File.ReadAllText(BasePath).Replace("  copyOutline:", "  otherField:");
            File.WriteAllText(BasePath, changed);
            Assert.Throws<InvalidOperationException>(() => ForKomadoPrefabRecovery.Restore(items));
            Assert.AreEqual(changed, File.ReadAllText(BasePath));
        }

        [Test]
        public void ReadOnlyPrefabIsLeftAsIs()
        {
            SaveBase();
            string broken = Break(BasePath);
            List<ForKomadoPrefabRecovery.Item> items = ForKomadoPrefabRecovery.Find(Instantiate(BasePath));
            string[] before = Backups();
            File.SetAttributes(BasePath, FileAttributes.ReadOnly);
            try
            {
                var exception = Assert.Throws<InvalidOperationException>(() => ForKomadoPrefabRecovery.Restore(items));
                StringAssert.Contains("Prefabは元のままです", exception.Message);
                Assert.AreEqual(broken, File.ReadAllText(BasePath));
            }
            finally
            {
                File.SetAttributes(BasePath, FileAttributes.Normal);
                _backup = Backups().Except(before).SingleOrDefault();
            }
        }

        // 1つでも書き込めなければ、ほかのPrefabも変えない
        [Test]
        public void NothingIsRewrittenWhenOnePrefabIsReadOnly()
        {
            SaveBase();
            AssetDatabase.CopyAsset(BasePath, SecondPath);
            string first = Break(BasePath);
            string second = Break(SecondPath);
            Instantiate(BasePath);
            Instantiate(SecondPath);
            List<ForKomadoPrefabRecovery.Item> items = ForKomadoPrefabRecovery.FindInOpenScenes();
            Assert.AreEqual(4, items.Count);
            string[] before = Backups();
            File.SetAttributes(SecondPath, FileAttributes.ReadOnly);
            try
            {
                Assert.Throws<InvalidOperationException>(() => ForKomadoPrefabRecovery.Restore(items));
                Assert.AreEqual(first, File.ReadAllText(BasePath));
                Assert.AreEqual(second, File.ReadAllText(SecondPath));
            }
            finally
            {
                File.SetAttributes(SecondPath, FileAttributes.Normal);
            }

            CollectionAssert.AreEqual(before, Backups());
            _backup = ForKomadoPrefabRecovery.Restore(items);
            AssertValues(AssetDatabase.LoadAssetAtPath<GameObject>(BasePath));
            AssertValues(AssetDatabase.LoadAssetAtPath<GameObject>(SecondPath));
        }

        private static void Edit(Func<string, string> edit)
        {
            File.WriteAllText(BasePath, edit(File.ReadAllText(BasePath)));
            AssetDatabase.ImportAsset(BasePath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        }

        private static string[] Backups() =>
            Directory.Exists(ForKomadoPrefabRecovery.BackupFolder)
                ? Directory.GetDirectories(ForKomadoPrefabRecovery.BackupFolder)
                : Array.Empty<string>();

        private static GameObject CreateAvatar()
        {
            var avatar = new GameObject("Avatar");
            var body = new GameObject("Body_base", typeof(SkinnedMeshRenderer));
            body.transform.SetParent(avatar.transform);
            new GameObject("Outfit").transform.SetParent(avatar.transform);
            return avatar;
        }

        private static void AddSettings(GameObject avatar)
        {
            GameObject outfit = avatar.transform.Find("Outfit").gameObject;
            var settings = outfit.AddComponent<ForKomadoMaterialMatchSettings>();
            settings.BodyRenderer = avatar.GetComponentInChildren<SkinnedMeshRenderer>();
            settings.SourceMaterialIndex = 2;
            settings.CopyShadow = false;
            var menu = new GameObject("お着替えメニュー [for こまど自動生成]");
            menu.transform.SetParent(outfit.transform);
            var marker = menu.AddComponent<ForKomadoOutfitMenuMarker>();
            marker.OutfitRoot = outfit;
            marker.AvatarRoot = avatar;
            marker.IconAssetFolder = "Assets/アイコン";
            marker.GeneratedTargets.Add(outfit);
        }

        private static void SaveBase()
        {
            GameObject avatar = CreateAvatar();
            AddSettings(avatar);
            PrefabUtility.SaveAsPrefabAsset(avatar, BasePath);
            UnityEngine.Object.DestroyImmediate(avatar);
        }

        // 前のバージョンで保存した状態にする
        private static string Break(string path, string newLine = "\n")
        {
            string text = File.ReadAllText(path).Replace("\r\n", "\n");
            foreach (ForKomadoPrefabRecovery.Kind kind in new[] { ForKomadoPrefabRecovery.Material, ForKomadoPrefabRecovery.Menu })
            {
                var script = new Regex($@"m_Script: \{{fileID: 11500000, guid: {kind.Guid}, type: 3\}}");
                Assert.AreEqual(1, script.Matches(text).Count);
                text = script.Replace(text, "m_Script: {fileID: 0}");
            }

            text = text.Replace("\n", newLine);
            // 読み込み済みの設定のm_Scriptを空にして読み込み直すと、Unityが異常終了する。先に消して、初めて読み込む形にする
            AssetDatabase.DeleteAsset(path);
            File.WriteAllText(path, text);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            return text;
        }

        private static GameObject Instantiate(string path) =>
            (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path));

        private static int MissingCount(GameObject root) =>
            root.GetComponentsInChildren<Transform>(true)
                .Sum(transform => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transform.gameObject));

        private static void AssertValues(GameObject avatar)
        {
            Assert.AreEqual(0, MissingCount(avatar));
            Transform outfit = avatar.transform.Find("Outfit");
            var settings = outfit.GetComponent<ForKomadoMaterialMatchSettings>();
            Assert.AreSame(avatar.GetComponentInChildren<SkinnedMeshRenderer>(), settings.BodyRenderer);
            Assert.AreEqual(2, settings.SourceMaterialIndex);
            Assert.IsFalse(settings.CopyShadow);
            Assert.IsTrue(settings.CopyOutline);
            var marker = outfit.GetComponentInChildren<ForKomadoOutfitMenuMarker>(true);
            Assert.AreSame(outfit.gameObject, marker.OutfitRoot);
            Assert.AreSame(avatar, marker.AvatarRoot);
            Assert.AreEqual("Assets/アイコン", marker.IconAssetFolder);
            CollectionAssert.AreEqual(new[] { outfit.gameObject }, marker.GeneratedTargets);
        }
    }
}
