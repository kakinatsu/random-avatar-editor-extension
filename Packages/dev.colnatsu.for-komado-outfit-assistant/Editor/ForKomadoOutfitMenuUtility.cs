using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ForKomadoTools.AvatarScale;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ForKomadoTools.AvatarScale.Editor
{
    internal sealed class ForKomadoOutfitMenuResult
    {
        public ForKomadoOutfitMenuResult(
            GameObject menuRoot,
            int toggleCount,
            string iconFolder,
            bool iconsGenerated)
        {
            MenuRoot = menuRoot;
            ToggleCount = toggleCount;
            IconFolder = iconFolder;
            IconsGenerated = iconsGenerated;
        }

        public GameObject MenuRoot { get; }
        public int ToggleCount { get; }
        public string IconFolder { get; }
        public bool IconsGenerated { get; }
    }

    internal static class ForKomadoOutfitMenuUtility
    {
        internal const string MenuRootObjectName = "お着替えメニュー [for こまど自動生成]";
        private const string MenuLabel = "お着替え";
        private const string CreatorTypeName =
            "net.narazaka.avatarmenucreator.components.AvatarToggleMenuCreator";
        private const string CreatorAssemblyName = "AvatarMenuCreatorForMA.Components";
        private const string ToggleTypeName = "net.narazaka.avatarmenucreator.ToggleType";
        private const string ToggleTypeAssemblyName = "AvatarMenuCreatorForMA.Core";
        private const string GeneratedAssetRoot =
            "Assets/COLCOLCOLCOL/for こまど お着替えアシスト Generated/Icons";
        private const int IconSize = 256;
        private const int IconInnerOutlinePixels = 4;
        private const int IconOuterOutlinePixels = 9;
        private static readonly Color32 IconBackgroundColor = new(242, 236, 255, 255);
        private static readonly Color IconRenderBackgroundColor = new(242f / 255f, 236f / 255f, 1f, 0f);
        private static readonly Color32 IconInnerOutlineColor = new(74, 52, 86, 255);
        private static readonly Color32 IconOuterOutlineColor = new(255, 255, 255, 255);

        private sealed class IconAssetTransaction
        {
            private sealed class AssetBackup
            {
                public string AssetPath;
                public string AbsolutePath;
                public string AbsoluteMetaPath;
                public bool AssetExisted;
                public bool MetaExisted;
                public byte[] AssetBytes;
                public byte[] MetaBytes;
            }

            private readonly Dictionary<string, AssetBackup> _assetBackups =
                new(StringComparer.Ordinal);
            private readonly List<string> _createdFolders = new();
            private bool _committed;

            internal void CaptureBeforeWrite(string assetPath)
            {
                if (_committed || _assetBackups.ContainsKey(assetPath))
                {
                    return;
                }

                string absolutePath = Path.GetFullPath(assetPath);
                string absoluteMetaPath = absolutePath + ".meta";
                bool assetExisted = File.Exists(absolutePath);
                bool metaExisted = File.Exists(absoluteMetaPath);
                _assetBackups.Add(assetPath, new AssetBackup
                {
                    AssetPath = assetPath,
                    AbsolutePath = absolutePath,
                    AbsoluteMetaPath = absoluteMetaPath,
                    AssetExisted = assetExisted,
                    MetaExisted = metaExisted,
                    AssetBytes = assetExisted ? File.ReadAllBytes(absolutePath) : null,
                    MetaBytes = metaExisted ? File.ReadAllBytes(absoluteMetaPath) : null
                });
            }

            internal void RegisterCreatedFolder(string assetPath)
            {
                if (!_committed && !_createdFolders.Contains(assetPath))
                {
                    _createdFolders.Add(assetPath);
                }
            }

            internal void Commit()
            {
                _committed = true;
                _assetBackups.Clear();
                _createdFolders.Clear();
            }

            internal void Rollback()
            {
                if (_committed)
                {
                    return;
                }

                foreach (AssetBackup backup in _assetBackups.Values.Reverse())
                {
                    try
                    {
                        if (backup.AssetExisted)
                        {
                            File.WriteAllBytes(backup.AbsolutePath, backup.AssetBytes);
                            RestoreMetaFile(backup);
                            AssetDatabase.ImportAsset(
                                backup.AssetPath,
                                ImportAssetOptions.ForceSynchronousImport |
                                ImportAssetOptions.ForceUpdate);
                        }
                        else
                        {
                            if (!AssetDatabase.DeleteAsset(backup.AssetPath))
                            {
                                DeleteFileIfPresent(backup.AbsolutePath);
                                DeleteFileIfPresent(backup.AbsoluteMetaPath);
                            }
                        }
                    }
                    catch (Exception exception)
                    {
                        Debug.LogError(
                            $"生成アイコンを元に戻せませんでした: {backup.AssetPath}\n{exception}");
                    }
                }

                for (int index = _createdFolders.Count - 1; index >= 0; index--)
                {
                    string folder = _createdFolders[index];
                    try
                    {
                        if (AssetDatabase.IsValidFolder(folder))
                        {
                            AssetDatabase.DeleteAsset(folder);
                        }
                    }
                    catch (Exception exception)
                    {
                        Debug.LogError($"生成アイコン用フォルダーを元に戻せませんでした: {folder}\n{exception}");
                    }
                }

                try
                {
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                }
                catch (Exception exception)
                {
                    Debug.LogError($"生成アイコン復元後のAssetDatabase更新に失敗しました:\n{exception}");
                }

                _assetBackups.Clear();
                _createdFolders.Clear();
            }

            private static void RestoreMetaFile(AssetBackup backup)
            {
                if (backup.MetaExisted)
                {
                    File.WriteAllBytes(backup.AbsoluteMetaPath, backup.MetaBytes);
                }
                else
                {
                    DeleteFileIfPresent(backup.AbsoluteMetaPath);
                }
            }

            private static void DeleteFileIfPresent(string path)
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }

        internal static bool IsAvatarMenuCreatorAvailable(out string errorMessage)
        {
            if (FindType(CreatorTypeName, CreatorAssemblyName) == null ||
                FindType(ToggleTypeName, ToggleTypeAssemblyName) == null)
            {
                errorMessage =
                    "AvatarMenuCreatorForMAが見つかりません。VCCから「AvatarMenuCreatorForMA」を導入してください。";
                return false;
            }

            errorMessage = null;
            return true;
        }

        internal static List<GameObject> FindMeshObjects(
            GameObject outfitRoot,
            bool requireToggleable = true)
        {
            if (outfitRoot == null)
            {
                return new List<GameObject>();
            }

            ForKomadoOutfitMenuMarker marker = FindGeneratedMarker(outfitRoot);
            Transform generatedRoot = marker != null ? marker.transform : null;

            return outfitRoot
                .GetComponentsInChildren<Renderer>(true)
                .Where(renderer => renderer != null && HasUsableMesh(renderer))
                .Where(renderer => !IsEditorOnly(renderer.transform))
                .Where(renderer => !requireToggleable ||
                                   (renderer.enabled &&
                                    !HasInactiveAncestor(renderer.transform, outfitRoot.transform)))
                .Where(renderer => generatedRoot == null || !renderer.transform.IsChildOf(generatedRoot))
                .Select(renderer => renderer.gameObject)
                .Distinct()
                .OrderBy(gameObject => AnimationUtility.CalculateTransformPath(
                    gameObject.transform,
                    outfitRoot.transform), StringComparer.Ordinal)
                .ToList();
        }

        internal static ForKomadoOutfitMenuMarker FindGeneratedMarker(GameObject outfitRoot)
        {
            if (outfitRoot == null)
            {
                return null;
            }

            return outfitRoot
                .GetComponentsInChildren<ForKomadoOutfitMenuMarker>(true)
                .FirstOrDefault(marker =>
                    marker != null &&
                    (marker.OutfitRoot == outfitRoot || marker.transform.parent == outfitRoot.transform));
        }

        internal static ForKomadoOutfitMenuResult CreateOrUpdate(
            GameObject avatarRoot,
            GameObject outfitRoot,
            IReadOnlyList<GameObject> selectedTargets,
            bool generateIcons)
        {
            ValidateTargets(avatarRoot, outfitRoot, selectedTargets);
            if (!IsAvatarMenuCreatorAvailable(out string packageError))
            {
                throw new InvalidOperationException(packageError);
            }

            Type creatorType = FindType(CreatorTypeName, CreatorAssemblyName);
            Type toggleType = FindType(ToggleTypeName, ToggleTypeAssemblyName);
            ForKomadoOutfitMenuMarker existingMarker = FindGeneratedMarker(outfitRoot);
            Dictionary<GameObject, Component> existingCreators = BuildExistingCreatorMap(
                avatarRoot,
                existingMarker,
                creatorType);
            Dictionary<string, Texture2D> existingSubmenuIcons =
                BuildExistingSubmenuIconMap(existingMarker);
            string iconFolder = generateIcons
                ? BuildIconFolder(avatarRoot, outfitRoot)
                : existingMarker != null ? existingMarker.IconAssetFolder : null;

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Create ForKomado Outfit Menu");
            var iconTransaction = new IconAssetTransaction();
            try
            {
                List<GameObject> meshObjects = FindMeshObjects(
                    outfitRoot,
                    requireToggleable: false);
                Texture2D parentIcon = null;
                if (generateIcons)
                {
                    EnsureAssetFolder(iconFolder, iconTransaction);
                    string parentIconPath = $"{iconFolder}/00_Outfit.png";
                    parentIcon = GetOrCreateIcon(
                        outfitRoot,
                        meshObjects,
                        parentIconPath,
                        regenerate: true,
                        includeDisabledRenderers: true,
                        transaction: iconTransaction);
                }
                else
                {
                    existingSubmenuIcons.TryGetValue(MenuLabel, out parentIcon);
                }

                var menuRoot = new GameObject(MenuRootObjectName + " [更新中]");
                Undo.RegisterCreatedObjectUndo(menuRoot, "Create ForKomado Outfit Menu");
                Undo.SetTransformParent(menuRoot.transform, outfitRoot.transform, "Parent ForKomado Outfit Menu");
                menuRoot.transform.localPosition = Vector3.zero;
                menuRoot.transform.localRotation = Quaternion.identity;
                menuRoot.transform.localScale = Vector3.one;

                ModularAvatarMenuItem menuItem = Undo.AddComponent<ModularAvatarMenuItem>(menuRoot);
                ConfigureSubmenuMenuItem(menuItem, MenuLabel, parentIcon);

                Undo.AddComponent<ModularAvatarMenuInstaller>(menuRoot);
                ForKomadoOutfitMenuMarker marker = Undo.AddComponent<ForKomadoOutfitMenuMarker>(menuRoot);
                marker.OutfitRoot = outfitRoot;
                marker.AvatarRoot = avatarRoot;
                marker.IconAssetFolder = iconFolder;
                marker.GeneratedTargets.Clear();
                marker.GeneratedCreators.Clear();

                int pageCount = Mathf.CeilToInt(selectedTargets.Count / 8f);
                var pageRoots = new List<Transform>();
                if (pageCount > 1)
                {
                    for (int pageIndex = 0; pageIndex < pageCount; pageIndex++)
                    {
                        var pageObject = new GameObject($"{pageIndex + 1}ページ");
                        Undo.RegisterCreatedObjectUndo(pageObject, "Create ForKomado Outfit Menu Page");
                        Undo.SetTransformParent(
                            pageObject.transform,
                            menuRoot.transform,
                            "Parent ForKomado Outfit Menu Page");
                        pageObject.transform.localPosition = Vector3.zero;
                        pageObject.transform.localRotation = Quaternion.identity;
                        pageObject.transform.localScale = Vector3.one;

                        ModularAvatarMenuItem pageItem = Undo.AddComponent<ModularAvatarMenuItem>(pageObject);
                        Texture2D pageIcon = parentIcon;
                        if (!generateIcons &&
                            existingSubmenuIcons.TryGetValue(pageObject.name, out Texture2D existingPageIcon))
                        {
                            pageIcon = existingPageIcon;
                        }

                        ConfigureSubmenuMenuItem(pageItem, pageObject.name, pageIcon);
                        pageRoots.Add(pageObject.transform);
                    }
                }

                for (int targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
                {
                    GameObject target = selectedTargets[targetIndex];
                    string targetPath = AnimationUtility.CalculateTransformPath(
                        target.transform,
                        avatarRoot.transform);
                    string stableId = StableHash(targetPath);
                    Texture2D icon = null;
                    if (generateIcons)
                    {
                        string iconPath = $"{iconFolder}/{SanitizeFileName(target.name)}_{stableId}.png";
                        icon = GetOrCreateIcon(
                            outfitRoot,
                            new[] { target },
                            iconPath,
                            regenerate: true,
                            includeDisabledRenderers: false,
                            transaction: iconTransaction);
                    }

                    var toggleObject = new GameObject(target.name);
                    Undo.RegisterCreatedObjectUndo(toggleObject, "Create ForKomado Outfit Toggle");
                    Undo.SetTransformParent(
                        toggleObject.transform,
                        pageCount > 1 ? pageRoots[targetIndex / 8] : menuRoot.transform,
                        "Parent ForKomado Outfit Toggle");
                    toggleObject.transform.localPosition = Vector3.zero;
                    toggleObject.transform.localRotation = Quaternion.identity;
                    toggleObject.transform.localScale = Vector3.one;

                    Component creator = Undo.AddComponent(toggleObject, creatorType);
                    bool preserveExistingSettings = existingCreators.TryGetValue(
                        target,
                        out Component existingCreator);
                    if (preserveExistingSettings)
                    {
                        EditorUtility.CopySerialized(existingCreator, creator);
                    }

                    string previousTargetPath = null;
                    if (preserveExistingSettings)
                    {
                        TryGetToggleTargetPath(existingCreator, out previousTargetPath);
                    }

                    ConfigureToggleCreator(
                        creator,
                        toggleType,
                        targetPath,
                        target.activeInHierarchy,
                        icon,
                        $"COLCOL_KOA_{stableId}",
                        preserveExistingSettings,
                        generateIcons,
                        previousTargetPath);
                    marker.GeneratedTargets.Add(target);
                    marker.GeneratedCreators.Add(toggleObject);
                }

                EditorUtility.SetDirty(marker);
                PrefabUtility.RecordPrefabInstancePropertyModifications(marker);

                if (existingMarker != null)
                {
                    Undo.DestroyObjectImmediate(existingMarker.gameObject);
                }

                Undo.RecordObject(menuRoot, "Finalize ForKomado Outfit Menu");
                menuRoot.name = MenuRootObjectName;
                EditorUtility.SetDirty(menuRoot);
                PrefabUtility.RecordPrefabInstancePropertyModifications(menuRoot);
                AssetDatabase.SaveAssets();
                Undo.CollapseUndoOperations(undoGroup);

                Selection.activeGameObject = menuRoot;
                EditorGUIUtility.PingObject(menuRoot);
                iconTransaction.Commit();
                return new ForKomadoOutfitMenuResult(
                    menuRoot,
                    selectedTargets.Count,
                    iconFolder,
                    generateIcons);
            }
            catch
            {
                try
                {
                    Undo.RevertAllDownToGroup(undoGroup);
                }
                catch (Exception exception)
                {
                    Debug.LogError($"お着替えメニューのScene変更を元に戻せませんでした:\n{exception}");
                }

                iconTransaction.Rollback();
                throw;
            }
        }

        internal static bool DeleteGeneratedMenu(GameObject outfitRoot, bool deleteIcons)
        {
            ForKomadoOutfitMenuMarker marker = FindGeneratedMarker(outfitRoot);
            if (marker == null)
            {
                return false;
            }

            string iconFolder = marker.IconAssetFolder;
            Undo.DestroyObjectImmediate(marker.gameObject);

            if (deleteIcons && IsSafeGeneratedIconFolder(iconFolder))
            {
                AssetDatabase.DeleteAsset(iconFolder);
                AssetDatabase.Refresh();
            }

            return true;
        }

        private static bool IsSafeGeneratedIconFolder(string assetPath)
        {
            if (string.IsNullOrWhiteSpace(assetPath) ||
                !AssetDatabase.IsValidFolder(assetPath))
            {
                return false;
            }

            try
            {
                string rootPath = Path.GetFullPath(GeneratedAssetRoot)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string candidatePath = Path.GetFullPath(assetPath)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string rootPrefix = rootPath + Path.DirectorySeparatorChar;

                // The generated root itself and similarly named sibling folders are
                // never valid deletion targets. Only a normalized child is accepted.
                return candidatePath.StartsWith(
                    rootPrefix,
                    StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void ValidateTargets(
            GameObject avatarRoot,
            GameObject outfitRoot,
            IReadOnlyList<GameObject> selectedTargets)
        {
            if (avatarRoot == null)
            {
                throw new InvalidOperationException("着せるアバターを設定してください。");
            }

            if (outfitRoot == null)
            {
                throw new InvalidOperationException("衣装ルートを設定してください。");
            }

            if (!IsEditableSceneObject(avatarRoot) || !IsEditableSceneObject(outfitRoot))
            {
                throw new InvalidOperationException(
                    "ProjectビューのPrefabアセットやPrefab Modeでは作成できません。" +
                    "通常のScene Hierarchyに配置したアバターと衣装を指定してください。");
            }

            if (outfitRoot == avatarRoot || !outfitRoot.transform.IsChildOf(avatarRoot.transform))
            {
                throw new InvalidOperationException(
                    "衣装ルートは着せるアバターの子階層から選んでください。");
            }

            if (selectedTargets == null || selectedTargets.Count == 0)
            {
                throw new InvalidOperationException(
                    "アニメーションを作るメッシュオブジェクトを1個以上選択してください。");
            }

            if (selectedTargets.Count > 64)
            {
                throw new InvalidOperationException(
                    "Expression Menuの階層制限に合わせ、1つの衣装メニューで選べる対象は64個までです。");
            }

            foreach (GameObject target in selectedTargets)
            {
                if (target == null ||
                    (target != outfitRoot && !target.transform.IsChildOf(outfitRoot.transform)) ||
                    !target.GetComponents<Renderer>().Any(renderer =>
                        renderer != null && renderer.enabled && HasUsableMesh(renderer)) ||
                    IsEditorOnly(target.transform) ||
                    HasInactiveAncestor(target.transform, outfitRoot.transform))
                {
                    throw new InvalidOperationException(
                        "選択対象に衣装ルート外、表示できるメッシュを持たないオブジェクト、" +
                        "非アクティブな親の子、またはEditorOnlyが含まれています。");
                }
            }
        }

        private static bool HasInactiveAncestor(Transform target, Transform boundaryRoot)
        {
            if (target == null || boundaryRoot == null)
            {
                return false;
            }

            Transform current = target.parent;
            while (current != null)
            {
                if (!current.gameObject.activeSelf)
                {
                    return true;
                }

                if (current == boundaryRoot)
                {
                    break;
                }

                current = current.parent;
            }

            return false;
        }

        private static bool IsEditorOnly(Transform target)
        {
            Transform current = target;
            while (current != null)
            {
                if (current.gameObject.CompareTag("EditorOnly"))
                {
                    return true;
                }

                current = current.parent;
            }

            return false;
        }

        private static bool IsEditableSceneObject(GameObject gameObject)
        {
            if (gameObject == null || EditorUtility.IsPersistent(gameObject) ||
                !gameObject.scene.IsValid() || !gameObject.scene.isLoaded)
            {
                return false;
            }

            PrefabStage prefabStage = PrefabStageUtility.GetCurrentPrefabStage();
            return prefabStage == null || gameObject.scene != prefabStage.scene;
        }

        private static bool HasUsableMesh(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer skinned)
            {
                return skinned.sharedMesh != null;
            }

            if (renderer is MeshRenderer meshRenderer)
            {
                MeshFilter filter = meshRenderer.GetComponent<MeshFilter>();
                return filter != null && filter.sharedMesh != null;
            }

            return false;
        }

        private static Dictionary<GameObject, Component> BuildExistingCreatorMap(
            GameObject avatarRoot,
            ForKomadoOutfitMenuMarker marker,
            Type creatorType)
        {
            var result = new Dictionary<GameObject, Component>();
            if (avatarRoot == null || marker == null || creatorType == null)
            {
                return result;
            }

            Component[] creators = marker.gameObject.GetComponentsInChildren(creatorType, true);
            var usedCreators = new HashSet<Component>();

            int directCount = Math.Min(
                marker.GeneratedTargets.Count,
                marker.GeneratedCreators.Count);
            for (int index = 0; index < directCount; index++)
            {
                GameObject target = marker.GeneratedTargets[index];
                GameObject creatorObject = marker.GeneratedCreators[index];
                Component creator = creatorObject != null
                    ? creatorObject.GetComponent(creatorType)
                    : null;
                if (target != null && creator != null && !result.ContainsKey(target))
                {
                    result[target] = creator;
                    usedCreators.Add(creator);
                }
            }

            foreach (Component creator in creators)
            {
                if (creator == null || usedCreators.Contains(creator) ||
                    !TryGetToggleTargetPath(creator, out string targetPath))
                {
                    continue;
                }

                Transform target = avatarRoot.transform.Find(targetPath);
                if (target == null || !marker.GeneratedTargets.Contains(target.gameObject) ||
                    result.ContainsKey(target.gameObject))
                {
                    continue;
                }

                result[target.gameObject] = creator;
                usedCreators.Add(creator);
            }

            int fallbackCount = Math.Min(marker.GeneratedTargets.Count, creators.Length);
            for (int index = 0; index < fallbackCount; index++)
            {
                GameObject target = marker.GeneratedTargets[index];
                if (target == null || result.ContainsKey(target))
                {
                    continue;
                }

                Component creator = creators.FirstOrDefault(candidate =>
                    candidate != null && !usedCreators.Contains(candidate));
                if (creator == null)
                {
                    break;
                }

                result[target] = creator;
                usedCreators.Add(creator);
            }

            return result;
        }

        private static Dictionary<string, Texture2D> BuildExistingSubmenuIconMap(
            ForKomadoOutfitMenuMarker marker)
        {
            var result = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
            if (marker == null)
            {
                return result;
            }

            foreach (ModularAvatarMenuItem menuItem in
                     marker.gameObject.GetComponentsInChildren<ModularAvatarMenuItem>(true))
            {
                if (menuItem == null)
                {
                    continue;
                }

                string label = !string.IsNullOrWhiteSpace(menuItem.label)
                    ? menuItem.label
                    : menuItem.gameObject.name;
                Texture2D icon = GetSubmenuIcon(menuItem);
                if (!string.IsNullOrWhiteSpace(label) && icon != null && !result.ContainsKey(label))
                {
                    result.Add(label, icon);
                }
            }

            return result;
        }

        private static Texture2D GetSubmenuIcon(ModularAvatarMenuItem menuItem)
        {
            Type menuItemType = menuItem.GetType();
            PropertyInfo portableControlProperty = menuItemType.GetProperty("PortableControl");
            object portableControl = portableControlProperty?.GetValue(menuItem);
            if (portableControl != null)
            {
                PropertyInfo iconProperty = portableControl.GetType().GetProperty("Icon");
                return iconProperty?.GetValue(portableControl) as Texture2D;
            }

            FieldInfo controlField = menuItemType.GetField("Control");
            object control = controlField?.GetValue(menuItem);
            FieldInfo iconField = control?.GetType().GetField("icon");
            return iconField?.GetValue(control) as Texture2D;
        }

        private static bool TryGetToggleTargetPath(Component creator, out string targetPath)
        {
            targetPath = null;
            FieldInfo avatarToggleMenuField = creator.GetType().GetField("AvatarToggleMenu");
            object avatarToggleMenu = avatarToggleMenuField?.GetValue(creator);
            FieldInfo toggleObjectsField = avatarToggleMenu?.GetType().GetField("ToggleObjects");
            object toggleObjects = toggleObjectsField?.GetValue(avatarToggleMenu);
            PropertyInfo keysProperty = toggleObjects?.GetType().GetProperty("Keys");
            if (keysProperty?.GetValue(toggleObjects) is not IEnumerable keys)
            {
                return false;
            }

            foreach (object key in keys)
            {
                if (key is string path && !string.IsNullOrWhiteSpace(path))
                {
                    targetPath = path;
                    return true;
                }
            }

            return false;
        }

        private static void ConfigureToggleCreator(
            Component creator,
            Type toggleType,
            string targetPath,
            bool defaultVisible,
            Texture2D icon,
            string parameterName,
            bool preserveExistingSettings,
            bool replaceIcon,
            string previousTargetPath)
        {
            Undo.RecordObject(creator, "Configure AvatarMenuCreator Toggle");

            FieldInfo avatarToggleMenuField = creator.GetType().GetField("AvatarToggleMenu");
            object avatarToggleMenu = avatarToggleMenuField?.GetValue(creator);
            if (avatarToggleMenu == null)
            {
                throw new MissingMemberException(
                    "AvatarMenuCreatorForMAのAvatarToggleMenu設定を取得できませんでした。");
            }

            if (!preserveExistingSettings)
            {
                SetPublicField(avatarToggleMenu, "ParameterName", parameterName);
                SetPublicField(avatarToggleMenu, "Saved", true);
                SetPublicField(avatarToggleMenu, "Synced", true);
                SetPublicField(avatarToggleMenu, "InternalParameter", false);
                SetPublicField(avatarToggleMenu, "TransitionSeconds", 0f);
                SetPublicField(avatarToggleMenu, "ToggleDefaultValue", defaultVisible);
                SetPublicField(avatarToggleMenu, "ToggleIcon", icon);
            }
            else if (replaceIcon)
            {
                SetPublicField(avatarToggleMenu, "ToggleIcon", icon);
            }

            FieldInfo toggleObjectsField = avatarToggleMenu.GetType().GetField("ToggleObjects");
            object toggleObjects = toggleObjectsField?.GetValue(avatarToggleMenu);
            if (toggleObjects == null)
            {
                throw new MissingMemberException(
                    "AvatarMenuCreatorForMAのToggleObjects設定を取得できませんでした。");
            }

            if (preserveExistingSettings &&
                !string.IsNullOrWhiteSpace(previousTargetPath) &&
                !string.Equals(previousTargetPath, targetPath, StringComparison.Ordinal))
            {
                MethodInfo replaceStoredChild = avatarToggleMenu.GetType().GetMethod(
                    "ReplaceStoredChild",
                    BindingFlags.Instance | BindingFlags.Public);
                if (replaceStoredChild == null)
                {
                    throw new MissingMemberException(
                        "AvatarMenuCreatorForMAの対象パス移行機能を取得できませんでした。");
                }

                replaceStoredChild.Invoke(
                    avatarToggleMenu,
                    new object[] { previousTargetPath, targetPath });
            }

            MethodInfo clearMethod = toggleObjects.GetType().GetMethod("Clear", Type.EmptyTypes);
            PropertyInfo itemProperty = toggleObjects.GetType().GetProperty("Item");
            if (clearMethod == null || itemProperty == null)
            {
                throw new MissingMemberException(
                    "AvatarMenuCreatorForMAのToggleObjects形式に対応できませんでした。");
            }

            clearMethod.Invoke(toggleObjects, null);
            object toggleOn = Enum.Parse(toggleType, "ON");
            itemProperty.SetValue(toggleObjects, toggleOn, new object[] { targetPath });

            EditorUtility.SetDirty(creator);
            PrefabUtility.RecordPrefabInstancePropertyModifications(creator);
        }

        private static void ConfigureSubmenuMenuItem(
            ModularAvatarMenuItem menuItem,
            string label,
            Texture2D icon)
        {
            Undo.RecordObject(menuItem, "Configure ForKomado Outfit Submenu");
            Type menuItemType = menuItem.GetType();
            PropertyInfo portableControlProperty = menuItemType.GetProperty("PortableControl");
            object portableControl = portableControlProperty?.GetValue(menuItem);

            if (portableControl != null)
            {
                PropertyInfo typeProperty = portableControl.GetType().GetProperty("Type");
                PropertyInfo iconProperty = portableControl.GetType().GetProperty("Icon");
                if (typeProperty == null || iconProperty == null)
                {
                    throw new MissingMemberException(
                        "Modular AvatarのPortable Menu APIを設定できませんでした。");
                }

                typeProperty.SetValue(
                    portableControl,
                    Enum.Parse(typeProperty.PropertyType, "SubMenu"));
                iconProperty.SetValue(portableControl, icon);
            }
            else
            {
                // MA 1.12 uses the VRCSDK-backed Control field directly. Keep this
                // reflection-only so MA 1.13+'s portable API remains the primary path.
                FieldInfo controlField = menuItemType.GetField("Control");
                if (controlField == null)
                {
                    throw new MissingMemberException(
                        "Modular AvatarのMenu Item APIを設定できませんでした。");
                }

                object control = System.Activator.CreateInstance(controlField.FieldType);
                FieldInfo controlTypeField = controlField.FieldType.GetField("type");
                FieldInfo controlIconField = controlField.FieldType.GetField("icon");
                FieldInfo controlNameField = controlField.FieldType.GetField("name");
                if (controlTypeField == null || controlIconField == null)
                {
                    throw new MissingMemberException(
                        "Modular Avatarの旧Menu Item APIを設定できませんでした。");
                }

                controlTypeField.SetValue(
                    control,
                    Enum.Parse(controlTypeField.FieldType, "SubMenu"));
                controlIconField.SetValue(control, icon);
                controlNameField?.SetValue(control, label);
                controlField.SetValue(menuItem, control);
            }

            menuItem.MenuSource = SubmenuSource.Children;
            menuItem.label = label;
            EditorUtility.SetDirty(menuItem);
            PrefabUtility.RecordPrefabInstancePropertyModifications(menuItem);
        }

        private static void SetPublicField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName);
            if (field == null)
            {
                throw new MissingMemberException(
                    $"AvatarMenuCreatorForMAの{fieldName}設定を取得できませんでした。");
            }

            field.SetValue(target, value);
        }

        private static Type FindType(string fullName, string assemblyName)
        {
            Type type = Type.GetType($"{fullName}, {assemblyName}", false);
            if (type != null)
            {
                return type;
            }

            return AppDomain.CurrentDomain
                .GetAssemblies()
                .FirstOrDefault(assembly =>
                    string.Equals(
                        assembly.GetName().Name,
                        assemblyName,
                        StringComparison.Ordinal))
                ?.GetType(fullName, false);
        }

        private static string BuildIconFolder(GameObject avatarRoot, GameObject outfitRoot)
        {
            string avatarPath = avatarRoot.scene.path + "/" +
                                avatarRoot.transform.GetSiblingIndex() + ":" + avatarRoot.name;
            string outfitPath = AnimationUtility.CalculateTransformPath(
                outfitRoot.transform,
                avatarRoot.transform);
            return $"{GeneratedAssetRoot}/" +
                   $"{SanitizeFileName(outfitRoot.name)}_{StableHash(avatarPath + "/" + outfitPath)}";
        }

        private static Texture2D GetOrCreateIcon(
            GameObject outfitRoot,
            IReadOnlyCollection<GameObject> visibleObjects,
            string assetPath,
            bool regenerate,
            bool includeDisabledRenderers,
            IconAssetTransaction transaction)
        {
            Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            if (!regenerate && existing != null)
            {
                return existing;
            }

            transaction.CaptureBeforeWrite(assetPath);

            Texture2D rendered = null;
            try
            {
                rendered = RenderIcon(
                    outfitRoot,
                    visibleObjects,
                    includeDisabledRenderers);
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"衣装アイコンの3D描画に失敗したため簡易アイコンを使用します: {exception.Message}");
            }

            if (rendered == null)
            {
                rendered = CreateFallbackIcon();
            }

            EnhanceGeneratedIcon(rendered);

            try
            {
                byte[] png = rendered.EncodeToPNG();
                string absolutePath = Path.GetFullPath(assetPath);
                File.WriteAllBytes(absolutePath, png);
            }
            finally
            {
                Object.DestroyImmediate(rendered);
            }

            AssetDatabase.ImportAsset(
                assetPath,
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            if (AssetImporter.GetAtPath(assetPath) is TextureImporter importer)
            {
                importer.textureType = TextureImporterType.Default;
                importer.alphaIsTransparency = false;
                importer.mipmapEnabled = false;
                importer.sRGBTexture = true;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.maxTextureSize = IconSize;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.compressionQuality = 100;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static Texture2D RenderIcon(
            GameObject outfitRoot,
            IReadOnlyCollection<GameObject> visibleObjects,
            bool includeDisabledRenderers)
        {
            var preview = new PreviewRenderUtility();
            GameObject clone = null;
            try
            {
                clone = CreateRenderOnlyHierarchy(outfitRoot, out Dictionary<Transform, Transform> transformMap);
                var visibleSet = new HashSet<GameObject>(visibleObjects.Where(gameObject => gameObject != null));

                bool hasBounds = false;
                Bounds bounds = default;
                foreach (Renderer originalRenderer in outfitRoot.GetComponentsInChildren<Renderer>(true))
                {
                    if (originalRenderer == null ||
                        (!includeDisabledRenderers && !originalRenderer.enabled) ||
                        !visibleSet.Contains(originalRenderer.gameObject) ||
                        !HasUsableMesh(originalRenderer))
                    {
                        continue;
                    }

                    Renderer cloneRenderer = CreateRenderOnlyRenderer(originalRenderer, transformMap);
                    if (cloneRenderer == null)
                    {
                        continue;
                    }

                    Bounds rendererBounds = cloneRenderer.bounds;
                    if (!IsFinite(rendererBounds.center) || !IsFinite(rendererBounds.size))
                    {
                        continue;
                    }

                    if (!hasBounds)
                    {
                        bounds = rendererBounds;
                        hasBounds = true;
                    }
                    else
                    {
                        bounds.Encapsulate(rendererBounds);
                    }
                }

                if (!hasBounds)
                {
                    Object.DestroyImmediate(clone);
                    clone = null;
                    return null;
                }

                preview.AddSingleGO(clone);
                preview.camera.clearFlags = CameraClearFlags.SolidColor;
                preview.camera.backgroundColor = IconRenderBackgroundColor;
                preview.camera.orthographic = true;
                preview.camera.aspect = 1f;
                preview.camera.orthographicSize = Mathf.Max(
                    bounds.extents.y,
                    bounds.extents.x) * 1.14f;
                preview.camera.orthographicSize = Mathf.Max(preview.camera.orthographicSize, 0.03f);

                float distance = Mathf.Max(bounds.extents.magnitude * 4f, 1f);
                Vector3 direction = Quaternion.Euler(7f, -18f, 0f) * Vector3.back;
                preview.camera.transform.position = bounds.center + direction * distance;
                preview.camera.transform.LookAt(bounds.center);
                preview.camera.nearClipPlane = 0.01f;
                preview.camera.farClipPlane = distance * 3f + 10f;
                preview.ambientColor = new Color(0.78f, 0.78f, 0.82f);
                if (preview.lights.Length > 0)
                {
                    preview.lights[0].intensity = 1.55f;
                    preview.lights[0].transform.rotation = Quaternion.Euler(35f, 35f, 0f);
                }

                if (preview.lights.Length > 1)
                {
                    preview.lights[1].intensity = 1.1f;
                    preview.lights[1].transform.rotation = Quaternion.Euler(340f, 210f, 0f);
                }

                preview.BeginStaticPreview(new Rect(0f, 0f, IconSize, IconSize));
                preview.camera.Render();
                return preview.EndStaticPreview();
            }
            finally
            {
                preview.Cleanup();
                if (clone != null)
                {
                    Object.DestroyImmediate(clone);
                }
            }
        }

        private static GameObject CreateRenderOnlyHierarchy(
            GameObject outfitRoot,
            out Dictionary<Transform, Transform> transformMap)
        {
            transformMap = new Dictionary<Transform, Transform>();
            GameObject cloneRoot = null;

            foreach (Transform source in outfitRoot.GetComponentsInChildren<Transform>(true))
            {
                var cloneObject = new GameObject(source.name)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    layer = source.gameObject.layer
                };
                Transform clone = cloneObject.transform;
                transformMap[source] = clone;

                if (source == outfitRoot.transform)
                {
                    cloneRoot = cloneObject;
                    cloneObject.name = outfitRoot.name + " [Icon Preview]";
                    clone.position = source.position;
                    clone.rotation = source.rotation;
                    clone.localScale = source.lossyScale;
                    continue;
                }

                if (source.parent != null && transformMap.TryGetValue(source.parent, out Transform cloneParent))
                {
                    clone.SetParent(cloneParent, false);
                }

                clone.localPosition = source.localPosition;
                clone.localRotation = source.localRotation;
                clone.localScale = source.localScale;
            }

            return cloneRoot;
        }

        private static Renderer CreateRenderOnlyRenderer(
            Renderer source,
            IReadOnlyDictionary<Transform, Transform> transformMap)
        {
            if (!transformMap.TryGetValue(source.transform, out Transform targetTransform))
            {
                return null;
            }

            Renderer target;
            if (source is SkinnedMeshRenderer sourceSkinned)
            {
                var targetSkinned = targetTransform.gameObject.AddComponent<SkinnedMeshRenderer>();
                targetSkinned.sharedMesh = sourceSkinned.sharedMesh;
                targetSkinned.rootBone = MapPreviewTransform(sourceSkinned.rootBone, transformMap);
                targetSkinned.bones = sourceSkinned.bones
                    .Select(bone => MapPreviewTransform(bone, transformMap))
                    .ToArray();
                targetSkinned.localBounds = sourceSkinned.localBounds;
                targetSkinned.quality = sourceSkinned.quality;
                targetSkinned.updateWhenOffscreen = true;
                targetSkinned.skinnedMotionVectors = sourceSkinned.skinnedMotionVectors;
                targetSkinned.forceMatrixRecalculationPerRender = true;

                if (sourceSkinned.sharedMesh != null)
                {
                    for (int index = 0; index < sourceSkinned.sharedMesh.blendShapeCount; index++)
                    {
                        targetSkinned.SetBlendShapeWeight(index, sourceSkinned.GetBlendShapeWeight(index));
                    }
                }

                target = targetSkinned;
            }
            else if (source is MeshRenderer sourceMeshRenderer)
            {
                MeshFilter sourceFilter = sourceMeshRenderer.GetComponent<MeshFilter>();
                if (sourceFilter == null || sourceFilter.sharedMesh == null)
                {
                    return null;
                }

                MeshFilter targetFilter = targetTransform.gameObject.AddComponent<MeshFilter>();
                targetFilter.sharedMesh = sourceFilter.sharedMesh;
                target = targetTransform.gameObject.AddComponent<MeshRenderer>();
            }
            else
            {
                return null;
            }

            target.sharedMaterials = source.sharedMaterials;
            target.shadowCastingMode = source.shadowCastingMode;
            target.receiveShadows = source.receiveShadows;
            target.lightProbeUsage = source.lightProbeUsage;
            target.reflectionProbeUsage = source.reflectionProbeUsage;
            target.probeAnchor = MapPreviewTransform(source.probeAnchor, transformMap);
            target.motionVectorGenerationMode = source.motionVectorGenerationMode;
            target.allowOcclusionWhenDynamic = source.allowOcclusionWhenDynamic;
            target.enabled = true;

            var propertyBlock = new MaterialPropertyBlock();
            source.GetPropertyBlock(propertyBlock);
            target.SetPropertyBlock(propertyBlock);
            return target;
        }

        private static Transform MapPreviewTransform(
            Transform source,
            IReadOnlyDictionary<Transform, Transform> transformMap)
        {
            return source != null && transformMap.TryGetValue(source, out Transform mapped)
                ? mapped
                : source;
        }

        private static Texture2D CreateFallbackIcon()
        {
            var texture = new Texture2D(IconSize, IconSize, TextureFormat.RGB24, false, false);
            var pixels = new Color32[IconSize * IconSize];
            Color32 shirtDark = new(222, 77, 145, 255);
            Color32 shirtLight = new(255, 154, 200, 255);

            for (int y = 0; y < IconSize; y++)
            {
                for (int x = 0; x < IconSize; x++)
                {
                    float normalizedX = (x + 0.5f) / IconSize;
                    float normalizedY = (y + 0.5f) / IconSize;
                    float centerDistance = Mathf.Abs(normalizedX - 0.5f);

                    bool torso = centerDistance <= 0.19f &&
                                 normalizedY >= 0.19f &&
                                 normalizedY <= 0.71f;
                    bool sleeves = centerDistance <= 0.35f &&
                                   normalizedY >= 0.52f + Mathf.Max(0f, centerDistance - 0.19f) * 0.55f &&
                                   normalizedY <= 0.71f;
                    float neckX = (normalizedX - 0.5f) / 0.085f;
                    float neckY = (normalizedY - 0.705f) / 0.065f;
                    bool neckOpening = neckX * neckX + neckY * neckY <= 1f &&
                                       normalizedY >= 0.66f;
                    bool shirt = (torso || sleeves) && !neckOpening;

                    pixels[y * IconSize + x] = shirt
                        ? Color32.Lerp(shirtDark, shirtLight, Mathf.Clamp01(normalizedY))
                        : IconBackgroundColor;
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }

        private static void EnhanceGeneratedIcon(Texture2D texture)
        {
            if (texture == null || !texture.isReadable)
            {
                return;
            }

            int width = texture.width;
            int height = texture.height;
            Color32[] source = texture.GetPixels32();
            Color32[] output = (Color32[])source.Clone();
            var foreground = new bool[source.Length];
            var distance = new int[source.Length];
            int unreachable = width + height + 1;
            Color32 sampledBackground = SampleIconBackground(source, width, height);
            bool hasTransparentBackground = HasTransparentIconBackground(source, width, height);

            for (int index = 0; index < source.Length; index++)
            {
                Color32 color = source[index];
                bool isForeground = hasTransparentBackground
                    ? color.a > 8
                    : color.a > 8 && ColorDistanceSquared(color, sampledBackground) > 100;
                foreground[index] = isForeground;
                distance[index] = isForeground ? 0 : unreachable;

                output[index] = isForeground
                    ? new Color32(
                        BrightenIconChannel(color.r),
                        BrightenIconChannel(color.g),
                        BrightenIconChannel(color.b),
                        255)
                    : IconBackgroundColor;
            }

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int index = y * width + x;
                    if (distance[index] == 0)
                    {
                        continue;
                    }

                    int nearest = distance[index];
                    if (x > 0) nearest = Mathf.Min(nearest, distance[index - 1] + 1);
                    if (y > 0) nearest = Mathf.Min(nearest, distance[index - width] + 1);
                    if (x > 0 && y > 0) nearest = Mathf.Min(nearest, distance[index - width - 1] + 1);
                    if (x + 1 < width && y > 0) nearest = Mathf.Min(nearest, distance[index - width + 1] + 1);
                    distance[index] = nearest;
                }
            }

            for (int y = height - 1; y >= 0; y--)
            {
                for (int x = width - 1; x >= 0; x--)
                {
                    int index = y * width + x;
                    if (distance[index] == 0)
                    {
                        continue;
                    }

                    int nearest = distance[index];
                    if (x + 1 < width) nearest = Mathf.Min(nearest, distance[index + 1] + 1);
                    if (y + 1 < height) nearest = Mathf.Min(nearest, distance[index + width] + 1);
                    if (x + 1 < width && y + 1 < height) nearest = Mathf.Min(nearest, distance[index + width + 1] + 1);
                    if (x > 0 && y + 1 < height) nearest = Mathf.Min(nearest, distance[index + width - 1] + 1);
                    distance[index] = nearest;
                }
            }

            for (int index = 0; index < output.Length; index++)
            {
                if (foreground[index])
                {
                    continue;
                }

                if (distance[index] <= IconInnerOutlinePixels)
                {
                    output[index] = IconInnerOutlineColor;
                }
                else if (distance[index] <= IconOuterOutlinePixels)
                {
                    output[index] = IconOuterOutlineColor;
                }
            }

            texture.SetPixels32(output);
            texture.Apply(false, false);
        }

        private static byte BrightenIconChannel(byte value)
        {
            return (byte)Mathf.Clamp(Mathf.RoundToInt(value * 1.12f + 10f), 0, 255);
        }

        private static int ColorDistanceSquared(Color32 left, Color32 right)
        {
            int red = left.r - right.r;
            int green = left.g - right.g;
            int blue = left.b - right.b;
            return red * red + green * green + blue * blue;
        }

        private static Color32 SampleIconBackground(Color32[] pixels, int width, int height)
        {
            int topRight = width - 1;
            int bottomLeft = (height - 1) * width;
            int bottomRight = pixels.Length - 1;
            return new Color32(
                (byte)((pixels[0].r + pixels[topRight].r + pixels[bottomLeft].r + pixels[bottomRight].r) / 4),
                (byte)((pixels[0].g + pixels[topRight].g + pixels[bottomLeft].g + pixels[bottomRight].g) / 4),
                (byte)((pixels[0].b + pixels[topRight].b + pixels[bottomLeft].b + pixels[bottomRight].b) / 4),
                255);
        }

        private static bool HasTransparentIconBackground(Color32[] pixels, int width, int height)
        {
            int topRight = width - 1;
            int bottomLeft = (height - 1) * width;
            int bottomRight = pixels.Length - 1;
            return pixels[0].a <= 8 &&
                   pixels[topRight].a <= 8 &&
                   pixels[bottomLeft].a <= 8 &&
                   pixels[bottomRight].a <= 8;
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        }

        private static void EnsureAssetFolder(string folder, IconAssetTransaction transaction)
        {
            string current = "Assets";
            foreach (string segment in folder.Split('/').Skip(1))
            {
                string next = current + "/" + segment;
                if (!AssetDatabase.IsValidFolder(next))
                {
                    string guid = AssetDatabase.CreateFolder(current, segment);
                    if (string.IsNullOrWhiteSpace(guid))
                    {
                        throw new IOException($"生成アイコン用フォルダーを作成できませんでした: {next}");
                    }

                    transaction.RegisterCreatedFolder(next);
                }

                current = next;
            }
        }

        private static string SanitizeFileName(string value)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            string sanitized = new(value
                .Where(character => !invalid.Contains(character) && character != '/' && character != '\\')
                .Take(48)
                .ToArray());
            return string.IsNullOrWhiteSpace(sanitized) ? "Mesh" : sanitized.Trim();
        }

        private static string StableHash(string value)
        {
            unchecked
            {
                uint hash = 2166136261;
                foreach (char character in value ?? string.Empty)
                {
                    hash ^= character;
                    hash *= 16777619;
                }

                return hash.ToString("x8");
            }
        }
    }
}
