using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using ForKomadoTools.AvatarScale;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Object = UnityEngine.Object;

namespace ForKomadoTools.AvatarScale.Editor
{
    internal sealed class ForKomadoTextureShareBuildState
    {
        public bool Enabled;
    }

    internal static class ForKomadoTextureShareUtility
    {
        internal sealed class Group
        {
            public readonly List<Texture2D> Textures = new();
            public Texture2D Reference => Textures[0];
        }
        internal sealed class Plan
        {
            public readonly List<Group> Groups = new();
            public readonly List<string> Notes = new();
            public int Scanned;
            public int Removed => Groups.Sum(g => g.Textures.Count - 1);
            public long EstimatedBytes;
            public string Summary => $"重複 {Removed}枚 / {Groups.Count}組・画像データ削減の概算 {EstimatedBytes / (1024d * 1024d):F2} MB";
        }

        internal static void Configure(GameObject avatar)
        {
            if (avatar == null || !avatar.scene.IsValid() || EditorUtility.IsPersistent(avatar) || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("編集モードのScene上のアバターから設定してください。");
            var settings = avatar.GetComponent<ForKomadoTextureShareSettings>();
            if (settings == null) settings = Undo.AddComponent<ForKomadoTextureShareSettings>(avatar);
            Undo.RecordObject(settings, "Enable duplicate texture sharing");
            settings.enabled = true;
            EditorUtility.SetDirty(settings);
            PrefabUtility.RecordPrefabInstancePropertyModifications(settings);
            EditorSceneManager.MarkSceneDirty(avatar.scene);
        }

        internal static void Remove(GameObject avatar)
        {
            if (avatar == null || EditorApplication.isPlayingOrWillChangePlaymode || EditorUtility.IsPersistent(avatar)) return;
            var settings = avatar.GetComponent<ForKomadoTextureShareSettings>();
            if (settings != null) Undo.DestroyObjectImmediate(settings);
        }

        internal static void Capture(BuildContext context)
        {
            // Only a setting on the avatar root authorizes avatar-wide sharing.
            var setting = context.AvatarRootObject.GetComponent<ForKomadoTextureShareSettings>();
            context.GetState<ForKomadoTextureShareBuildState>().Enabled = setting != null && setting.enabled;
            foreach (var tag in context.AvatarRootObject.GetComponentsInChildren<ForKomadoTextureShareSettings>(true))
                Object.DestroyImmediate(tag);
        }

        private static IEnumerable<Texture> Textures(Material material) => material.GetTexturePropertyNames()
            .Select(material.GetTexture).Where(t => t != null);

        private static bool EditorOnly(Transform transform)
        {
            for (; transform != null; transform = transform.parent)
                if (transform.CompareTag("EditorOnly")) return true;
            return false;
        }

        // References outside renderer slots can pin old materials/textures or change them later.
        // In particular, animated material swaps must not retain duplicate resources in the output.
        private static HashSet<Texture> ProtectedTextures(GameObject avatar)
        {
            var protectedTextures = new HashSet<Texture>();
            // Unity cannot enumerate every arbitrary texture ID in a property block. Avoid claiming a
            // resource is released while an uninspectable block may still retain it.
            var renderers = avatar.GetComponentsInChildren<Renderer>(true);
            if (renderers.Any(r => r.HasPropertyBlock()))
                protectedTextures.UnionWith(renderers.SelectMany(r => r.sharedMaterials).Where(m => m != null).SelectMany(Textures));
            var assets = new HashSet<Object>();
            foreach (Component component in avatar.GetComponentsInChildren<Component>(true))
            {
                if (component == null) continue;
                bool allowedRenderer = component is MeshRenderer || component is SkinnedMeshRenderer;
                if (component is Renderer renderer && (renderer.HasPropertyBlock() || EditorOnly(renderer.transform)))
                    allowedRenderer = false;
                using var data = new SerializedObject(component);
                var property = data.GetIterator();
                while (property.Next(true))
                {
                    if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                    Object value = property.objectReferenceValue;
                    if (value == null) continue;
                    if (allowedRenderer && property.propertyPath.StartsWith("m_Materials.Array.data[", StringComparison.Ordinal)) continue;
                    if (value is Texture texture) protectedTextures.Add(texture);
                    else if (value is Material || value is AnimationClip || value is RuntimeAnimatorController || value is ScriptableObject)
                        assets.Add(value);
                }
            }
            if (assets.Count > 0)
                foreach (Object dependency in EditorUtility.CollectDependencies(assets.ToArray()))
                {
                    if (dependency is Texture texture) protectedTextures.Add(texture);
                    if (dependency is Material material) protectedTextures.UnionWith(Textures(material));
                }
            foreach (Material material in renderers.SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct())
            {
                var declared = new HashSet<Texture>(Textures(material));
                using var data = new SerializedObject(material);
                var property = data.GetIterator();
                while (property.Next(true))
                    if (property.propertyType == SerializedPropertyType.ObjectReference &&
                        property.objectReferenceValue is Texture texture && !declared.Contains(texture))
                        protectedTextures.Add(texture);
            }
            return protectedTextures;
        }

        internal static Plan Analyze(GameObject avatar)
        {
            if (avatar == null) throw new InvalidOperationException("アバターがありません。");
            var plan = new Plan();
            var protectedTextures = ProtectedTextures(avatar);
            Texture[] textures = avatar.GetComponentsInChildren<Renderer>(true)
                .Where(r => (r is MeshRenderer || r is SkinnedMeshRenderer) && !EditorOnly(r.transform))
                .SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct()
                .SelectMany(Textures).Distinct().OrderBy(AssetDatabase.GetAssetPath, StringComparer.Ordinal).ToArray();
            plan.Scanned = textures.Length;
            var hashes = new Dictionary<string, List<Group>>(StringComparer.Ordinal);
            foreach (Texture texture in textures)
            {
                string reason = protectedTextures.Contains(texture) ? "マテリアル交換・外部参照・固有描画設定あり" : Risk(texture);
                if (reason != null) { plan.Notes.Add(texture.name + ": " + reason); continue; }
                var item = (Texture2D)texture;
                string path = AssetDatabase.GetAssetPath(item);
                try
                {
                    string hash;
                    using (var sha = SHA256.Create())
                    using (var stream = File.OpenRead(path)) hash = Convert.ToBase64String(sha.ComputeHash(stream));
                    if (!hashes.TryGetValue(hash, out var possible)) hashes[hash] = possible = new List<Group>();
                    Group group = possible.FirstOrDefault(g => ExactMatch(g.Reference, item));
                    if (group == null) { group = new Group(); possible.Add(group); }
                    group.Textures.Add(item);
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is UnityException)
                { plan.Notes.Add(item.name + ": 内容を安全に照合できないため除外"); }
            }
            plan.Groups.AddRange(hashes.Values.SelectMany(g => g).Where(g => g.Textures.Count > 1));
            foreach (var group in plan.Groups)
                foreach (Texture2D duplicate in group.Textures.Skip(1)) plan.EstimatedBytes += EstimateBytes(duplicate);
            return plan;
        }

        private static string Risk(Texture texture)
        {
            if (!(texture is Texture2D item) || item.GetType() != typeof(Texture2D)) return "静的なTexture2D以外";
            if (!EditorUtility.IsPersistent(item) || !AssetDatabase.IsMainAsset(item)) return "生成テクスチャ・サブアセット";
            string path = AssetDatabase.GetAssetPath(item);
            if (!(AssetImporter.GetAtPath(path) is TextureImporter importer)) return "画像インポーター以外";
            if (importer.textureType != TextureImporterType.Default && importer.textureType != TextureImporterType.NormalMap)
                return "Sprite・ライトマップなどの特殊用途";
            if (item.isReadable || importer.isReadable) return "Read/Write有効（書き換えの可能性）";
            if (item.streamingMipmaps || importer.streamingMipmaps) return "Mip Streaming有効（個別の画質制御を保護）";
            if (item.imageContentsHash == default || item.updateCount != 0) return "内容ハッシュ不明または読み込み後に変更済み";
            if (!File.Exists(path)) return "元画像ファイルを参照できません";
            return null;
        }

        internal static bool ExactMatch(Texture2D a, Texture2D b)
        {
            if (a == null || b == null || Risk(a) != null || Risk(b) != null) return false;
            if (a.width != b.width || a.height != b.height || a.format != b.format || a.graphicsFormat != b.graphicsFormat ||
                a.mipmapCount != b.mipmapCount || a.isDataSRGB != b.isDataSRGB || a.filterMode != b.filterMode ||
                a.wrapModeU != b.wrapModeU || a.wrapModeV != b.wrapModeV || a.wrapModeW != b.wrapModeW ||
                a.anisoLevel != b.anisoLevel || !a.mipMapBias.Equals(b.mipMapBias) || a.imageContentsHash != b.imageContentsHash)
                return false;
            string ap = AssetDatabase.GetAssetPath(a), bp = AssetDatabase.GetAssetPath(b);
            using var sa = new SerializedObject(AssetImporter.GetAtPath(ap));
            using var sb = new SerializedObject(AssetImporter.GetAtPath(bp));
            var property = sa.GetIterator();
            bool enter = true;
            while (property.Next(enter))
            {
                enter = false;
                // These identify the file, not the imported image. All other import/platform data must match.
                if (property.name == "m_Name" || property.name == "m_AssetPath") continue;
                var other = sb.FindProperty(property.propertyPath);
                if (other == null || !SerializedProperty.DataEquals(property, other)) return false;
            }
            return SameFileBytes(ap, bp); // A hash match alone is never enough.
        }

        internal static bool SameFileBytes(string first, string second)
        {
            using var a = File.OpenRead(first);
            using var b = File.OpenRead(second);
            if (a.Length != b.Length) return false;
            var ab = new byte[65536]; var bb = new byte[65536];
            while (true)
            {
                int count = a.Read(ab, 0, ab.Length);
                if (count == 0) return b.ReadByte() == -1;
                int read = 0;
                while (read < count) { int n = b.Read(bb, read, count - read); if (n == 0) return false; read += n; }
                for (int i = 0; i < count; i++) if (ab[i] != bb[i]) return false;
            }
        }

        private static long EstimateBytes(Texture2D texture)
        {
            long size = 0;
            for (int mip = 0; mip < texture.mipmapCount; mip++)
                size += GraphicsFormatUtility.ComputeMipmapSize(Math.Max(1, texture.width >> mip), Math.Max(1, texture.height >> mip), texture.graphicsFormat);
            return size;
        }

        internal static void Apply(BuildContext context)
        {
            if (!context.GetState<ForKomadoTextureShareBuildState>().Enabled) return;
            ApplyToBuildClone(context.AvatarRootObject);
        }

        internal static Plan ApplyToBuildClone(GameObject cloneRoot)
        {
            // This entry point is called only by the late NDMF optimizing pass (and isolated tests), never by UI buttons.
            Plan plan = Analyze(cloneRoot);
            var replacements = plan.Groups.SelectMany(g => g.Textures.Skip(1).Select(t => (old: t, next: g.Reference)))
                .ToDictionary(pair => pair.old, pair => pair.next);
            var materials = new Dictionary<Material, Material>();
            foreach (Renderer renderer in cloneRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;
                if (EditorOnly(renderer.transform) || renderer.HasPropertyBlock()) continue;
                var slots = renderer.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < slots.Length; i++)
                {
                    Material original = slots[i];
                    if (original == null) continue;
                    if (!materials.TryGetValue(original, out Material copy))
                    {
                        foreach (string name in original.GetTexturePropertyNames())
                        {
                            if (!(original.GetTexture(name) is Texture2D old) || !replacements.TryGetValue(old, out Texture2D next)) continue;
                            if (copy == null) copy = new Material(original) { name = original.name + " [重複テクスチャ共有]" };
                            copy.SetTexture(name, next);
                        }
                        materials[original] = copy;
                        if (copy != null) ObjectRegistry.RegisterReplacedObject(original, copy);
                    }
                    if (copy != null) { slots[i] = copy; changed = true; }
                }
                if (changed) renderer.sharedMaterials = slots;
            }
            Debug.Log("[for こまど 重複テクスチャ共有] " + plan.Summary + "（描画回数・FPSの削減率ではありません）");
            return plan;
        }
    }
}
