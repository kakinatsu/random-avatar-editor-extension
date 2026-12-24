using System;
using System.IO;
using System.Linq;
using Kakinatsu.SkinnedMeshAdjuster.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;
using Settings = Kakinatsu.SkinnedMeshAdjuster.SkinnedMeshAdjuster;

namespace Kakinatsu.SkinnedMeshAdjuster.Tests
{
    public static class P2Demo
    {
        private const string Folder = "Assets/SkinnedMeshAdjusterP2Demo";
        private const string ScenePath = Folder + "/P2Demo.unity";
        [MenuItem("Tools/kakinatsu/Skinned Mesh Adjuster/P2分岐ボーン検証シーンを開く")]
        public static void Open()
        {
            if (!File.Exists(Path.Combine(Application.dataPath, "../SkinnedMeshAdjuster-P0-validation.txt")))
                throw new InvalidOperationException("専用のValidation~/P0Projectで実行してください。");
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty)
                throw new InvalidOperationException("現在の検証シーンを先に保存してください。");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath)) EditorSceneManager.OpenScene(ScenePath); else Create();
            Selection.activeGameObject = Object.FindObjectOfType<Settings>().gameObject;
            var sceneView = SceneView.lastActiveSceneView ? SceneView.lastActiveSceneView : EditorWindow.GetWindow<SceneView>();
            sceneView.LookAt(new Vector3(0, 1.7f, 0), Quaternion.Euler(8, 180, 0), 1.1f); sceneView.Repaint();
        }
        private static Transform Child(string name, Transform parent, Vector3 position)
        { var t = new GameObject(name).transform; t.SetParent(parent, false); t.localPosition = position; return t; }
        private static void Create()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets", "SkinnedMeshAdjusterP2Demo");
            var avatar = new GameObject("P2_BranchedHat_Avatar"); avatar.AddComponent<VRCAvatarDescriptor>(); avatar.AddComponent<Animator>();
            var head = Child("Head", avatar.transform, Vector3.up * 1.6f);
            var root = Child("HatRoot - PhysBone", head, Vector3.up * 0.2f);
            var left = Child("Hat_Left", root, Vector3.left * 0.16f); var right = Child("Hat_Right", root, Vector3.right * 0.16f);
            var headDisplay = GameObject.CreatePrimitive(PrimitiveType.Sphere); headDisplay.name = "Head display (unchanged)";
            headDisplay.transform.SetParent(head, false); headDisplay.transform.localScale = Vector3.one * 0.48f;
            Object.DestroyImmediate(headDisplay.GetComponent<Collider>());
            var grey = new Material(Shader.Find("Unlit/Color")) { color = new Color(0.55f, 0.65f, 0.72f) };
            AssetDatabase.CreateAsset(grey, Folder + "/Head.mat"); headDisplay.GetComponent<Renderer>().sharedMaterial = grey;
            var primitive = GameObject.CreatePrimitive(PrimitiveType.Cylinder); var mesh = Object.Instantiate(primitive.GetComponent<MeshFilter>().sharedMesh);
            Object.DestroyImmediate(primitive); mesh.name = "P2 source hat - blended left and right branches";
            mesh.vertices = mesh.vertices.Select(v => Vector3.Scale(v, new Vector3(0.65f, 0.13f, 0.65f)) + Vector3.up * 1.9f).ToArray();
            mesh.boneWeights = mesh.vertices.Select(v => { var w = Mathf.InverseLerp(-0.3f, 0.3f, v.x); return new BoneWeight { boneIndex0=0, weight0=1-w, boneIndex1=1, weight1=w }; }).ToArray();
            mesh.bindposes = new[] { left.worldToLocalMatrix, right.worldToLocalMatrix }; mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, Folder + "/Hat.asset");
            var hat = Child("Hat - select this", avatar.transform, Vector3.zero).gameObject.AddComponent<SkinnedMeshRenderer>();
            hat.sharedMesh = mesh; hat.bones = new[] { left, right }; hat.rootBone = head;
            hat.localBounds = AdjustmentMath.TransformBounds(head.worldToLocalMatrix, mesh.bounds);
            var orange = new Material(Shader.Find("Unlit/Color")) { color = new Color(1, 0.45f, 0.12f) };
            AssetDatabase.CreateAsset(orange, Folder + "/Hat.mat"); hat.sharedMaterial = orange;
            head.localRotation = Quaternion.Euler(12, 28, -8); left.localRotation = Quaternion.Euler(0, 0, 15); right.localRotation = Quaternion.Euler(0, 0, -12);
            var pbType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone")).First(t => t != null);
            var pb = root.gameObject.AddComponent(pbType); var serialized = new SerializedObject(pb);
            serialized.FindProperty("endpointPosition").vector3Value = Vector3.up * 0.15f; serialized.ApplyModifiedPropertiesWithoutUndo();
            var settings = hat.gameObject.AddComponent<Settings>(); settings.target = hat;
            EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), ScenePath); AssetDatabase.SaveAssets();
        }
    }
}
