using System;
using System.Collections.Generic;
using System.Linq;
using ForKomadoTools.AvatarScale;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Object = UnityEngine.Object;

namespace ForKomadoTools.AvatarScale.Editor
{
    internal sealed class ForKomadoReportState
    {
        internal ForKomadoOptimizationReport.Snapshot Before;
    }
    [InitializeOnLoad]
    internal static class ForKomadoOptimizationReport
    {
        internal static string LastReport;
        internal static Texture2D BeforeImage, AfterImage;
        static ForKomadoOptimizationReport() { AssemblyReloadEvents.beforeAssemblyReload += ClearImages; }
        internal static void ClearImages()
        {
            if (BeforeImage != null) Object.DestroyImmediate(BeforeImage);
            if (AfterImage != null) Object.DestroyImmediate(AfterImage);
            BeforeImage = AfterImage = null;
        }
        internal static bool Comparing;
        internal sealed class Snapshot
        {
            internal long Triangles, Slots, Renderers, PhysBones, Textures, Bytes;
        }
        internal static Snapshot Measure(GameObject root)
        {
            var renderers = ForKomadoOptimizationUtility.Renderers(root);
            var result = new Snapshot { Renderers = renderers.Length, Slots = renderers.Sum(r => r.sharedMaterials.Count(m => m != null)) };
            foreach (Renderer renderer in renderers)
            {
                Mesh mesh = renderer is SkinnedMeshRenderer skin ? skin.sharedMesh : renderer.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null) continue;
                for (int i = 0; i < mesh.subMeshCount; i++)
                    if (mesh.GetTopology(i) == MeshTopology.Triangles) result.Triangles += mesh.GetIndexCount(i) / 3;
            }
            result.PhysBones = root.GetComponentsInChildren<Component>(true).Count(c => c != null && c.GetType().FullName == "VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone");
            // Include animation/material-swap references; do not report only currently visible materials.
            var textures = EditorUtility.CollectDependencies(new Object[] { root }).OfType<Texture2D>().Distinct().ToArray();
            result.Textures = textures.Length;
            foreach (Texture2D texture in textures)
                for (int mip = 0; mip < texture.mipmapCount; mip++)
                    result.Bytes += GraphicsFormatUtility.ComputeMipmapSize(Math.Max(1, texture.width >> mip), Math.Max(1, texture.height >> mip), texture.graphicsFormat);
            return result;
        }
        internal static string Format(string title, Snapshot a, Snapshot b) => title + "\n" +
            $"三角形：{a.Triangles:N0} → {b.Triangles:N0}\n描画メッシュ：{a.Renderers} → {b.Renderers}\n" +
            $"マテリアルスロット：{a.Slots} → {b.Slots}\nPhysBone：{a.PhysBones} → {b.PhysBones}\n" +
            $"参照Texture2D：{a.Textures} → {b.Textures}\n画像データ概算：{a.Bytes / 1048576d:F2} → {b.Bytes / 1048576d:F2} MB\n" +
            "SDK性能ランク・実測VRAM・FPSではありません。非表示も含む独自集計です。";
        internal static void Capture(BuildContext context)
        {
            var root = context.AvatarRootObject;
            var settings = root.GetComponent<ForKomadoOptimizationReportSettings>();
            if (!Comparing && settings != null && settings.enabled)
                context.GetState<ForKomadoReportState>().Before = Measure(root);
            foreach (var tag in root.GetComponentsInChildren<ForKomadoOptimizationReportSettings>(true)) Object.DestroyImmediate(tag);
        }
        internal static void Finish(BuildContext context)
        {
            var before = context.GetState<ForKomadoReportState>().Before;
            if (before == null) return;
            LastReport = Format(context.AvatarRootObject.name + "：NDMF処理前 → 処理後（他ツールの効果も含む）", before, Measure(context.AvatarRootObject));
            Debug.Log("[for こまど 軽量化レポート] " + LastReport);
        }
        private static void DisableOwnedOptimization(GameObject clone)
        {
            foreach (var marker in clone.GetComponentsInChildren<ForKomadoOptimizationMarker>(true))
            {
                // Body deletion stays identical in A and B: compare the optimization, not an altered body.
                if (marker.Kind == "body") continue;
                string expected = marker.Kind == "automatic" ? ForKomadoOptimizationUtility.TraceType :
                    marker.Kind == "texture" ? ForKomadoOptimizationUtility.SizeType : null;
                if (marker.OwnedComponent != null && marker.OwnedComponent.gameObject == marker.gameObject &&
                    marker.OwnedComponent.GetType().FullName == expected) Object.DestroyImmediate(marker.OwnedComponent);
                Object.DestroyImmediate(marker);
            }
            foreach (var marker in clone.GetComponentsInChildren<ForKomadoAtlasMarker>(true))
            {
                if (marker.AtlasComponent != null && marker.AtlasComponent.gameObject == marker.gameObject &&
                    marker.AtlasComponent.GetType().FullName == ForKomadoAtlasUtility.AtlasTypeName)
                    Object.DestroyImmediate(marker.AtlasComponent);
                Object.DestroyImmediate(marker);
            }
            foreach (var marker in clone.GetComponentsInChildren<ForKomadoPhysBoneMergeMarker>(true))
            {
                // Native component lookup is limited to the marked host in this disposable clone.
                foreach (Component c in marker.GetComponents<Component>().Where(c => c != null && c.GetType().FullName == "Anatawa12.AvatarOptimizer.MergePhysBone").ToArray())
                    Object.DestroyImmediate(c);
                Object.DestroyImmediate(marker);
            }
            foreach (var setting in clone.GetComponentsInChildren<ForKomadoTextureShareSettings>(true)) Object.DestroyImmediate(setting);
        }
        internal static string Compare(GameObject avatar)
        {
            if (Comparing || avatar == null || EditorUtility.IsPersistent(avatar) || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("編集モードで比較してください。");
            Comparing = true;
            var scene = EditorSceneManager.NewPreviewScene();
            var clones = new List<GameObject>();
            var sourceAssets = new HashSet<Object>(EditorUtility.CollectDependencies(new Object[] { avatar }));
            // Protect pre-existing preview resources and caches belonging to other editor tools.
            sourceAssets.UnionWith(Resources.FindObjectsOfTypeAll<Mesh>());
            sourceAssets.UnionWith(Resources.FindObjectsOfTypeAll<Material>());
            sourceAssets.UnionWith(Resources.FindObjectsOfTypeAll<Texture>());
            sourceAssets.UnionWith(Resources.FindObjectsOfTypeAll<AnimationClip>());
            sourceAssets.UnionWith(Resources.FindObjectsOfTypeAll<RuntimeAnimatorController>());
            ClearImages(); LastReport = null;
            try
            {
                var values = new Snapshot[2];
                Bounds frame = new Bounds(avatar.transform.position + Vector3.up, Vector3.one);
                Renderer[] visible = ForKomadoOptimizationUtility.Renderers(avatar).Where(r => r.enabled && r.gameObject.activeInHierarchy).ToArray();
                if (visible.Length > 0) { frame = visible[0].bounds; foreach (Renderer r in visible.Skip(1)) frame.Encapsulate(r.bounds); }
                for (int i = 0; i < 2; i++)
                {
                    EditorUtility.DisplayProgressBar("軽量化の比較", i == 0 ? "OFF版をNDMF処理しています" : "ON版をNDMF処理しています", i * 0.5f);
                    var clone = Object.Instantiate(avatar); clones.Add(clone);
                    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(clone, scene);
                    if (i == 0) DisableOwnedOptimization(clone);
                    using (new OverrideTemporaryDirectoryScope(null))
                    {
                        var context = AvatarProcessor.ProcessAvatar(clone, nadena.dev.ndmf.platform.AmbientPlatform.CurrentPlatform);
                        if (!context.Successful) throw new InvalidOperationException("NDMFがエラーを報告しました。比較結果は無効です。Consoleを確認してください。");
                    }
                    values[i] = Measure(clone);
                    if (i == 0) BeforeImage = RenderComparison(clone, frame); else AfterImage = RenderComparison(clone, frame);
                }
                return LastReport = Format(avatar.name + "：このツールの軽量化OFF → ON（既存AAOと素体削除は両方に維持）", values[0], values[1]);
            }
            catch { ClearImages(); throw; }
            finally
            {
                var generated = EditorUtility.CollectDependencies(clones.Where(c => c != null).Cast<Object>().ToArray())
                    .Where(o => o != null && !EditorUtility.IsPersistent(o) && !sourceAssets.Contains(o) &&
                        (o is Mesh || o is Material || o is Texture || o is AnimationClip || o is RuntimeAnimatorController)).Distinct().ToArray();
                foreach (var clone in clones) if (clone != null) Object.DestroyImmediate(clone);
                foreach (var asset in generated) if (asset != null) Object.DestroyImmediate(asset);
                EditorSceneManager.ClosePreviewScene(scene);
                EditorUtility.ClearProgressBar(); Comparing = false;
            }
        }

        private static Texture2D RenderComparison(GameObject root, Bounds frame)
        {
            var preview = new PreviewRenderUtility();
            var baked = new List<Mesh>();
            try
            {
                // Only renderers are copied into the preview: no avatar scripts or editor callbacks.
                var display = new GameObject("comparison render"); preview.AddSingleGO(display);
                foreach (Renderer renderer in ForKomadoOptimizationUtility.Renderers(root).Where(r => r.enabled && r.gameObject.activeInHierarchy))
                {
                    Mesh mesh;
                    if (renderer is SkinnedMeshRenderer skin) { mesh = new Mesh(); baked.Add(mesh); skin.BakeMesh(mesh); }
                    else mesh = renderer.GetComponent<MeshFilter>()?.sharedMesh;
                    if (mesh == null) continue;
                    var part = new GameObject("mesh"); part.transform.SetParent(display.transform, false);
                    part.transform.SetPositionAndRotation(renderer.transform.position, renderer.transform.rotation);
                    part.transform.localScale = renderer.transform.lossyScale;
                    part.AddComponent<MeshFilter>().sharedMesh = mesh;
                    part.AddComponent<MeshRenderer>().sharedMaterials = renderer.sharedMaterials;
                }
                preview.camera.orthographic = true; preview.camera.aspect = 1;
                preview.camera.orthographicSize = Mathf.Max(0.1f, Mathf.Max(frame.extents.x, frame.extents.y) * 1.15f);
                float distance = Mathf.Max(2, frame.extents.magnitude * 4);
                preview.camera.transform.position = frame.center + Vector3.back * distance;
                preview.camera.transform.LookAt(frame.center);
                preview.camera.nearClipPlane = 0.01f; preview.camera.farClipPlane = distance * 3 + 10;
                preview.camera.clearFlags = CameraClearFlags.SolidColor; preview.camera.backgroundColor = new Color(0.22f, 0.22f, 0.25f);
                preview.ambientColor = new Color(0.65f, 0.65f, 0.65f);
                if (preview.lights.Length > 0) { preview.lights[0].intensity = 1; preview.lights[0].transform.rotation = Quaternion.Euler(30, 30, 0); }
                preview.BeginStaticPreview(new Rect(0, 0, 768, 768)); preview.camera.Render();
                return preview.EndStaticPreview();
            }
            finally { preview.Cleanup(); foreach (Mesh mesh in baked) Object.DestroyImmediate(mesh); }
        }
    }
}
