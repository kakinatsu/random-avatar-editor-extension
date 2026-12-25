using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;
using Settings = Kakinatsu.SkinnedMeshAdjuster.SkinnedMeshAdjuster;

namespace Kakinatsu.SkinnedMeshAdjuster.Tests
{
    public static class P1Demo
    {
        private const string Folder = "Assets/SkinnedMeshAdjusterP1Demo";
        private const string ScenePath = Folder + "/P1Demo.unity";

        [MenuItem("Tools/kakinatsu/Skinned Mesh Adjuster/P1共有Head検証シーンを開く")]
        public static void Open()
        {
            if (!File.Exists(Path.Combine(Application.dataPath, "../SkinnedMeshAdjuster-P0-validation.txt")))
                throw new InvalidOperationException("専用のValidation~/P0Projectで実行してください。");
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty)
                throw new InvalidOperationException("現在の検証シーンを先に保存してください。");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath)) EditorSceneManager.OpenScene(ScenePath);
            else Create();
            Selection.activeGameObject = Object.FindObjectOfType<Settings>().gameObject;
            var sceneView = SceneView.lastActiveSceneView ? SceneView.lastActiveSceneView : EditorWindow.GetWindow<SceneView>();
            sceneView.LookAt(new Vector3(0, 1.7f, 0), Quaternion.Euler(8, 180, 0), 1.1f);
            sceneView.Repaint();
        }

        private static void Create()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets", "SkinnedMeshAdjusterP1Demo");
            var avatar = new GameObject("P1_SharedHead_Avatar");
            avatar.AddComponent<VRCAvatarDescriptor>(); avatar.AddComponent<Animator>();
            var head = new GameObject("Head - shared by Hat and Glasses").transform;
            head.SetParent(avatar.transform, false); head.localPosition = Vector3.up * 1.6f;
            var grey = Material("Head", new Color(0.55f, 0.65f, 0.72f));
            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = "Head display (unchanged)"; sphere.transform.SetParent(head, false);
            sphere.transform.localScale = Vector3.one * 0.48f;
            sphere.GetComponent<Renderer>().sharedMaterial = grey; Object.DestroyImmediate(sphere.GetComponent<Collider>());
            var hat = SkinnedPrimitive("Hat - select this", PrimitiveType.Cylinder, avatar.transform, head,
                new Vector3(0, 1.9f, 0), new Vector3(0.65f, 0.13f, 0.65f), Material("Hat", new Color(1, 0.45f, 0.12f)));
            SkinnedPrimitive("Glasses - unchanged", PrimitiveType.Cube, avatar.transform, head,
                new Vector3(0, 1.65f, 0.23f), new Vector3(0.44f, 0.07f, 0.06f), Material("Glasses", new Color(0.1f, 0.65f, 1)));
            head.localRotation = Quaternion.Euler(12, 28, -8);
            var settings = hat.gameObject.AddComponent<Settings>(); settings.target = hat;
            EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), ScenePath);
            AssetDatabase.SaveAssets();
        }

        private static Material Material(string name, Color color)
        {
            var material = new Material(Shader.Find("Unlit/Color")) { name = name, color = color };
            AssetDatabase.CreateAsset(material, Folder + "/" + name + ".mat"); return material;
        }

        private static SkinnedMeshRenderer SkinnedPrimitive(string name, PrimitiveType primitiveType, Transform avatar, Transform bone,
            Vector3 position, Vector3 scale, Material material)
        {
            var primitive = GameObject.CreatePrimitive(primitiveType);
            var mesh = Object.Instantiate(primitive.GetComponent<MeshFilter>().sharedMesh); Object.DestroyImmediate(primitive);
            mesh.name = name;
            mesh.vertices = mesh.vertices.Select(v => Vector3.Scale(v, scale) + position).ToArray();
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0 = 0, weight0 = 1 }, mesh.vertexCount).ToArray();
            mesh.bindposes = new[] { bone.worldToLocalMatrix * avatar.localToWorldMatrix }; mesh.RecalculateBounds();
            var renderer = new GameObject(name).AddComponent<SkinnedMeshRenderer>(); renderer.transform.SetParent(avatar, false);
            AssetDatabase.CreateAsset(mesh, Folder + "/" + primitiveType + ".asset");
            renderer.sharedMesh = mesh; renderer.bones = new[] { bone }; renderer.rootBone = bone; renderer.sharedMaterial = material;
            renderer.localBounds = Editor.AdjustmentMath.TransformBounds(bone.worldToLocalMatrix, mesh.bounds);
            return renderer;
        }
    }
}
