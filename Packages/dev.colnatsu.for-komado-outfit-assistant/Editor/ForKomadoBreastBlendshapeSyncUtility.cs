using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ForKomadoTools.AvatarScale;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEngine;

namespace ForKomadoTools.AvatarScale.Editor
{
    internal readonly struct BlendshapeShapeMatch
    {
        public SkinnedMeshRenderer SourceRenderer { get; }
        public string SourceShape { get; }
        public string LocalShape { get; }

        public BlendshapeShapeMatch(string sourceShape, string localShape, SkinnedMeshRenderer sourceRenderer = null)
        {
            SourceRenderer = sourceRenderer;
            SourceShape = sourceShape;
            LocalShape = localShape;
        }
    }

    internal sealed class BreastBlendshapeTarget
    {
        public SkinnedMeshRenderer Renderer { get; }
        public IReadOnlyList<BlendshapeShapeMatch> MatchingShapes { get; }
        public int MatchingShapeCount => MatchingShapes.Count;

        public BreastBlendshapeTarget(
            SkinnedMeshRenderer renderer,
            IReadOnlyList<BlendshapeShapeMatch> matchingShapes)
        {
            Renderer = renderer;
            MatchingShapes = matchingShapes;
        }
    }

    internal readonly struct BreastBlendshapeRepairResult
    {
        public int TargetMeshes { get; }
        public int AddedComponents { get; }
        public int RepairedComponents { get; }
        public int UnchangedComponents { get; }
        public int RemovedWrongBindings { get; }
        public int RemovedComponents { get; }

        public BreastBlendshapeRepairResult(
            int targetMeshes,
            int addedComponents,
            int repairedComponents,
            int unchangedComponents,
            int removedWrongBindings,
            int removedComponents)
        {
            TargetMeshes = targetMeshes;
            AddedComponents = addedComponents;
            RepairedComponents = repairedComponents;
            UnchangedComponents = unchangedComponents;
            RemovedWrongBindings = removedWrongBindings;
            RemovedComponents = removedComponents;
        }

        public override string ToString()
        {
            return $"対象 {TargetMeshes} / 追加 {AddedComponents} / 修復 {RepairedComponents} / " +
                   $"変更なし {UnchangedComponents} / " +
                   $"Binding削除 {RemovedWrongBindings} / Component削除 {RemovedComponents}";
        }
    }

    internal static class ForKomadoBreastBlendshapeSyncUtility
    {
        private static readonly string[] BigShapeAliases =
        {
            "Breasts_big", "Breasts_Big", "Breast_big", "Breast_Big", "Bust_big", "Bust_Big"
        };

        private static readonly string[] SmallShapeAliases =
        {
            "Breasts_small", "Breasts_Small", "Breast_small", "Breast_Small", "Bust_small", "Bust_Small"
        };

        private static readonly string[] WaistSlimShapeAliases =
        {
            "Waist_slim", "Waist_Slim", "waist_slim", "WaistSlim"
        };

