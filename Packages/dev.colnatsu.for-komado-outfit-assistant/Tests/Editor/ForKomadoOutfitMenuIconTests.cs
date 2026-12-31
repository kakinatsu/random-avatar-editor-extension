using System;
using System.Collections;
using System.IO;
using System.Linq;
using ForKomadoTools.AvatarScale.Editor;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using nadena.dev.ndmf.platform;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.TestTools;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

namespace ForKomadoTools.AvatarScale.Tests
{
    public class ForKomadoOutfitMenuIconTests
    {
        private const string Folder = "Assets/ForKomadoOutfitMenuIconTests";
        // 0.22.0-alpha.3までのアイコンの保存先
        private const string SavedRoot = "Assets/COLCOLCOLCOL/for こまど お着替えアシスト Generated/Icons";
        private const string SavedFolder = SavedRoot + "/Test_00000000";
        private bool _hadAuthorFolder;
        private GameObject _avatar;
        private GameObject _outfit;
        private GameObject _red;
        private GameObject _green;

        // MAのメニューのInspectorは、エディタの1フレームに5秒を超えると例外を出す。テストごとにフレームを進める
        [UnitySetUp]
        public IEnumerator NextFrame()
        {
            yield return null;
        }

        [SetUp]
        public void SetUp()
        {
            _hadAuthorFolder = AssetDatabase.IsValidFolder("Assets/COLCOLCOLCOL");
            if (!ForKomadoOutfitMenuUtility.IsAvatarMenuCreatorAvailable(out string error))
            {
                Assert.Ignore(error);
            }

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Folder);
            AssetDatabase.CreateFolder("Assets", "ForKomadoOutfitMenuIconTests");
            _avatar = new GameObject("Avatar", typeof(Animator), typeof(VRCAvatarDescriptor));
            _outfit = new GameObject("Outfit");
            _outfit.transform.SetParent(_avatar.transform);
            _red = Cube("Red", Color.red);
            _green = Cube("Green", Color.green);
        }

