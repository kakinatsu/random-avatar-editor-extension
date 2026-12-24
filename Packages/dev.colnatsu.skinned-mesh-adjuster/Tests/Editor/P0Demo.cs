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
    public static class P0Demo
    {
        private const string Folder = "Assets/SkinnedMeshAdjusterP0Demo";
        private const string ScenePath = Folder + "/P0Demo.unity";

        [MenuItem("Tools/kakinatsu/Skinned Mesh Adjuster/P0検証シーンを開く")]
        public static void Open()
        {
            // This helper is test-assembly-only and may only generate content in our marked project.
            if (!File.Exists(Path.Combine(Application.dataPath, "../SkinnedMeshAdjuster-P0-validation.txt")))
                throw new InvalidOperationException("P0デモは専用のValidation~/P0Projectで実行してください。");
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty)
                throw new InvalidOperationException("現在の検証シーンを先に保存してください。");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath))
            {
                EditorSceneManager.OpenScene(ScenePath);
                foreach (var s in Object.FindObjectsOfType<Settings>())
                    if (AdjustmentMath.Identity(s.adjustment)) s.target.localBounds = AdjustmentMath.TransformBounds(
                        AdjustmentMath.BoundsFrame(s.target).worldToLocalMatrix * s.target.transform.localToWorldMatrix, s.target.sharedMesh.bounds);
                EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), ScenePath);
            }
            else Create();
            Selection.activeGameObject = Object.FindObjectOfType<Settings>().gameObject;
            var sceneView = SceneView.lastActiveSceneView ? SceneView.lastActiveSceneView : EditorWindow.GetWindow<SceneView>();
            sceneView.LookAt(new Vector3(0, 1.6f, 0), Quaternion.Euler(8, 180, 0), 1.1f);
            sceneView.Repaint();
        }

        private static void Create()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.CreateFolder("Assets", "SkinnedMeshAdjusterP0Demo");
            var avatar = new GameObject("P0_Avatar");
            avatar.AddComponent<VRCAvatarDescriptor>();
            avatar.AddComponent<Animator>();
            var head = new GameObject("Head").transform; head.SetParent(avatar.transform); head.localPosition = new Vector3(0, 1.6f, 0);
            var bone = new GameObject("CapRoot").transform; bone.SetParent(head, false); bone.localPosition = Vector3.up * 0.15f;
            var headDisplay = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            headDisplay.name = "Head display (unchanged)"; headDisplay.transform.SetParent(head, false); headDisplay.transform.localScale = Vector3.one * 0.48f;
            Object.DestroyImmediate(headDisplay.GetComponent<Collider>());
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "Body display (unchanged)"; body.transform.SetParent(avatar.transform, false); body.transform.localPosition = Vector3.up;
            body.transform.localScale = new Vector3(0.5f, 0.7f, 0.25f); Object.DestroyImmediate(body.GetComponent<Collider>());
            var primitive = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            var mesh = Object.Instantiate(primitive.GetComponent<MeshFilter>().sharedMesh);
            Object.DestroyImmediate(primitive);
            mesh.name = "P0 source hat";
            mesh.vertices = mesh.vertices.Select(v => Vector3.Scale(v, new Vector3(0.65f, 0.13f, 0.65f)) + new Vector3(0, 1.9f, 0)).ToArray();
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0 = 0, weight0 = 1 }, mesh.vertexCount).ToArray();
            mesh.bindposes = new[] { bone.worldToLocalMatrix * avatar.transform.localToWorldMatrix };
            mesh.RecalculateBounds(); AssetDatabase.CreateAsset(mesh, Folder + "/SourceHat.asset");
            var hat = new GameObject("Hat - select this").AddComponent<SkinnedMeshRenderer>(); hat.transform.SetParent(avatar.transform, false);
            hat.sharedMesh = mesh; hat.bones = new[] { bone }; hat.rootBone = head;
            hat.localBounds = AdjustmentMath.TransformBounds(head.worldToLocalMatrix, mesh.bounds);
            var material = new Material(Shader.Find("Unlit/Color")) { color = new Color(1, 0.45f, 0.12f) };
            AssetDatabase.CreateAsset(material, Folder + "/Hat.mat"); hat.sharedMaterial = material;
            var grey = new Material(Shader.Find("Unlit/Color")) { color = new Color(0.55f, 0.65f, 0.72f) };
            AssetDatabase.CreateAsset(grey, Folder + "/Body.mat");
            body.GetComponent<Renderer>().sharedMaterial = grey; headDisplay.GetComponent<Renderer>().sharedMaterial = grey;
            var settings = hat.gameObject.AddComponent<Settings>(); settings.target = hat;
            EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), ScenePath);
            AssetDatabase.SaveAssets();
        }
    }
}