        private static readonly MethodInfo RebindMethod = typeof(ModularAvatarBlendshapeSync).GetMethod(
            "Rebind",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        public static bool TryFindBodyRenderer(
            GameObject avatarRoot,
            GameObject outfitRoot,
            ForKomadoAvatar avatar,
            out SkinnedMeshRenderer bodyRenderer,
            out string bigShape,
            out string smallShape)
        {
            bodyRenderer = null;
            bigShape = null;
            smallShape = null;

            if (avatarRoot == null)
            {
                return false;
            }

            string[] preferredNames = avatar == ForKomadoAvatar.Lime
                ? new[] { "Body_Base", "Boby_Base", "Body_base", "Boby_base" }
                : new[] { "Body_base", "Boby_base", "Body_Base", "Boby_Base" };

            int bestScore = int.MinValue;
            foreach (SkinnedMeshRenderer renderer in avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (renderer == null || renderer.sharedMesh == null ||
                    (outfitRoot != null && renderer.transform.IsChildOf(outfitRoot.transform)))
                {
                    continue;
                }

                if (renderer.sharedMesh.blendShapeCount == 0)
                {
                    continue;
                }

                int score = ScoreBodyName(renderer.gameObject.name, preferredNames);
                if (score <= 0 || score <= bestScore)
                {
                    continue;
                }

                bestScore = score;
                bodyRenderer = renderer;
                TryFindBreastBigShape(renderer.sharedMesh, out bigShape);
                TryFindBreastSmallShape(renderer.sharedMesh, out smallShape);
            }

            return bodyRenderer != null;
        }

        public static List<BreastBlendshapeTarget> FindOutfitTargets(
            GameObject outfitRoot,
            SkinnedMeshRenderer bodyRenderer,
            GameObject avatarRoot)
        {
            var targets = new List<BreastBlendshapeTarget>();
            if (outfitRoot == null)
            {
                return targets;
            }

            if (bodyRenderer == null || bodyRenderer.sharedMesh == null ||
                bodyRenderer.sharedMesh.blendShapeCount == 0)
            {
                return targets;
            }

            var sources = new List<SkinnedMeshRenderer> { bodyRenderer };
            if (avatarRoot != null)
            {
                sources.AddRange(avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(source => source != bodyRenderer && source.sharedMesh != null && source.sharedMesh.blendShapeCount > 0 &&
                        !source.transform.IsChildOf(outfitRoot.transform) && Normalize(source.gameObject.name) == "bodyall")
                    .OrderByDescending(source => source.gameObject.activeInHierarchy && source.enabled));
            }

            foreach (SkinnedMeshRenderer renderer in outfitRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (renderer == null || renderer == bodyRenderer || renderer.sharedMesh == null)
                {
                    continue;
                }

                // One driver per local shape. Keep the selected Body as the priority source.
                var matchingShapes = new List<BlendshapeShapeMatch>();
                var claimed = new HashSet<string>(StringComparer.Ordinal);
                foreach (SkinnedMeshRenderer source in sources)
                {
                    foreach (BlendshapeShapeMatch match in FindMatchingShapes(source.sharedMesh, renderer.sharedMesh))
                    {
                        if (claimed.Add(match.LocalShape))
                            matchingShapes.Add(new BlendshapeShapeMatch(match.SourceShape, match.LocalShape, source));
                    }
                }
                if (matchingShapes.Count > 0)
                {
                    targets.Add(new BreastBlendshapeTarget(renderer, matchingShapes));
                }
            }

            return targets;
        }

        public static bool TryValidateAvatarPair(
            GameObject outfitRoot,
            GameObject avatarRoot,
            SkinnedMeshRenderer bodyRenderer,
            out string errorMessage)
        {
            if (outfitRoot == null)
            {
                errorMessage = "衣装ルートが設定されていません。";
                return false;
            }

            if (avatarRoot == null)
            {
                errorMessage = "変換先アバターが設定されていません。";
                return false;
            }

            if (bodyRenderer == null || bodyRenderer.sharedMesh == null)
            {
                errorMessage = "アバターのBodyメッシュが設定されていません。";
                return false;
            }

            if (outfitRoot == avatarRoot || !outfitRoot.transform.IsChildOf(avatarRoot.transform))
            {
                errorMessage = "衣装ルートは変換先アバター直下、またはその子階層から選んでください。";
                return false;
            }

            bool bodyBelongsToAvatar = bodyRenderer.gameObject == avatarRoot ||
                                       bodyRenderer.transform.IsChildOf(avatarRoot.transform);
            if (!bodyBelongsToAvatar || bodyRenderer.transform.IsChildOf(outfitRoot.transform))
            {
                errorMessage = "Bodyと衣装ルートが同じ変換先アバターに属していません。";
                return false;
            }

            errorMessage = null;
            return true;
        }

        public static BreastBlendshapeRepairResult Repair(
            GameObject outfitRoot,
            GameObject avatarRoot,
            SkinnedMeshRenderer bodyRenderer)
        {
            if (!TryValidateAvatarPair(outfitRoot, avatarRoot, bodyRenderer, out string validationError))
            {
                throw new InvalidOperationException(validationError);
            }

            List<BreastBlendshapeTarget> targets = FindOutfitTargets(outfitRoot, bodyRenderer, avatarRoot);
            var validRenderers = new HashSet<SkinnedMeshRenderer>(targets.Select(target => target.Renderer));
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Repair ForKomado Blendshape Sync");

            int addedComponents = 0;
            int repairedComponents = 0;
            int unchangedComponents = 0;
            int removedWrongBindings = 0;
            int removedComponents = 0;

            ModularAvatarBlendshapeSync[] existingSyncs =
                outfitRoot.GetComponentsInChildren<ModularAvatarBlendshapeSync>(true);

            foreach (ModularAvatarBlendshapeSync sync in existingSyncs)
            {
                SkinnedMeshRenderer localRenderer = sync.GetComponent<SkinnedMeshRenderer>();
                if (validRenderers.Contains(localRenderer))
                {
                    continue;
                }

                removedWrongBindings += sync.Bindings?.Count ?? 0;
                Undo.DestroyObjectImmediate(sync);
                removedComponents++;
            }

            foreach (BreastBlendshapeTarget target in targets)
            {
                List<BlendshapeBinding> desiredBindings = target.MatchingShapes
                    .Select(match => CreateBinding(
                        match.SourceRenderer,
                        match.SourceShape,
                        match.LocalShape))
                    .ToList();
                ModularAvatarBlendshapeSync[] rendererSyncs =
                    target.Renderer.GetComponents<ModularAvatarBlendshapeSync>();
                ModularAvatarBlendshapeSync sync = rendererSyncs.FirstOrDefault();
                foreach (ModularAvatarBlendshapeSync extraSync in rendererSyncs.Skip(1))
                {
                    removedWrongBindings += extraSync.Bindings?.Count ?? 0;
                    Undo.DestroyObjectImmediate(extraSync);
                    removedComponents++;
                }

                bool wasAdded = sync == null;
                if (sync == null)
                {
                    sync = Undo.AddComponent<ModularAvatarBlendshapeSync>(target.Renderer.gameObject);
                    addedComponents++;
                }

                if (!wasAdded && HasCorrectManagedBindings(
                        sync,
                        desiredBindings))
                {
                    unchangedComponents++;
                    continue;
                }

                List<BlendshapeBinding> currentBindings =
                    sync.Bindings ?? new List<BlendshapeBinding>();
                removedWrongBindings += currentBindings.Count(binding =>
                    !desiredBindings.Any(desired => BindingMatches(
                        sync,
                        binding,
                        desired)));

                if (!wasAdded)
                {
                    repairedComponents++;
                }

                SetBindings(sync, desiredBindings);
            }

            Undo.CollapseUndoOperations(undoGroup);
            return new BreastBlendshapeRepairResult(
                targets.Count,
                addedComponents,
                repairedComponents,
                unchangedComponents,
                removedWrongBindings,
                removedComponents);
        }

        public static bool TryFindBreastShapes(Mesh mesh, out string bigShape, out string smallShape)
        {
            bool hasBigShape = TryFindBreastBigShape(mesh, out bigShape);
            bool hasSmallShape = TryFindBreastSmallShape(mesh, out smallShape);
            return hasBigShape && hasSmallShape;
        }

        public static bool TryFindBreastBigShape(Mesh mesh, out string bigShape)
        {
            bigShape = FindShape(mesh, BigShapeAliases);
            return !string.IsNullOrEmpty(bigShape);
        }

        public static bool TryFindBreastSmallShape(Mesh mesh, out string smallShape)
        {
            smallShape = FindShape(mesh, SmallShapeAliases);
            return !string.IsNullOrEmpty(smallShape);
        }

        public static bool TryFindWaistSlimShape(Mesh mesh, out string waistSlimShape)
        {
            waistSlimShape = FindShape(mesh, WaistSlimShapeAliases);
            return !string.IsNullOrEmpty(waistSlimShape);
        }

        private static int ScoreBodyName(string objectName, IReadOnlyList<string> preferredNames)
        {
            for (int index = 0; index < preferredNames.Count; index++)
            {
                if (string.Equals(objectName, preferredNames[index], StringComparison.Ordinal))
                {
                    return 1000 - index * 50;
                }
            }

            for (int index = 0; index < preferredNames.Count; index++)
            {
                if (string.Equals(objectName, preferredNames[index], StringComparison.OrdinalIgnoreCase))
                {
                    return 700 - index * 20;
                }
            }

            string normalized = Normalize(objectName);
            if (normalized == "bodybase" || normalized == "bobybase") return 500;
            if (normalized == "bodyall") return 400;
            return normalized == "body" ? 450 : 0;
        }

        private static string FindShape(Mesh mesh, IReadOnlyList<string> aliases)
        {
            if (mesh == null)
            {
                return null;
            }

            for (int aliasIndex = 0; aliasIndex < aliases.Count; aliasIndex++)
            {
                string alias = aliases[aliasIndex];
                for (int shapeIndex = 0; shapeIndex < mesh.blendShapeCount; shapeIndex++)
                {
                    string actualName = mesh.GetBlendShapeName(shapeIndex);
                    if (string.Equals(actualName, alias, StringComparison.Ordinal))
                    {
                        return actualName;
                    }
                }
            }

            var normalizedAliases = new HashSet<string>(aliases.Select(Normalize));
            for (int shapeIndex = 0; shapeIndex < mesh.blendShapeCount; shapeIndex++)
            {
                string actualName = mesh.GetBlendShapeName(shapeIndex);
                if (normalizedAliases.Contains(Normalize(actualName)))
                {
                    return actualName;
                }
            }

            return null;
        }

        private static List<string> GetBlendShapeNames(Mesh mesh)
        {
            var names = new List<string>();
            if (mesh == null)
            {
                return names;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int index = 0; index < mesh.blendShapeCount; index++)
            {
                string shapeName = mesh.GetBlendShapeName(index);
                if (!string.IsNullOrWhiteSpace(shapeName) && seen.Add(shapeName))
                {
                    names.Add(shapeName);
                }
            }

            return names;
        }

        private static List<BlendshapeShapeMatch> FindMatchingShapes(
            Mesh sourceMesh,
            Mesh localMesh)
        {
            List<string> sourceNames = GetBlendShapeNames(sourceMesh);
            List<string> localNames = GetBlendShapeNames(localMesh);
            var remainingSource = new HashSet<string>(sourceNames, StringComparer.Ordinal);
            var remainingLocal = new HashSet<string>(localNames, StringComparer.Ordinal);
            var matches = new List<BlendshapeShapeMatch>();

            // Prefer exact names. This is the safest and most common case.
            foreach (string localName in localNames)
            {
                if (remainingSource.Remove(localName))
                {
                    remainingLocal.Remove(localName);
                    matches.Add(new BlendshapeShapeMatch(localName, localName));
                }
            }

            // Preserve the previous breast/waist aliases and accept harmless case or
            // punctuation differences only when the match is unique on both meshes.
            Dictionary<string, string> sourceByKey = sourceNames
                .Where(remainingSource.Contains)
                .GroupBy(GetMatchKey, StringComparer.Ordinal)
                .Where(group => !string.IsNullOrEmpty(group.Key) && group.Count() == 1)
                .ToDictionary(group => group.Key, group => group.Single(), StringComparer.Ordinal);

            Dictionary<string, List<string>> localByKey = localNames
                .Where(remainingLocal.Contains)
                .GroupBy(GetMatchKey, StringComparer.Ordinal)
                .Where(group => !string.IsNullOrEmpty(group.Key))
                .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);

            foreach (string localName in localNames.Where(remainingLocal.Contains))
            {
                string key = GetMatchKey(localName);
                if (string.IsNullOrEmpty(key) ||
                    !sourceByKey.TryGetValue(key, out string sourceName) ||
                    !localByKey.TryGetValue(key, out List<string> localCandidates) ||
                    localCandidates.Count != 1)
                {
                    continue;
                }

                matches.Add(new BlendshapeShapeMatch(sourceName, localName));
            }

            return matches;
        }