        [TearDown]
        public void TearDown()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Folder);
            AssetDatabase.DeleteAsset(SavedFolder);
            if (!_hadAuthorFolder) AssetDatabase.DeleteAsset("Assets/COLCOLCOLCOL");
        }

        [Test]
        public void NewMenuRendersIconsOnBuildWithoutSavingFiles()
        {
            string[] before = AssetDatabase.GetAllAssetPaths();
            Create(true, _red, _green);

            CollectionAssert.AreEquivalent(before, AssetDatabase.GetAllAssetPaths());
            Assert.IsNull(ToggleIcon(_red));
            VRCExpressionsMenu.Control menu = Build();
            AssertUploadable(menu.icon);
            Texture2D red = menu.subMenu.controls.Single(control => control.name == "Red").icon;
            Texture2D green = menu.subMenu.controls.Single(control => control.name == "Green").icon;
            AssertUploadable(red);
            AssertUploadable(green);
            // 簡易アイコンではなく、それぞれの対象が写っている
            Color redCenter = Center(red);
            Color greenCenter = Center(green);
            Assert.Greater(redCenter.r, redCenter.g + 0.4f, redCenter.ToString());
            Assert.Greater(greenCenter.g, greenCenter.r + 0.4f, greenCenter.ToString());
            // 元のSceneは変えない
            Assert.IsNull(ToggleIcon(_red));
        }

        [Test]
        public void PagesGetTheOutfitIcon()
        {
            GameObject[] targets = Enumerable.Range(0, 9).Select(index => Cube("Item" + index, Color.blue)).ToArray();
            Create(true, targets);
            VRCExpressionsMenu.Control menu = Build();
            Assert.AreEqual(2, menu.subMenu.controls.Count);
            foreach (VRCExpressionsMenu.Control page in menu.subMenu.controls) AssertUploadable(page.icon);
        }

        [Test]
        public void MenuWithSavedIconsKeepsThemWithoutUpdate()
        {
            Texture2D saved = CreateSavedMenu();
            VRCExpressionsMenu.Control menu = Build();
            Assert.AreSame(saved, menu.icon);
            Assert.AreSame(saved, menu.subMenu.controls.Single(control => control.name == "Red").icon);
            // アイコンのない項目に、勝手に付けない
            Assert.IsNull(menu.subMenu.controls.Single(control => control.name == "Green").icon);

            Create(false, _red, _green);
            Assert.AreSame(saved, ToggleIcon(_red));
            Assert.AreEqual(SavedFolder, Marker().IconAssetFolder);
        }

        [Test]
        public void UpdateReplacesSavedIconsAndKeepsIconsSetByHand()
        {
            CreateSavedMenu();
            Texture2D byHand = SaveIcon(Folder + "/Hand.png");
            SetToggleIcon(_green, byHand);

            Create(true, _red, _green);

            Assert.IsNull(ToggleIcon(_red));
            Assert.AreSame(byHand, ToggleIcon(_green));
            VRCExpressionsMenu.Control menu = Build();
            Color redCenter = Center(menu.subMenu.controls.Single(control => control.name == "Red").icon);
            Assert.Greater(redCenter.r, redCenter.g + 0.4f, redCenter.ToString());
            Assert.AreSame(byHand, menu.subMenu.controls.Single(control => control.name == "Green").icon);
            // 更新しても、保存済みのファイルは消さない。削除を選んだときだけ消す
            Assert.IsTrue(File.Exists(SavedFolder + "/00_Outfit.png"));
            Assert.IsTrue(ForKomadoOutfitMenuUtility.DeleteGeneratedMenu(_outfit, true));
            Assert.IsFalse(AssetDatabase.IsValidFolder(SavedFolder));
        }

        [Test]
        public void MenuWithoutIconsStaysWithoutIcons()
        {
            Create(false, _red);
            VRCExpressionsMenu.Control menu = Build();
            Assert.IsNull(menu.icon);
            Assert.IsNull(menu.subMenu.controls.Single().icon);
        }

        private GameObject Cube(string name, Color color)
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            cube.transform.SetParent(_outfit.transform);
            var material = new Material(Shader.Find("Unlit/Color")) { color = color };
            AssetDatabase.CreateAsset(material, $"{Folder}/{name}.mat");
            cube.GetComponent<Renderer>().sharedMaterial = material;
            return cube;
        }

        private void Create(bool renderIcons, params GameObject[] targets)
        {
            ForKomadoOutfitMenuUtility.CreateOrUpdate(_avatar, _outfit, targets, renderIcons);
            // 作ったメニューを選んだままだと、MAのInspectorが開き、下の時間制限にかかりやすい
            Selection.activeObject = null;
        }

        private ForKomadoOutfitMenuMarker Marker() => ForKomadoOutfitMenuUtility.FindGeneratedMarker(_outfit);

        // 0.22.0-alpha.3までのツールが作ったメニューと同じ状態にする。GreenだけはアイコンなしでRedと並べる
        private Texture2D CreateSavedMenu()
        {
            Create(false, _red, _green);
            string current = "Assets";
            foreach (string segment in SavedFolder.Split('/').Skip(1))
            {
                if (!AssetDatabase.IsValidFolder(current + "/" + segment)) AssetDatabase.CreateFolder(current, segment);
                current += "/" + segment;
            }

            Texture2D saved = SaveIcon(SavedFolder + "/00_Outfit.png");
            Marker().IconAssetFolder = SavedFolder;
            Marker().GetComponent<ModularAvatarMenuItem>().PortableControl.Icon = saved;
            SetToggleIcon(_red, saved);
            return saved;
        }

        private static Texture2D SaveIcon(string path)
        {
            var texture = new Texture2D(256, 256);
            File.WriteAllBytes(path, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(path);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private object ToggleMenu(GameObject target)
        {
            ForKomadoOutfitMenuMarker marker = Marker();
            Component creator = marker.GeneratedCreators[marker.GeneratedTargets.IndexOf(target)]
                .GetComponent("AvatarToggleMenuCreator");
            return creator.GetType().GetField("AvatarToggleMenu").GetValue(creator);
        }

        private Texture2D ToggleIcon(GameObject target)
        {
            object menu = ToggleMenu(target);
            var icon = (Texture2D)menu.GetType().GetField("ToggleIcon").GetValue(menu);
            return icon != null ? icon : null;
        }

        private void SetToggleIcon(GameObject target, Texture2D icon)
        {
            object menu = ToggleMenu(target);
            menu.GetType().GetField("ToggleIcon").SetValue(menu, icon);
        }

        private VRCExpressionsMenu.Control Build()
        {
            GameObject clone = Object.Instantiate(_avatar);
            BuildContext context = AvatarProcessor.ProcessAvatar(clone, AmbientPlatform.DefaultPlatform);
            Assert.IsTrue(
                context.Successful,
                string.Join("\n", context.ErrorReport.Errors.Select(error => error.TheError.ToMessage())));
            return clone.GetComponent<VRCAvatarDescriptor>().expressionsMenu.controls
                .Single(control => control.name == "お着替え");
        }

        private static void AssertUploadable(Texture2D icon)
        {
            Assert.IsNotNull(icon);
            Assert.LessOrEqual(Math.Max(icon.width, icon.height), 256);
            Assert.IsTrue(GraphicsFormatUtility.IsCompressedFormat(icon.graphicsFormat), icon.graphicsFormat.ToString());
        }

        private static Color Center(Texture2D icon)
        {
            RenderTexture target = RenderTexture.GetTemporary(icon.width, icon.height, 0, RenderTextureFormat.ARGB32);
            RenderTexture previous = RenderTexture.active;
            var copy = new Texture2D(icon.width, icon.height, TextureFormat.RGBA32, false);
            try
            {
                Graphics.Blit(icon, target);
                RenderTexture.active = target;
                copy.ReadPixels(new Rect(0, 0, icon.width, icon.height), 0, 0);
                return copy.GetPixel(icon.width / 2, icon.height / 2);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(copy);
            }
        }
    }
}
