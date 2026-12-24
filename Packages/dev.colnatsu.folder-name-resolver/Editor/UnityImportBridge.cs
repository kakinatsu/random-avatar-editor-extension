using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace FolderNameResolver
{
    // All knowledge of Unity's private API is isolated here: the import window's type, its item array
    // and tree cache, and the item fields. Drawing and importing are left entirely to Unity.
    // Support is decided by whether these members exist, not by the editor version.
    internal sealed class UnityImportBridge
    {
        internal const string TestedVersion = "2022.3.22f1";
        internal static bool IsTestedVersion => Application.unityVersion == TestedVersion;
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly MethodInfo Copy = typeof(object).GetMethod("MemberwiseClone", Flags);
        public readonly Type WindowType;
        private readonly Type itemType;
        private readonly FieldInfo items;
        private readonly FieldInfo packageName;
        private readonly FieldInfo tree;
        private readonly FieldInfo treeState;
        private readonly Dictionary<string, FieldInfo> itemFields = new Dictionary<string, FieldInfo>();

        public UnityImportBridge()
        {
            // Unity has moved this window between assemblies, so look it up by name in all of them.
            WindowType = TypeCache.GetTypesDerivedFrom<EditorWindow>().FirstOrDefault(x => x.FullName == "UnityEditor.PackageImport") ??
                throw new TypeLoadException("UnityEditor.PackageImport");
            items = RequireField(WindowType, "m_ImportPackageItems", null);
            if (!items.FieldType.IsArray || !items.FieldType.GetElementType().IsClass) throw new NotSupportedException("m_ImportPackageItems");
            itemType = items.FieldType.GetElementType();
            packageName = RequireField(WindowType, "m_PackageName", typeof(string));
            tree = RequireField(WindowType, "m_Tree", null);
            treeState = RequireField(WindowType, "m_TreeViewState", null);
            foreach (string name in new[] { "existingAssetPath", "exportedAssetPath", "destinationAssetPath", "guid" })
                itemFields.Add(name, RequireField(itemType, name, typeof(string)));
            foreach (string name in new[] { "isFolder", "exists", "assetChanged", "pathConflict", "projectAsset" })
                itemFields.Add(name, RequireField(itemType, name, typeof(bool)));
            itemFields.Add("enabledStatus", RequireField(itemType, "enabledStatus", typeof(int)));
        }

        private static FieldInfo RequireField(Type type, string name, Type fieldType)
        {
            FieldInfo field = type.GetField(name, Flags) ?? throw new MissingFieldException(type.FullName, name);
            if (fieldType != null && field.FieldType != fieldType) throw new NotSupportedException(type.FullName + "." + name);
            return field;
        }

        public EditorWindow FindWindow() => Resources.FindObjectsOfTypeAll(WindowType).OfType<EditorWindow>()
            .FirstOrDefault(x => x && GetItems(x) != null);
        public Array GetItems(EditorWindow window) => (Array)items.GetValue(window);
        public string PackageName(EditorWindow window) => (string)packageName.GetValue(window);
        public T Read<T>(object item, string field) => (T)itemFields[field].GetValue(item);
        public void Write(object item, string field, object value) => itemFields[field].SetValue(item, value);
        public object Clone(object item) => Copy.Invoke(item, null);
        public Array MakeArray(IList<object> source)
        {
            Array result = Array.CreateInstance(itemType, source.Count);
            for (int i = 0; i < source.Count; i++) result.SetValue(source[i], i);
            return result;
        }
        public void SetItems(EditorWindow window, Array value)
        {
            items.SetValue(window, value);
            // Unity rebuilds the tree on the next OnGUI. Its state is keyed by path hashes, so discard that too.
            tree.SetValue(window, null);
            treeState.SetValue(window, null);
            window.Repaint();
        }

        public bool IsSettingsOnly(Array source) => source.Length > 0 && source.Cast<object>()
            .All(x => (Read<string>(x, "destinationAssetPath") ?? "").StartsWith("ProjectSettings/", StringComparison.Ordinal));
        // Unity shows "Nothing to import!" instead of the tree when this is false.
        public bool HasContent(Array source) => source.Cast<object>().Any(x => !Read<bool>(x, "isFolder") && Read<bool>(x, "assetChanged"));
    }
}