        private static bool IsBigShapeName(string shapeName)
        {
            if (string.IsNullOrWhiteSpace(shapeName))
            {
                return false;
            }

            string normalized = Normalize(shapeName);
            return BigShapeAliases.Any(alias => Normalize(alias) == normalized);
        }

        private static string GetMatchKey(string shapeName)
        {
            if (string.IsNullOrWhiteSpace(shapeName))
            {
                return null;
            }

            if (IsBigShapeName(shapeName))
            {
                return "for-komado-breasts-big";
            }

            if (IsSmallShapeName(shapeName))
            {
                return "for-komado-breasts-small";
            }

            if (IsWaistSlimShapeName(shapeName))
            {
                return "for-komado-waist-slim";
            }

            return Normalize(shapeName);
        }

        private static bool IsSmallShapeName(string shapeName)
        {
            if (string.IsNullOrWhiteSpace(shapeName))
            {
                return false;
            }

            string normalized = Normalize(shapeName);
            return SmallShapeAliases.Any(alias => Normalize(alias) == normalized);
        }

        private static bool IsWaistSlimShapeName(string shapeName)
        {
            if (string.IsNullOrWhiteSpace(shapeName))
            {
                return false;
            }

            string normalized = Normalize(shapeName);
            return WaistSlimShapeAliases.Any(alias => Normalize(alias) == normalized);
        }

