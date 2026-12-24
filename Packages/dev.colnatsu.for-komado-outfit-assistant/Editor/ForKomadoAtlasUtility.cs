using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using ForKomadoTools.AvatarScale;
using nadena.dev.ndmf.preview;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace ForKomadoTools.AvatarScale.Editor
{
    internal static class ForKomadoAtlasUtility
    {
        internal const string AtlasTypeName = "net.rs64.TexTransTool.TextureAtlas.AtlasTexture";
        internal sealed class Candidate
        {
            internal Material Material;
            internal string Reason;
            internal string Adjustment;
            internal long Area;
        }
        internal sealed class Group
        {
            internal List<Material> Materials = new();
            internal Material Reference => Materials[0];
            internal int Size;
            internal string Adjustment;
            internal long Area;
        }
        internal sealed class Plan
        {
            internal List<Candidate> Candidates = new();
            internal List<Group> Groups = new();
            internal List<string> Notes = new();
            internal string Summary => $"{Groups.Sum(g => g.Materials.Count)}マテリアル → {Groups.Count}組";
        }
        private static Type FindType(string name) => AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType(name, false)).FirstOrDefault(t => t != null);

        internal static bool Available(out string error)
        {
            var type = FindType(AtlasTypeName);
            bool valid = type != null && type.GetField("AtlasTargetMaterials") != null &&
                         type.GetField("AllMaterialMergeReference") != null && type.GetField("AtlasSetting") != null;
            error = valid ? null : "TexTransTool 1.0系を別途導入してください（対応する設定形式: 1.0.1）。";
            return valid;
        }

        internal static ForKomadoAtlasMarker[] Markers(GameObject outfit) => outfit == null || !outfit.scene.IsValid()
            ? Array.Empty<ForKomadoAtlasMarker>() : outfit.scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ForKomadoAtlasMarker>(true))
                .Where(m => m.OutfitRoot == outfit).ToArray();

        internal static Plan Analyze(GameObject outfit, GameObject avatar, IEnumerable<Material> selection = null, int size = 0)
        {
            if (outfit == null || avatar == null || outfit == avatar || !outfit.transform.IsChildOf(avatar.transform) ||
                EditorUtility.IsPersistent(outfit) || !outfit.scene.IsValid())
                throw new InvalidOperationException("Scene上の衣装を右クリックして開いてください。");
            if (size != 0 && size != 2048 && size != 4096 && size != 8192)
                throw new InvalidOperationException("解像度は自動・2048・4096・8192から指定してください。");
            var plan = new Plan();
            Renderer[] all = avatar.GetComponentsInChildren<Renderer>(true);
            var protectedRenderers = new HashSet<Renderer>();
            foreach (var descriptor in avatar.GetComponents<Component>().Where(c => c != null && c.GetType().Name == "VRCAvatarDescriptor"))
            {
                using var descriptorData = new SerializedObject(descriptor);
                foreach (string path in new[] { "VisemeSkinnedMesh", "customEyeLookSettings.eyelidsSkinnedMesh" })
                    if (descriptorData.FindProperty(path)?.objectReferenceValue is Renderer face) protectedRenderers.Add(face);
            }
            var materials = all.Where(r => r.transform.IsChildOf(outfit.transform))
                .SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct()
                .OrderByDescending(MaxTextureArea).ThenBy(m => m.name, StringComparer.Ordinal).ToArray();
            var animated = AnimatedMaterials(avatar, all);
            var reserved = new HashSet<Material>();
            Type atlasType = FindType(AtlasTypeName);
            var owned = new HashSet<Component>(Markers(outfit).Select(m => m.AtlasComponent));
            if (atlasType != null)
                foreach (Component atlas in avatar.GetComponentsInChildren(atlasType, true))
                {
                    if (owned.Contains(atlas)) continue;
                    using var serialized = new SerializedObject(atlas);
                    var targets = serialized.FindProperty("AtlasTargetMaterials");
                    if (targets == null) throw new InvalidOperationException("既存TTTの対象を確認できません。TTTを更新してください。");
                    for (int i = 0; i < targets.arraySize; i++)
                        if (targets.GetArrayElementAtIndex(i).objectReferenceValue is Material m) reserved.Add(m);
                }
            var uvCache = new Dictionary<Mesh, string>();
            var effectiveMaterials = new Dictionary<Material, Material>();
            var temporaryMaterials = new List<Material>();
            try
            {
                foreach (Material material in materials)
                {
                    var candidate = new Candidate { Material = material, Reason = MaterialRisk(material), Area = MaxTextureArea(material) };
                    Renderer[] uses = all.Where(r => r.sharedMaterials.Contains(material)).ToArray();
                    var adjustments = new HashSet<string>();
                    ForKomadoMaterialMatchSettings effectiveSettings = null;
                    foreach (Renderer renderer in uses)
                    {
                        if (candidate.Reason != null) break;
                        if (!renderer.transform.IsChildOf(outfit.transform)) candidate.Reason = "衣装外（体など）でも共有されています";
                        else if (EditorOnly(renderer.transform, avatar.transform)) candidate.Reason = "EditorOnlyのメッシュで使用";
                        else if (protectedRenderers.Contains(renderer) || SensitiveName(renderer.name) || SensitiveName(material.name)) candidate.Reason = "顔・体・目などの可能性があるため対象外";
                        else if (renderer.HasPropertyBlock()) candidate.Reason = "Renderer固有のマテリアル設定あり";
                        else
                        {
                            Mesh mesh = renderer is SkinnedMeshRenderer skinned ? skinned.sharedMesh :
                                renderer is MeshRenderer ? renderer.GetComponent<MeshFilter>()?.sharedMesh : null;
                            if (mesh == null) candidate.Reason = "対象メッシュがありません";
                            else
                            {
                                if (!uvCache.TryGetValue(mesh, out string risk)) uvCache[mesh] = risk = MeshRisk(mesh);
                                candidate.Reason = risk;
                                if (renderer.sharedMaterials.Length != mesh.subMeshCount) candidate.Reason = "マテリアルスロット数とSubMesh数が不一致";
                            }
                        }
                        var match = renderer.GetComponentInParent<ForKomadoMaterialMatchSettings>(true);
                        bool adjusted = match != null && match.enabled && match.TargetMaterials.Contains(material) &&
                                        (match.CopyShadow || match.CopyOutline);
                        adjustments.Add(adjusted ? $"{match.SourceMaterial?.GetInstanceID()}:{match.CopyShadow}:{match.CopyOutline}" : "none");
                        if (adjusted && match.SourceMaterial != null)
                        {
                            effectiveSettings = match;
                            candidate.Area = Math.Max(candidate.Area, MaxTextureArea(match.SourceMaterial));
                        }
                    }
                    if (adjustments.Count > 1) candidate.Reason = "同じマテリアルに異なる影・輪郭線設定があります";
                    candidate.Adjustment = adjustments.FirstOrDefault() ?? "none";
                    if (animated.Contains(material)) candidate.Reason = "マテリアル交換・プロパティアニメーションあり";
                    if (reserved.Contains(material)) candidate.Reason = "別のTTT AtlasTextureに登録済み";
                    Material effective = material;
                    if (candidate.Reason == null && effectiveSettings != null)
                    {
                        var clone = ForKomadoMaterialSettingsUtility.CreateMatchedMaterial(
                            effectiveSettings.SourceMaterial, material, effectiveSettings.CopyShadow,
                            effectiveSettings.CopyOutline, out _);
                        if (clone != null)
                        {
                            temporaryMaterials.Add(clone);
                            effective = clone;
                            string risk = MaterialRisk(clone);
                            if (risk != null) candidate.Reason = "影・輪郭線の適用後: " + risk;
                            candidate.Area = Math.Max(candidate.Area, MaxTextureArea(clone));
                        }
                    }
                    effectiveMaterials[material] = effective;
                    plan.Candidates.Add(candidate);
                }
                var selected = selection == null ? new HashSet<Material>(materials) : new HashSet<Material>(selection);
                foreach (Candidate item in plan.Candidates)
                {
                    if (item.Reason != null || !selected.Contains(item.Material)) continue;
                    var group = plan.Groups.FirstOrDefault(g => g.Adjustment == item.Adjustment &&
                        Compatible(effectiveMaterials[g.Reference], effectiveMaterials[item.Material], out _) && Fits(g.Area + item.Area, size));
                    if (group == null)
                    {
                        group = new Group { Adjustment = item.Adjustment };
                        plan.Groups.Add(group);
                    }
                    group.Materials.Add(item.Material);
                    group.Area += item.Area;
                }
                foreach (Group group in plan.Groups)
                {
                    group.Size = size == 0 ? RecommendedSize(group.Area) : size;
                    if (group.Materials.Count < 2 || !Fits(group.Area, size))
                        plan.Notes.Add(group.Reference.name + ": 描画設定・解像度の条件に合う相手なし");
                }
                plan.Groups.RemoveAll(g => g.Materials.Count < 2 || !Fits(g.Area, size));
                return plan;
            }
            finally
            {
                foreach (Material temporary in temporaryMaterials) Object.DestroyImmediate(temporary);
            }
        }

        private static bool SensitiveName(string name) => Regex.IsMatch(name,
            @"(^|[\s_\-])(body|bodybase|body_base|face|eye|eyes|eyebrow|eyelash|teeth|tongue)([\s_\-]|$)|素体|顔|まつげ|白目|瞳",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static bool EditorOnly(Transform transform, Transform root)
        {
            for (; transform != null; transform = transform.parent)
            { if (transform.CompareTag("EditorOnly")) return true; if (transform == root) break; }
            return false;
        }

        internal static string MaterialRisk(Material material)
        {
            if (material == null || material.shader == null) return "マテリアル／Shaderが不明";
            string shader = material.shader.name;
            bool lil = shader == "lilToon" || shader == "Hidden/lilToonOutline";
            bool standard = shader == "Standard" || shader == "Standard (Specular setup)";
            if (!lil && !standard && shader != "VRChat/Mobile/Toon Lit" && shader != "VRChat/Mobile/Standard Lite")
                return "見た目優先モードの対象外Shader（透過・特殊Shaderを含む）";
            if (material.renderQueue >= 2450 || material.GetTag("RenderType", false, "Opaque") != "Opaque" ||
                (material.HasProperty("_Mode") && material.GetFloat("_Mode") != 0) ||
                (material.HasProperty("_SrcBlend") && material.GetFloat("_SrcBlend") != 1) ||
                (material.HasProperty("_DstBlend") && material.GetFloat("_DstBlend") != 0)) return "透過・Cutout・特殊Blend設定";
            foreach (string name in new[] { "_UseParallax", "_UsePOM", "_UseMain2ndTex", "_UseMain3rdTex", "_UseDissolve", "_UseGlitter", "_UseEmission", "_UseEmission2nd", "_AudioLink2Vertex", "_UseAudioLink", "_ShiftBackfaceUV" })
                if (material.HasProperty(name) && material.GetFloat(name) != 0) return "UVや時間依存の機能が有効: " + name;
            // TTT's UV-channel translator does not preserve arbitrary UV transforms or vertex-ID usage.
            foreach (string name in new[] { "_MainTex_ScrollRotate", "_OutlineTex_ScrollRotate" })
                if (material.HasProperty(name) && material.GetVector(name) != Vector4.zero) return "UV移動・Dissolve等の設定: " + name;
            for (int i = 1; i <= 8; i++)
                foreach (string name in new[] { "_IDMask" + i, "_IDMaskPrior" + i })
                    if (material.HasProperty(name) && material.GetFloat(name) != 0) return "ID Maskが有効: " + name;
            foreach (string name in new[] { "_IDMaskIsBitmap", "_IDMaskCompile" })
                if (material.HasProperty(name) && material.GetFloat(name) != 0) return "ID Maskが有効: " + name;
            // TTT 1.0.1's bundled lilToon UV information reads AudioLinkMask_UVMode for this map.
            // Do not let that mismatch relocate a texture that the shader actually reads on another UV channel.
            if (shader == "Hidden/lilToonOutline" && material.HasProperty("_OutlineVectorTex") &&
                material.GetTexture("_OutlineVectorTex") != null &&
                material.HasProperty("_OutlineVectorUVMode") && material.HasProperty("_AudioLinkMask_UVMode") &&
                material.GetFloat("_OutlineVectorUVMode") != material.GetFloat("_AudioLinkMask_UVMode"))
                return "輪郭線ベクトルのUV指定を現行TTTで安全に処理できません";
            if (material.HasProperty("_DissolveParams") && material.GetVector("_DissolveParams").x != 0) return "Dissolveが有効";
            foreach (string name in new[] { "_ParallaxMap", "_DetailAlbedoMap", "_DetailNormalMap", "_EmissionMap" })
                if (standard && material.HasProperty(name) && material.GetTexture(name) != null) return "追加UV・発光等のテクスチャ: " + name;
            if (!(material.GetTexture("_MainTex") is Texture2D)) return "MainTexに通常のTexture2Dが必要";
            foreach (string name in material.GetTexturePropertyNames())
            {
                Texture texture = material.GetTexture(name);
                if (texture == null) continue;
                if (!(texture is Texture2D) && !(texture is Cubemap)) return "動的または特殊なテクスチャ: " + name;
                if (texture is Texture2D && (material.GetTextureScale(name) != Vector2.one || material.GetTextureOffset(name) != Vector2.zero))
                    return "Tiling／Offsetが標準値以外: " + name;
            }
            return null;
        }

        internal static bool Compatible(Material left, Material right, out string difference)
        {
            difference = null;
            if (left.shader != right.shader) difference = "Shader";
            else if (left.renderQueue != right.renderQueue || left.enableInstancing != right.enableInstancing ||
                     left.doubleSidedGI != right.doubleSidedGI || left.globalIlluminationFlags != right.globalIlluminationFlags ||
                     !left.shaderKeywords.OrderBy(x => x).SequenceEqual(right.shaderKeywords.OrderBy(x => x))) difference = "描画設定／キーワード";
            if (difference != null) return false;
            for (int pass = 0; pass < left.passCount; pass++)
                if (left.GetShaderPassEnabled(left.GetPassName(pass)) != right.GetShaderPassEnabled(left.GetPassName(pass)))
                { difference = "ShaderPass"; return false; }
            using (var a = new SerializedObject(left))
            using (var b = new SerializedObject(right))
                foreach (string name in new[] { "stringTagMap", "disabledShaderPasses" })
                {
                    var x = a.FindProperty(name); var y = b.FindProperty(name);
                    if (x != null && y != null && !SerializedProperty.DataEquals(x, y)) { difference = name; return false; }
                }
            Shader shader = left.shader;
            IDictionary leftUsage = TextureUsage(left), rightUsage = TextureUsage(right);
            for (int i = 0; i < shader.GetPropertyCount(); i++)
            {
                string name = shader.GetPropertyName(i);
                bool same;
                switch (shader.GetPropertyType(i))
                {
                    case ShaderPropertyType.Color: same = left.GetColor(name).Equals(right.GetColor(name)); break;
                    case ShaderPropertyType.Vector: same = left.GetVector(name).Equals(right.GetVector(name)); break;
                    case ShaderPropertyType.Float:
                    case ShaderPropertyType.Range: same = left.GetFloat(name).Equals(right.GetFloat(name)); break;
                    case ShaderPropertyType.Int: same = left.GetInteger(name) == right.GetInteger(name); break;
                    case ShaderPropertyType.Texture:
                        var a = left.GetTexture(name); var b = right.GetTexture(name);
                        bool uv0 = leftUsage?[name]?.ToString() == "UV0" && rightUsage?[name]?.ToString() == "UV0";
                        same = (a == b || (uv0 && a is Texture2D && b is Texture2D &&
                            a.filterMode == b.filterMode && a.wrapModeU == b.wrapModeU &&
                            a.wrapModeV == b.wrapModeV && a.anisoLevel == b.anisoLevel &&
                            a.graphicsFormat == b.graphicsFormat)) &&
                            left.GetTextureScale(name).Equals(right.GetTextureScale(name)) &&
                            left.GetTextureOffset(name).Equals(right.GetTextureOffset(name));
                        break;
                    default: same = false; break;
                }
                if (!same) { difference = name; return false; }
            }
            return true;
        }

        private static IDictionary TextureUsage(Material material)
        {
            // Ask the installed TTT shader implementation, rather than assuming shadow/outline maps use UV0.
            // A LUT shadow map, matcap, or UV1 texture must keep its original reference.
            var util = FindType("net.rs64.TexTransTool.TextureAtlas.TTShaderTextureUsageInformationUtil");
            return util?.GetMethod("GetContainsUVUsage", BindingFlags.Public | BindingFlags.Static)?
                .Invoke(null, new object[] { material }) as IDictionary;
        }

        private static string MeshRisk(Mesh mesh)
        {
            try
            {
                using var snapshot = MeshUtility.AcquireReadOnlyMeshData(mesh);
                var data = snapshot[0];
                if (!data.HasVertexAttribute(VertexAttribute.TexCoord0) || data.vertexCount == 0) return "UV0がありません";
                using var uv = new NativeArray<Vector2>(data.vertexCount, Allocator.Temp);
                data.GetUVs(0, uv);
                foreach (Vector2 point in uv)
                    if (!float.IsFinite(point.x) || !float.IsFinite(point.y) || point.x < -0.00001f || point.y < -0.00001f || point.x > 1.00001f || point.y > 1.00001f)
                        return "UV0が0～1の範囲外（繰り返し・UDIM等）";
                for (int i = 0; i < data.subMeshCount; i++)
                    if (data.GetSubMesh(i).topology != MeshTopology.Triangles) return "三角形以外のメッシュ";
            }
            catch (Exception) { return "UV0を安全に検査できません"; }
            return null;
        }

        internal static HashSet<Material> AnimatedMaterials(GameObject avatar, Renderer[] renderers)
        {
            var result = new HashSet<Material>();
            var visited = new HashSet<AnimationClip>();
            foreach (Component component in avatar.GetComponentsInChildren<Component>(true))
            {
                if (component == null) continue;
                if (EditorOnly(component.transform, avatar.transform)) continue;
                AddGeneratedMaterialChanges(component, avatar, renderers, result);
                using var data = new SerializedObject(component);
                var property = data.GetIterator();
                while (property.Next(true))
                {
                    if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                    Object value = property.objectReferenceValue;
                    var clips = value is RuntimeAnimatorController controller ? controller.animationClips :
                        value is AnimationClip clip ? new[] { clip } : Array.Empty<AnimationClip>();
                    foreach (AnimationClip animation in clips)
                    {
                        if (animation == null || !visited.Add(animation)) continue;
                        var bindings = AnimationUtility.GetCurveBindings(animation).Concat(AnimationUtility.GetObjectReferenceCurveBindings(animation));
                        foreach (var binding in bindings)
                        {
                            if (!typeof(Renderer).IsAssignableFrom(binding.type) ||
                                !(binding.propertyName.Contains("material") || binding.propertyName.Contains("m_Materials"))) continue;
                            foreach (Renderer r in renderers)
                            {
                                string path = AnimationUtility.CalculateTransformPath(r.transform, avatar.transform);
                                // An empty relative path can target the MA Merge Animator host, not just the avatar root.
                                if (string.IsNullOrEmpty(binding.path) || path == binding.path || path.EndsWith("/" + binding.path, StringComparison.Ordinal))
                                    result.UnionWith(r.sharedMaterials.Where(m => m != null));
                            }
                        }
                    }
                }
            }
            return result;
        }

        private static void AddGeneratedMaterialChanges(Component component, GameObject avatar, Renderer[] renderers, HashSet<Material> result)
        {
            Type type = component.GetType();
            foreach (string path in ToggleCreatorPaths(component, "ToggleMaterials", "ToggleShaderParameters", "ToggleShaderVectorParameters"))
            {
                Transform target = string.IsNullOrEmpty(path) ? avatar.transform : avatar.transform.Find(path);
                result.UnionWith(renderers.Where(r => target == null || r.transform == target)
                    .SelectMany(r => r.sharedMaterials).Where(m => m != null));
            }
            if (type.FullName == "nadena.dev.modular_avatar.core.ModularAvatarMaterialSetter")
            {
                // The setter creates curves later in the MA pipeline; no AnimationClip exists yet.
                if (!(type.GetProperty("Objects")?.GetValue(component) is IEnumerable entries))
                    throw new InvalidOperationException("MA Material Setterの対象を安全に確認できません。");
                foreach (object entry in entries)
                {
                    if (entry == null) continue;
                    var reference = entry.GetType().GetField("Object")?.GetValue(entry) as nadena.dev.modular_avatar.core.AvatarObjectReference;
                    GameObject target = reference?.Get(component);
                    if (target == null)
                    {
                        // An unresolved reference may become resolvable at build time. Do not guess its scope.
                        result.UnionWith(renderers.SelectMany(r => r.sharedMaterials).Where(m => m != null));
                    }
                    else result.UnionWith(target.GetComponents<Renderer>().SelectMany(r => r.sharedMaterials).Where(m => m != null));
                    if (entry.GetType().GetField("Material")?.GetValue(entry) is Material replacement) result.Add(replacement);
                }
            }
            else if (type.FullName == "nadena.dev.modular_avatar.core.ModularAvatarMaterialSwap")
            {
                // Include the whole swap scope, including automatic directory-based swaps.
                var reference = type.GetProperty("Root")?.GetValue(component) as nadena.dev.modular_avatar.core.AvatarObjectReference;
                GameObject target = reference?.Get(component);
                result.UnionWith(renderers.Where(r => target == null || r.transform.IsChildOf(target.transform))
                    .SelectMany(r => r.sharedMaterials).Where(m => m != null));
            }
        }

        // AvatarMenuCreator stores paths in dictionaries and only produces actual animation clips at build time.
        internal static IEnumerable<string> ToggleCreatorPaths(Component component, params string[] fields)
        {
            if (component.GetType().Name != "AvatarToggleMenuCreator") yield break;
            object menu = component.GetType().GetField("AvatarToggleMenu")?.GetValue(component);
            if (menu == null) throw new InvalidOperationException("AvatarMenuCreatorの設定を安全に確認できません。");
            foreach (string field in fields)
            {
                object dictionary = menu.GetType().GetField(field)?.GetValue(menu);
                if (!(dictionary?.GetType().GetProperty("Keys")?.GetValue(dictionary) is IEnumerable keys))
                    throw new InvalidOperationException("AvatarMenuCreatorの対象を安全に確認できません: " + field);
                foreach (object key in keys)
                {
                    string path = key as string ?? key?.GetType().GetField("Item1")?.GetValue(key) as string ??
                        key?.GetType().GetProperty("Item1")?.GetValue(key) as string;
                    if (path == null) throw new InvalidOperationException("AvatarMenuCreatorの対象パスを安全に確認できません。");
                    yield return path;
                }
            }
        }

        private static long MaxTextureArea(Material material) => material.GetTexturePropertyNames()
            .Select(material.GetTexture).OfType<Texture2D>().Select(t => (long)t.width * t.height).DefaultIfEmpty(0).Max();
        private static int RecommendedSize(long textureArea)
        {
            double area = textureArea * 1.25;
            return Math.Max(2048, Mathf.NextPowerOfTwo((int)Math.Ceiling(Math.Sqrt(area))));
        }
        private static bool Fits(long area, int size) => RecommendedSize(area) <= (size == 0 ? 8192 : size);

        internal static string Apply(GameObject outfit, GameObject avatar, IEnumerable<Material> selection, int size)
        {
            if (!Available(out string error)) throw new InvalidOperationException(error);
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("編集モードで実行してください。");
            Plan plan = Analyze(outfit, avatar, selection, size);
            if (plan.Groups.Count == 0) return "結合可能な組がないため、アトラス化は変更していません。既存設定の解除は解除ボタンから行えます。";
            Undo.IncrementCurrentGroup(); int undo = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Configure TTT Outfit Atlas");
            var previous = Markers(outfit);
            try
            {
                foreach (Group group in plan.Groups)
                {
                    var host = new GameObject("アトラス [for こまど] " + group.Reference.name);
                    Undo.RegisterCreatedObjectUndo(host, "Create TTT Atlas");
                    // Keep TTT active even when this outfit starts inactive and is enabled by a menu later.
                    Undo.SetTransformParent(host.transform, avatar.transform, "Parent TTT Atlas");
                    host.transform.localPosition = Vector3.zero; host.transform.localRotation = Quaternion.identity; host.transform.localScale = Vector3.one;
                    var marker = Undo.AddComponent<ForKomadoAtlasMarker>(host);
                    marker.OutfitRoot = outfit;
                    Component atlas = Undo.AddComponent(host, FindType(AtlasTypeName));
                    marker.AtlasComponent = atlas;
                    using var data = new SerializedObject(atlas);
                    var targets = Required(data, "AtlasTargetMaterials"); targets.arraySize = group.Materials.Count;
                    for (int i = 0; i < targets.arraySize; i++) targets.GetArrayElementAtIndex(i).objectReferenceValue = group.Materials[i];
                    Required(data, "MergeMaterialGroups").arraySize = 0;
                    Required(data, "AllMaterialMergeReference").objectReferenceValue = group.Reference;
                    Required(data, "AtlasSetting.AtlasTextureSize").intValue = group.Size;
                    Required(data, "AtlasSetting.CustomAspect").boolValue = false;
                    Required(data, "AtlasSetting.AtlasTargetUVChannel").intValue = 0;
                    Required(data, "AtlasSetting.IncludeDisabledRenderer").boolValue = true;
                    Required(data, "AtlasSetting.PixelNormalize").boolValue = true;
                    Required(data, "AtlasSetting.ForceSizePriority").boolValue = false;
                    Required(data, "AtlasSetting.ForceSetTexture").boolValue = false;
                    Required(data, "AtlasSetting.UsePrimaryMaximumTexture").boolValue = true;
                    // Keep the normal-map rules, but remove default lossy texture downscaling.
                    var fine = Required(data, "AtlasSetting.TextureFineTuning");
                    for (int i = fine.arraySize - 1; i >= 0; i--)
                        if (fine.GetArrayElementAtIndex(i).managedReferenceFullTypename.EndsWith(".Resize", StringComparison.Ordinal))
                            fine.DeleteArrayElementAtIndex(i);
                    Type compressType = FindType("net.rs64.TexTransTool.TextureAtlas.FineTuning.Compress");
                    if (compressType == null) throw new InvalidOperationException("TTTの画質設定を確認できません。");
                    object highQuality = Activator.CreateInstance(compressType);
                    var quality = compressType.GetField("FormatQualityValue");
                    quality.SetValue(highQuality, Enum.Parse(quality.FieldType, "High"));
                    compressType.GetField("CompressionQuality").SetValue(highQuality, 100);
                    ((IList)compressType.GetField("PropertyNameList").GetValue(highQuality)).Clear();
                    var select = compressType.GetField("Select");
                    select.SetValue(highQuality, Enum.Parse(select.FieldType, "NotEqual"));
                    fine.arraySize++;
                    fine.GetArrayElementAtIndex(fine.arraySize - 1).managedReferenceValue = highQuality;
                    data.ApplyModifiedProperties();
                    EditorUtility.SetDirty(atlas); EditorUtility.SetDirty(marker);
                }
                foreach (var marker in previous) RemoveMarker(marker);
                Undo.CollapseUndoOperations(undo);
                EditorSceneManager.MarkSceneDirty(outfit.scene);
            }
            catch { Undo.RevertAllDownToGroup(undo); throw; }
            return plan.Summary + " の非破壊TTT設定を作成しました。プレビューで確認してください。";
        }

        // Recheck authored groups before upstream build passes replace materials.
        // This prevents a changed source silently inheriting a now-incompatible reference.
        internal static void ValidateGenerated(GameObject avatar)
        {
            var seen = new HashSet<Material>();
            foreach (var marker in avatar.GetComponentsInChildren<ForKomadoAtlasMarker>(true))
            {
                if (marker.AtlasComponent == null || !marker.AtlasComponent.gameObject.activeInHierarchy) continue;
                using var data = new SerializedObject(marker.AtlasComponent);
                var targets = Required(data, "AtlasTargetMaterials");
                var sources = new List<Material>();
                for (int i = 0; i < targets.arraySize; i++)
                {
                    if (!(targets.GetArrayElementAtIndex(i).objectReferenceValue is Material material))
                        throw new InvalidOperationException("自動アトラス化の対象が失われています。ツールで再設定してください。");
                    if (!seen.Add(material))
                        throw new InvalidOperationException("自動アトラス化の対象が複数組で重複しています: " + material.name);
                    sources.Add(material);
                }
                var reference = Required(data, "AllMaterialMergeReference").objectReferenceValue as Material;
                if (reference == null || !sources.Contains(reference) || Required(data, "MergeMaterialGroups").arraySize != 0)
                    throw new InvalidOperationException("自動アトラス化の基準・グループ設定が変わっています。ツールで再設定してください。");
                int size = Required(data, "AtlasSetting.AtlasTextureSize").intValue;
                var plan = Analyze(marker.OutfitRoot, avatar, sources, size);
                if (sources.Count < 2 || plan.Groups.Count != 1 ||
                    !new HashSet<Material>(plan.Groups[0].Materials).SetEquals(sources))
                    throw new InvalidOperationException("自動アトラス化の元設定・使用先が変わり、見た目優先の条件を満たしません: " +
                        marker.name + "。詳細設定で再判定・更新してください。");
            }
        }

        private static SerializedProperty Required(SerializedObject data, string path) => data.FindProperty(path) ??
            throw new InvalidOperationException("TTTの設定形式に対応していません: " + path);
        private static void RemoveMarker(ForKomadoAtlasMarker marker)
        {
            if (marker == null) return;
            var host = marker.gameObject;
            if (marker.AtlasComponent != null && marker.AtlasComponent.gameObject == host && marker.AtlasComponent.GetType().FullName == AtlasTypeName)
                Undo.DestroyObjectImmediate(marker.AtlasComponent);
            Undo.DestroyObjectImmediate(marker);
            if (host.transform.childCount == 0 && host.GetComponents<Component>().Length == 1) Undo.DestroyObjectImmediate(host);
        }
        internal static void Remove(GameObject outfit)
        {
            if (outfit == null || EditorApplication.isPlayingOrWillChangePlaymode) return;
            Undo.IncrementCurrentGroup(); int undo = Undo.GetCurrentGroup();
            foreach (var marker in Markers(outfit)) RemoveMarker(marker);
            Undo.CollapseUndoOperations(undo); EditorSceneManager.MarkSceneDirty(outfit.scene);
        }

        internal static TogglablePreviewNode PreviewNode()
        {
            var plugin = FindType("net.rs64.TexTransTool.NDMF.NDMFPlugin");
            var nodes = plugin?.GetField("s_togglablePreviewPhases", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) as IDictionary;
            if (nodes != null)
                foreach (DictionaryEntry pair in nodes)
                    if (pair.Key.ToString() == "Optimizing") return pair.Value as TogglablePreviewNode;
            return null;
        }
    }
}
