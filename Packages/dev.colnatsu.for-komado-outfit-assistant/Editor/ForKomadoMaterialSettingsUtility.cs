using System;
using System.Collections.Generic;
using System.Linq;
using ForKomadoTools.AvatarScale;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace ForKomadoTools.AvatarScale.Editor
{
    internal readonly struct ForKomadoMaterialCopyResult
    {
        public ForKomadoMaterialCopyResult(
            int shadowProperties,
            int outlineProperties,
            int keywords,
            bool shaderChanged)
        {
            ShadowProperties = shadowProperties;
            OutlineProperties = outlineProperties;
            Keywords = keywords;
            ShaderChanged = shaderChanged;
        }

        public int ShadowProperties { get; }
        public int OutlineProperties { get; }
        public int Keywords { get; }
        public bool ShaderChanged { get; }
        public bool Changed => ShadowProperties > 0 || OutlineProperties > 0 || Keywords > 0 || ShaderChanged;
    }

    internal static class ForKomadoMaterialSettingsUtility
    {
        internal static List<Material> FindOutfitMaterials(GameObject outfitRoot)
        {
            var result = new List<Material>();
            var seen = new HashSet<Material>();

            foreach (GameObject meshObject in ForKomadoOutfitMenuUtility.FindMeshObjects(
                         outfitRoot,
                         requireToggleable: false))
            {
                foreach (Renderer renderer in meshObject.GetComponents<Renderer>())
                {
                    ForKomadoMaterialMatchSettings nearestSettings =
                        renderer.GetComponentInParent<ForKomadoMaterialMatchSettings>(true);
                    if (nearestSettings != null &&
                        nearestSettings.gameObject != outfitRoot &&
                        nearestSettings.transform.IsChildOf(outfitRoot.transform))
                    {
                        // A nested material configuration owns this renderer. Keep it out
                        // of the parent root's material list so the UI matches build scope.
                        continue;
                    }

                    foreach (Material material in renderer.sharedMaterials)
                    {
                        if (material != null && seen.Add(material))
                        {
                            result.Add(material);
                        }
                    }
                }
            }

            return result;
        }

        internal static bool IsOwnedBySettings(
            Renderer renderer,
            ForKomadoMaterialMatchSettings settings)
        {
            if (renderer == null || settings == null)
            {
                return false;
            }

            // The closest settings component owns the renderer. This gives nested
            // outfits a deterministic override and keeps Preview/build behavior equal.
            return renderer.GetComponentInParent<ForKomadoMaterialMatchSettings>(true) == settings;
        }

        internal static Material CreateMatchedMaterial(
            Material source,
            Material target,
            bool copyShadow,
            bool copyOutline,
            out ForKomadoMaterialCopyResult result)
        {
            if (source == null || target == null)
            {
                result = default;
                return null;
            }

            var clone = new Material(target)
            {
                name = target.name + " [for こまど 影・輪郭線]"
            };
            result = CopySettings(source, clone, copyShadow, copyOutline);
            if (result.Changed)
            {
                return clone;
            }

            UnityEngine.Object.DestroyImmediate(clone);
            return null;
        }

        internal static ForKomadoMaterialCopyResult CopySettings(
            Material source,
            Material target,
            bool copyShadow,
            bool copyOutline)
        {
            if (source == null || target == null || source.shader == null || target.shader == null)
            {
                return default;
            }

            bool shaderChanged = copyOutline && MatchLilToonOutlineVariant(source, target);
            int shadowProperties = 0;
            int outlineProperties = 0;
            Dictionary<string, ShaderUtil.ShaderPropertyType> targetPropertyTypes =
                GetShaderPropertyTypes(target.shader);
            int propertyCount = ShaderUtil.GetPropertyCount(source.shader);
            for (int index = 0; index < propertyCount; index++)
            {
                string propertyName = ShaderUtil.GetPropertyName(source.shader, index);
                bool isShadow = copyShadow && IsShadowProperty(propertyName);
                bool isOutline = copyOutline && IsOutlineProperty(propertyName);
                ShaderUtil.ShaderPropertyType sourcePropertyType =
                    ShaderUtil.GetPropertyType(source.shader, index);
                if ((!isShadow && !isOutline) ||
                    !target.HasProperty(propertyName) ||
                    !targetPropertyTypes.TryGetValue(
                        propertyName,
                        out ShaderUtil.ShaderPropertyType targetPropertyType) ||
                    !ArePropertyTypesCompatible(sourcePropertyType, targetPropertyType))
                {
                    continue;
                }

                if (!TryCopyProperty(
                        source,
                        target,
                        propertyName,
                        sourcePropertyType,
                        targetPropertyType))
                {
                    continue;
                }

                if (isShadow)
                {
                    shadowProperties++;
                }

                if (isOutline)
                {
                    outlineProperties++;
                }
            }

            int keywords = CopyFeatureKeywords(source, target, copyShadow, copyOutline);
            return new ForKomadoMaterialCopyResult(
                shadowProperties,
                outlineProperties,
                keywords,
                shaderChanged);
        }

        internal static int CountCompatibleProperties(
            Material source,
            Material target,
            bool copyShadow,
            bool copyOutline)
        {
            if (source == null || target == null || source.shader == null || target.shader == null)
            {
                return 0;
            }

            int count = 0;
            Dictionary<string, ShaderUtil.ShaderPropertyType> targetPropertyTypes =
                GetShaderPropertyTypes(target.shader);
            int propertyCount = ShaderUtil.GetPropertyCount(source.shader);
            for (int index = 0; index < propertyCount; index++)
            {
                string propertyName = ShaderUtil.GetPropertyName(source.shader, index);
                ShaderUtil.ShaderPropertyType sourcePropertyType =
                    ShaderUtil.GetPropertyType(source.shader, index);
                if (((copyShadow && IsShadowProperty(propertyName)) ||
                      (copyOutline && IsOutlineProperty(propertyName))) &&
                    target.HasProperty(propertyName) &&
                    targetPropertyTypes.TryGetValue(
                        propertyName,
                        out ShaderUtil.ShaderPropertyType targetPropertyType) &&
                    ArePropertyTypesCompatible(sourcePropertyType, targetPropertyType))
                {
                    count++;
                }
            }

            return count;
        }

        private static Dictionary<string, ShaderUtil.ShaderPropertyType> GetShaderPropertyTypes(
            Shader shader)
        {
            var result = new Dictionary<string, ShaderUtil.ShaderPropertyType>(
                StringComparer.Ordinal);
            if (shader == null)
            {
                return result;
            }

            int propertyCount = ShaderUtil.GetPropertyCount(shader);
            for (int index = 0; index < propertyCount; index++)
            {
                result[ShaderUtil.GetPropertyName(shader, index)] =
                    ShaderUtil.GetPropertyType(shader, index);
            }

            return result;
        }

        private static bool IsSupportedPropertyType(ShaderUtil.ShaderPropertyType propertyType)
        {
            return propertyType == ShaderUtil.ShaderPropertyType.Color ||
                   propertyType == ShaderUtil.ShaderPropertyType.Vector ||
                   propertyType == ShaderUtil.ShaderPropertyType.Float ||
                   propertyType == ShaderUtil.ShaderPropertyType.Range ||
                   propertyType == ShaderUtil.ShaderPropertyType.Int ||
                   propertyType == ShaderUtil.ShaderPropertyType.TexEnv;
        }

        private static bool ArePropertyTypesCompatible(
            ShaderUtil.ShaderPropertyType sourceType,
            ShaderUtil.ShaderPropertyType targetType)
        {
            if (!IsSupportedPropertyType(sourceType) || !IsSupportedPropertyType(targetType))
            {
                return false;
            }

            if (IsNumericPropertyType(sourceType) && IsNumericPropertyType(targetType))
            {
                return true;
            }

            if (IsVectorPropertyType(sourceType) && IsVectorPropertyType(targetType))
            {
                return true;
            }

            return sourceType == ShaderUtil.ShaderPropertyType.TexEnv &&
                   targetType == ShaderUtil.ShaderPropertyType.TexEnv;
        }

        private static bool IsNumericPropertyType(ShaderUtil.ShaderPropertyType propertyType)
        {
            return propertyType == ShaderUtil.ShaderPropertyType.Float ||
                   propertyType == ShaderUtil.ShaderPropertyType.Range ||
                   propertyType == ShaderUtil.ShaderPropertyType.Int;
        }

        private static bool IsVectorPropertyType(ShaderUtil.ShaderPropertyType propertyType)
        {
            return propertyType == ShaderUtil.ShaderPropertyType.Color ||
                   propertyType == ShaderUtil.ShaderPropertyType.Vector;
        }

        private static bool TryCopyProperty(
            Material source,
            Material target,
            string propertyName,
            ShaderUtil.ShaderPropertyType sourceType,
            ShaderUtil.ShaderPropertyType targetType)
        {
            if (IsNumericPropertyType(sourceType) && IsNumericPropertyType(targetType))
            {
                float value = sourceType == ShaderUtil.ShaderPropertyType.Int
                    ? source.GetInt(propertyName)
                    : source.GetFloat(propertyName);
                if (targetType == ShaderUtil.ShaderPropertyType.Int)
                {
                    target.SetInt(propertyName, Mathf.RoundToInt(value));
                }
                else
                {
                    target.SetFloat(propertyName, value);
                }

                return true;
            }

            if (IsVectorPropertyType(sourceType) && IsVectorPropertyType(targetType))
            {
                Vector4 value = sourceType == ShaderUtil.ShaderPropertyType.Color
                    ? source.GetColor(propertyName)
                    : source.GetVector(propertyName);
                if (targetType == ShaderUtil.ShaderPropertyType.Color)
                {
                    target.SetColor(
                        propertyName,
                        new Color(value.x, value.y, value.z, value.w));
                }
                else
                {
                    target.SetVector(propertyName, value);
                }

                return true;
            }

            if (sourceType == ShaderUtil.ShaderPropertyType.TexEnv &&
                targetType == ShaderUtil.ShaderPropertyType.TexEnv)
            {
                target.SetTexture(propertyName, source.GetTexture(propertyName));
                target.SetTextureScale(propertyName, source.GetTextureScale(propertyName));
                target.SetTextureOffset(propertyName, source.GetTextureOffset(propertyName));
                return true;
            }

            return false;
        }

        private static int CopyFeatureKeywords(
            Material source,
            Material target,
            bool copyShadow,
            bool copyOutline)
        {
            if (source.shader != target.shader &&
                (!IsLilToonShader(source.shader.name) || !IsLilToonShader(target.shader.name)))
            {
                return 0;
            }

            bool IsManagedKeyword(string keyword)
            {
                return (copyShadow && keyword.IndexOf("SHADOW", StringComparison.OrdinalIgnoreCase) >= 0) ||
                       (copyOutline && keyword.IndexOf("OUTLINE", StringComparison.OrdinalIgnoreCase) >= 0);
            }

            var sourceKeywords = new HashSet<string>(
                source.shaderKeywords.Where(IsManagedKeyword),
                StringComparer.Ordinal);
            var targetKeywords = target.shaderKeywords
                .Where(IsManagedKeyword)
                .ToArray();
            int changes = 0;
            foreach (string keyword in targetKeywords)
            {
                if (!sourceKeywords.Contains(keyword))
                {
                    target.DisableKeyword(keyword);
                    changes++;
                }
            }

            foreach (string keyword in sourceKeywords)
            {
                LocalKeyword localKeyword = target.shader.keywordSpace.FindKeyword(keyword);
                if (localKeyword.isValid && !target.IsKeywordEnabled(localKeyword))
                {
                    target.EnableKeyword(localKeyword);
                    changes++;
                }
            }

            return changes;
        }

        private static bool MatchLilToonOutlineVariant(Material source, Material target)
        {
            string sourceName = source.shader.name;
            string targetName = target.shader.name;
            if (!IsLilToonShader(sourceName) || !IsLilToonShader(targetName))
            {
                return false;
            }

            bool sourceUsesOutline = UsesOutlineVariant(sourceName);
            bool targetUsesOutline = UsesOutlineVariant(targetName);
            if (sourceUsesOutline == targetUsesOutline || IsOutlineOnlyShader(targetName))
            {
                return false;
            }

            string desiredName = GetLilToonOutlineVariantName(targetName, sourceUsesOutline);
            Shader desiredShader = !string.IsNullOrWhiteSpace(desiredName)
                ? Shader.Find(desiredName)
                : null;
            if (desiredShader == null || desiredShader == target.shader)
            {
                return false;
            }

            target.shader = desiredShader;
            return true;
        }

        private static string GetLilToonOutlineVariantName(string shaderName, bool enableOutline)
        {
            if (enableOutline)
            {
                if (string.Equals(shaderName, "lilToon", StringComparison.Ordinal))
                {
                    return "Hidden/lilToonOutline";
                }

                if (string.Equals(shaderName, "_lil/lilToonMulti", StringComparison.Ordinal))
                {
                    return "Hidden/lilToonMultiOutline";
                }

                return shaderName.StartsWith("Hidden/lilToon", StringComparison.Ordinal) &&
                       !shaderName.EndsWith("Outline", StringComparison.Ordinal)
                    ? shaderName + "Outline"
                    : null;
            }

            if (string.Equals(shaderName, "Hidden/lilToonOutline", StringComparison.Ordinal))
            {
                return "lilToon";
            }

            if (string.Equals(shaderName, "Hidden/lilToonMultiOutline", StringComparison.Ordinal))
            {
                return "_lil/lilToonMulti";
            }

            return shaderName.StartsWith("Hidden/lilToon", StringComparison.Ordinal) &&
                   shaderName.EndsWith("Outline", StringComparison.Ordinal)
                ? shaderName.Substring(0, shaderName.Length - "Outline".Length)
                : null;
        }

        private static bool IsLilToonShader(string shaderName)
        {
            return !string.IsNullOrWhiteSpace(shaderName) &&
                   (shaderName.IndexOf("lilToon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    shaderName.IndexOf("_lil/", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static bool UsesOutlineVariant(string shaderName)
        {
            return shaderName.EndsWith("Outline", StringComparison.Ordinal) ||
                   IsOutlineOnlyShader(shaderName);
        }

        private static bool IsOutlineOnlyShader(string shaderName)
        {
            return shaderName.IndexOf("OutlineOnly", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsShadowProperty(string propertyName)
        {
            return propertyName.IndexOf("_Shadow", StringComparison.Ordinal) >= 0 ||
                   string.Equals(propertyName, "_UseShadow", StringComparison.Ordinal) ||
                   string.Equals(propertyName, "_lilShadowCasterBias", StringComparison.Ordinal) ||
                   string.Equals(propertyName, "_BackfaceForceShadow", StringComparison.Ordinal);
        }

        private static bool IsOutlineProperty(string propertyName)
        {
            if (string.Equals(propertyName, "_UseOutline", StringComparison.Ordinal))
            {
                return true;
            }

            return propertyName.IndexOf("_Outline", StringComparison.Ordinal) >= 0 &&
                   !IsRenderingProperty(propertyName);
        }

        private static bool IsRenderingProperty(string propertyName)
        {
            return propertyName.IndexOf("Cull", StringComparison.Ordinal) >= 0 ||
                   propertyName.IndexOf("Src", StringComparison.Ordinal) >= 0 ||
                   propertyName.IndexOf("Dst", StringComparison.Ordinal) >= 0 ||
                   propertyName.IndexOf("BlendOp", StringComparison.Ordinal) >= 0 ||
                   propertyName.IndexOf("ZClip", StringComparison.Ordinal) >= 0 ||
                   propertyName.IndexOf("ZWrite", StringComparison.Ordinal) >= 0 ||
                   propertyName.IndexOf("ZTest", StringComparison.Ordinal) >= 0 ||
                   propertyName.IndexOf("Stencil", StringComparison.Ordinal) >= 0 ||
                   propertyName.IndexOf("OffsetFactor", StringComparison.Ordinal) >= 0 ||
                   propertyName.IndexOf("OffsetUnits", StringComparison.Ordinal) >= 0 ||
                   propertyName.IndexOf("ColorMask", StringComparison.Ordinal) >= 0 ||
                   propertyName.IndexOf("AlphaToMask", StringComparison.Ordinal) >= 0;
        }
    }
}