        private static BlendshapeBinding CreateBinding(
            SkinnedMeshRenderer bodyRenderer,
            string sourceShape,
            string localShape)
        {
            // The GameObject constructor was added in newer Modular Avatar versions.
            // Construct then Set so the declared MA 1.12+ compatibility is preserved.
            var referenceMesh = new AvatarObjectReference();
            referenceMesh.Set(bodyRenderer.gameObject);

            return new BlendshapeBinding
            {
                ReferenceMesh = referenceMesh,
                Blendshape = sourceShape,
                LocalBlendshape = localShape
            };
        }

        private static bool HasCorrectManagedBindings(
            ModularAvatarBlendshapeSync sync,
            IReadOnlyList<BlendshapeBinding> desiredBindings)
        {
            if (sync.Bindings == null)
            {
                return false;
            }

            List<BlendshapeBinding> managedBindings = sync.Bindings.ToList();

            if (managedBindings.Count != desiredBindings.Count)
            {
                return false;
            }

            return desiredBindings.All(desired => managedBindings.Any(binding => BindingMatches(
                sync,
                binding,
                desired)));
        }

        private static bool BindingMatches(
            ModularAvatarBlendshapeSync sync,
            BlendshapeBinding binding,
            BlendshapeBinding desired)
        {
            var target = desired.ReferenceMesh?.Get(sync);
            return target != null && binding.ReferenceMesh?.Get(sync) == target &&
                   string.Equals(binding.Blendshape, desired.Blendshape, StringComparison.Ordinal) &&
                   string.Equals(binding.LocalBlendshape, desired.LocalBlendshape, StringComparison.Ordinal);
        }

        private static void SetBindings(
            ModularAvatarBlendshapeSync sync,
            List<BlendshapeBinding> bindings)
        {
            Undo.RecordObject(sync, "Repair MA Blendshape Sync");
            sync.Bindings = bindings;
            EditorUtility.SetDirty(sync);
            PrefabUtility.RecordPrefabInstancePropertyModifications(sync);

            try
            {
                RebindMethod?.Invoke(sync, null);
            }
            catch (TargetInvocationException exception)
            {
                Debug.LogWarning($"MA Blendshape Syncの即時プレビュー更新に失敗しました: {exception.InnerException?.Message}");
            }
        }

        private static string Normalize(string value)
        {
            return new string(value
                .Where(char.IsLetterOrDigit)
                .Select(char.ToLowerInvariant)
                .ToArray());
        }
    }
}
