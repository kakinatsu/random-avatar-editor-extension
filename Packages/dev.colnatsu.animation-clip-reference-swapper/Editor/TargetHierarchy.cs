using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Kakinatsu.UnityTools.AnimationClipReferenceSwapper
{
    internal sealed class TargetHierarchy : IDisposable
    {
        public readonly GameObject Input;
        public GameObject Root { get; private set; }
        public string Fingerprint { get; private set; }
        public readonly Dictionary<string, List<GameObject>> Objects = new Dictionary<string, List<GameObject>>(StringComparer.Ordinal);
        private readonly HashSet<string> unrepresentable = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> animatable = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private bool loaded;
        public TargetHierarchy(GameObject input)
        {
            if (!input) throw new ArgumentException("移植先ルートを指定してください。");
            Input = input;
            try
            {
                if (EditorUtility.IsPersistent(input))
                {
                    if (!PrefabUtility.IsPartOfPrefabAsset(input)) throw new ArgumentException("Project の対象は Prefab を指定してください。");
                    string path = AssetDatabase.GetAssetPath(input);
                    if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != input) throw new ArgumentException("Prefab アセットのルートを指定してください。");
                    Root = PrefabUtility.LoadPrefabContents(path);
                    loaded = true;
                }
                else Root = input;
                Index(Root.transform, "", false);
                Fingerprint = Capture();
            }
            catch { Dispose(); throw; }
        }
        private void Index(Transform transform, string path, bool invalid)
        {
            if (!Objects.TryGetValue(path, out var matches)) Objects.Add(path, matches = new List<GameObject>());
            matches.Add(transform.gameObject);
            if (invalid) unrepresentable.Add(path);
            foreach (Transform child in transform)
                Index(child, ClipSnapshot.Join(path, child.name), invalid || child.name.Contains('/') || child.name.Length == 0);
        }
        public string NodeStatus(string path)
        {
            if (!Root) return "移植先ルートが失効";
            string current = "";
            string[] parts = path.Length == 0 ? Array.Empty<string>() : path.Split('/');
            for (int i = 0; i <= parts.Length; i++)
            {
                if (i > 0) current = ClipSnapshot.Join(current, parts[i - 1]);
                if (!Objects.TryGetValue(current, out var matches) || matches.Count == 0 || !matches[0])
                    return i == parts.Length ? "オブジェクトなし" : "親が未解決: " + Display(current);
                if (matches.Count != 1 || unrepresentable.Contains(current)) return "曖昧・パスで表現できない: " + Display(current);
            }
            return "存在する";
        }
        public bool Selectable(string path) => NodeStatus(path) == "存在する";
        public string Check(EditorCurveBinding binding)
        {
            string status = NodeStatus(binding.path);
            if (status != "存在する") return status;
            var go = Objects[binding.path][0];
            if (binding.type != typeof(GameObject))
            {
                if (binding.type == null || !typeof(Component).IsAssignableFrom(binding.type)) return "検証不能: コンポーネント型";
                var components = go.GetComponents(binding.type);
                if (components.Length == 0) return "コンポーネントなし: " + binding.type.Name;
                if (components.Length > 1) return "曖昧: 同じ型のコンポーネントが複数";
            }
            // GetAnimatableBindings can expose quaternion channels while an existing clip
            // uses one of Unity's Euler interpolation bindings. Keep that representation.
            if (RotationMode(binding) != null)
                return !binding.isPPtrCurve && !binding.isDiscreteCurve ? "存在する" : "検証不能: 回転カーブの種別";
            if (binding.type == typeof(SkinnedMeshRenderer) && binding.propertyName.StartsWith("blendShape.", StringComparison.Ordinal))
            {
                if (binding.isPPtrCurve || binding.isDiscreteCurve) return "検証不能: シェイプカーブの種別";
                var mesh = go.GetComponent<SkinnedMeshRenderer>().sharedMesh;
                if (!mesh) return "Mesh なし";
                string name = binding.propertyName.Substring("blendShape.".Length);
                int count = Enumerable.Range(0, mesh.blendShapeCount).Count(i => mesh.GetBlendShapeName(i) == name);
                return count == 1 ? "存在する" : count == 0 ? "シェイプなし: " + name : "曖昧: 同名シェイプ";
            }
            if (!animatable.TryGetValue(binding.path, out var properties))
            {
                properties = new HashSet<string>(AnimationUtility.GetAnimatableBindings(go, Root).Select(AvailabilityKey), StringComparer.Ordinal);
                animatable.Add(binding.path, properties);
            }
            return properties.Contains(AvailabilityKey(binding)) ? "存在する" : "プロパティなし / 検証不能: " + binding.propertyName;
        }
        private static string AvailabilityKey(EditorCurveBinding binding) => ClipSnapshot.Key(binding) + "\0" + binding.isPPtrCurve;
        internal static string RotationMode(EditorCurveBinding binding)
        {
            if (binding.type != typeof(Transform) && binding.type != typeof(RectTransform)) return null;
            string property = binding.propertyName;
            if (string.IsNullOrEmpty(property) || property.Length < 3 || property[property.Length - 2] != '.') return null;
            char axis = property[property.Length - 1];
            string prefix = property.Substring(0, property.Length - 2);
            if (prefix == "m_LocalRotation") return axis == 'x' || axis == 'y' || axis == 'z' || axis == 'w' ? prefix : null;
            return (prefix == "localEulerAngles" || prefix == "localEulerAnglesRaw" || prefix == "localEulerAnglesBaked") &&
                (axis == 'x' || axis == 'y' || axis == 'z') ? prefix : null;
        }
        public string[] Shapes(string path)
        {
            if (!Selectable(path)) return Array.Empty<string>();
            var renderers = Objects[path][0].GetComponents<SkinnedMeshRenderer>();
            if (renderers.Length != 1 || !renderers[0].sharedMesh) return Array.Empty<string>();
            Mesh mesh = renderers[0].sharedMesh;
            return Enumerable.Range(0, mesh.blendShapeCount).Select(mesh.GetBlendShapeName).ToArray();
        }
        private string Capture()
        {
            var text = new StringBuilder();
            if (loaded) text.Append(AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(Input))).Append('\n');
            foreach (var pair in Objects.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                text.Append(pair.Key).Append('\0').Append(pair.Value.Count);
                foreach (var go in pair.Value)
                {
                    if (!loaded) text.Append('|').Append(go.GetInstanceID());
                    foreach (var component in go.GetComponents<Component>())
                        text.Append('|').Append(component ? component.GetType().AssemblyQualifiedName : "missing script");
                    foreach (var renderer in go.GetComponents<SkinnedMeshRenderer>())
                    {
                        var mesh = renderer.sharedMesh;
                        text.Append("mesh:").Append(mesh ? mesh.GetInstanceID() : 0);
                        if (!mesh) continue;
                        text.Append(':').Append(EditorUtility.GetDirtyCount(mesh));
                        for (int i = 0; i < mesh.blendShapeCount; i++) text.Append('\0').Append(mesh.GetBlendShapeName(i));
                    }
                }
                text.Append('\n');
            }
            return text.ToString();
        }
        public bool MatchesCurrent()
        {
            if (!Input) return false;
            // Prefab contents must be freshly loaded, since the project asset may have changed.
            using (var fresh = new TargetHierarchy(Input))
            {
                return Fingerprint == fresh.Fingerprint;
            }
        }
        public static string Display(string path) => path.Length == 0 ? "<ルート>" : path;
        public void Dispose()
        {
            if (loaded && Root) PrefabUtility.UnloadPrefabContents(Root);
            loaded = false;
            Root = null;
        }
    }
}
