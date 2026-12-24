using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Kakinatsu.UnityTools.AnimationClipReferenceSwapper
{
    internal enum MappingMode { Name, FullPath }
    internal sealed class PathMapping
    {
        public MappingMode Mode;
        public string Value;
        public bool Root;
    }
    internal sealed class CurveData
    {
        public EditorCurveBinding Binding;
        public AnimationCurve FloatCurve;
        public ObjectReferenceKeyframe[] ObjectKeys;
        public bool IsObject;
        public bool Protected => Binding.type == typeof(Animator) && Binding.path.Length == 0 && Binding.propertyName != "m_Enabled";
        public string Shape => Binding.type == typeof(SkinnedMeshRenderer) && Binding.propertyName.StartsWith("blendShape.", StringComparison.Ordinal)
            ? Binding.propertyName.Substring("blendShape.".Length) : null;
    }
    internal sealed class ClipSnapshot
    {
        public readonly AnimationClip Source;
        public readonly string Fingerprint;
        public readonly List<CurveData> Curves = new List<CurveData>();
        public readonly string[] Paths;
        public readonly AnimationClipSettings Settings;
        public readonly AnimationEvent[] Events;
        public ClipSnapshot(AnimationClip source)
        {
            if (!source) throw new ArgumentException("元 AnimationClip を指定してください。");
            Source = source;
            Fingerprint = Hash(source);
            Settings = AnimationUtility.GetAnimationClipSettings(source);
            Events = AnimationUtility.GetAnimationEvents(source);
            foreach (var binding in AnimationUtility.GetCurveBindings(source))
            {
                var curve = AnimationUtility.GetEditorCurve(source, binding);
                if (curve == null) throw new InvalidOperationException("数値カーブを読み込めません: " + binding.propertyName);
                Curves.Add(new CurveData { Binding = binding, FloatCurve = curve });
            }
            foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(source))
            {
                var keys = AnimationUtility.GetObjectReferenceCurve(source, binding);
                if (keys == null) throw new InvalidOperationException("参照カーブを読み込めません: " + binding.propertyName);
                Curves.Add(new CurveData { Binding = binding, IsObject = true, ObjectKeys = keys });
            }
            if (Curves.GroupBy(x => Key(x.Binding)).Any(x => x.Count() > 1))
                throw new InvalidOperationException("元 Clip に重複した Binding があります。");
            var paths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var curve in Curves.Where(x => !x.Protected))
            {
                string path = curve.Binding.path;
                paths.Add(path);
                while (path.Length > 0) { path = Parent(path); paths.Add(path); }
            }
            Paths = paths.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        }
        public static string Hash(UnityEngine.Object value)
        {
            using (var hash = SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(EditorJsonUtility.ToJson(value))));
        }
        public static string Key(EditorCurveBinding binding) => binding.path + "\0" + binding.type.AssemblyQualifiedName + "\0" + binding.propertyName;
        public static string ShapeKey(CurveData curve) => Key(curve.Binding);
        public static string Parent(string path) { int index = path.LastIndexOf('/'); return index < 0 ? "" : path.Substring(0, index); }
        public static string Name(string path) { int index = path.LastIndexOf('/'); return path.Substring(index + 1); }
        public static string Join(string parent, string name) => parent.Length == 0 ? name : parent + "/" + name;
    }
    internal sealed class PlannedCurve
    {
        public CurveData Source;
        public EditorCurveBinding Destination;
        public string OriginalStatus;
        public string Status;
        public bool Intentional;
        public bool Changed => Source.Binding.path != Destination.path || Source.Binding.propertyName != Destination.propertyName;
        public bool Collision;
        public bool Missing => !Source.Protected && Status != "存在する";
        public bool Unresolved => Missing && !Intentional;
        public string DisplayStatus => Intentional ? RemapPlanner.IntentionalStatus(Status) : Status;
    }
    internal sealed class RemapPlan
    {
        public readonly List<PlannedCurve> Curves = new List<PlannedCurve>();
        public readonly List<string> Errors = new List<string>();
        public int ChangedCount => Curves.Count(x => x.Changed);
        public int UnresolvedCount => Curves.Count(x => x.Unresolved);
        public int IntentionalCount => Curves.Count(x => x.Intentional && x.Missing);
        public bool CanSave => Curves.Count > 0 && Errors.Count == 0 && Curves.All(x => !x.Collision);
    }
    internal static class RemapPlanner
    {
        public static string Validate(PathMapping mapping)
        {
            if (mapping.Mode == MappingMode.FullPath && mapping.Root) return null;
            string value = mapping.Value ?? "";
            if (value.Length == 0) return "空欄は指定できません。ルート自身には「ルートを指定」を使ってください。";
            if (value.Any(char.IsControl) || value.Contains('\\')) return "制御文字と \\ は使用できません。";
            if (mapping.Mode == MappingMode.Name && value.Contains('/')) return "名前要素に / は使用できません。";
            if (value.StartsWith("/", StringComparison.Ordinal) || value.EndsWith("/", StringComparison.Ordinal) ||
                value.Split('/').Any(x => x.Length == 0 || x == "." || x == "..") ||
                (mapping.Mode == MappingMode.FullPath && value.Length >= 2 && char.IsLetter(value[0]) && value[1] == ':'))
                return "相対パスは / で区切り、空要素・.・..・絶対パスを含めないでください。";
            return null;
        }
        public static string Resolve(string original, IDictionary<string, PathMapping> mappings)
        {
            if (mappings.TryGetValue(original, out var own) && own.Mode == MappingMode.FullPath)
                return own.Root ? "" : own.Value ?? "";
            if (original.Length == 0) return "";
            string parent = Resolve(ClipSnapshot.Parent(original), mappings);
            string name = own != null && own.Mode == MappingMode.Name ? own.Value ?? "" : ClipSnapshot.Name(original);
            return ClipSnapshot.Join(parent, name);
        }
        public static RemapPlan Build(ClipSnapshot snapshot, TargetHierarchy target,
            IDictionary<string, PathMapping> paths, IDictionary<string, string> shapes, ISet<string> intentional = null)
        {
            var plan = new RemapPlan();
            foreach (var entry in paths)
            {
                if (!snapshot.Paths.Contains(entry.Key)) plan.Errors.Add("失効した対応: " + entry.Key + "（変更を解除してください）");
                var error = Validate(entry.Value);
                if (error != null) plan.Errors.Add(entry.Key + ": " + error);
            }
            var knownShapes = new HashSet<string>(snapshot.Curves.Where(x => x.Shape != null).Select(ClipSnapshot.ShapeKey));
            if (intentional != null)
                foreach (string key in intentional)
                    if (!(key.StartsWith("p:", StringComparison.Ordinal) && snapshot.Paths.Contains(key.Substring(2))) &&
                        !(key.StartsWith("s:", StringComparison.Ordinal) && knownShapes.Contains(key.Substring(2))))
                        plan.Errors.Add("失効した意図的未解決マーカー（マーカーを解除してください）");
            foreach (var entry in shapes)
            {
                if (!knownShapes.Contains(entry.Key)) plan.Errors.Add("失効したシェイプ対応（全変更をリセットしてください）");
                if (string.IsNullOrEmpty(entry.Value) || entry.Value.Any(char.IsControl)) plan.Errors.Add("シェイプ名は空欄・制御文字を含められません。");
            }
            foreach (var curve in snapshot.Curves)
            {
                var binding = curve.Binding; // Copy all binding flags, including discrete/PPtr flags.
                if (!curve.Protected)
                {
                    binding.path = Resolve(binding.path, paths);
                    if (curve.Shape != null && shapes.TryGetValue(ClipSnapshot.ShapeKey(curve), out string shape))
                        binding.propertyName = "blendShape." + shape;
                }
                plan.Curves.Add(new PlannedCurve { Source = curve, Destination = binding,
                    Intentional = !curve.Protected && (IsPathIntentional(curve.Binding.path, intentional) ||
                        (curve.Shape != null && intentional != null && intentional.Contains("s:" + ClipSnapshot.ShapeKey(curve)))),
                    OriginalStatus = curve.Protected ? "保持専用（Animator チャンネル）" : target.Check(curve.Binding),
                    Status = curve.Protected ? "保持専用（Animator チャンネル）" : target.Check(binding) });
            }
            foreach (var group in plan.Curves.GroupBy(x => CollisionKey(x.Destination)).Where(x => x.Count() > 1))
            {
                foreach (var curve in group) curve.Collision = true;
                plan.Errors.Add("衝突: " + group.First().Destination.path + " / " + group.First().Destination.propertyName);
            }
            foreach (var group in plan.Curves.Where(x => !x.Source.Protected && TargetHierarchy.RotationMode(x.Destination) != null)
                .GroupBy(x => x.Destination.path))
            {
                if (group.Select(x => TargetHierarchy.RotationMode(x.Destination)).Distinct().Count() <= 1 ||
                    group.Select(x => x.Source.Binding.path).Distinct().Count() <= 1) continue;
                foreach (var curve in group) curve.Collision = true;
                plan.Errors.Add("回転形式の衝突: " + TargetHierarchy.Display(group.Key) + "（異なる元オブジェクトの Euler / Quaternion 形式が混在）");
            }
            return plan;
        }
        private static string CollisionKey(EditorCurveBinding binding)
        {
            if (binding.type == typeof(RectTransform)) binding.type = typeof(Transform);
            return ClipSnapshot.Key(binding);
        }
        public static bool IsPathIntentional(string original, ISet<string> intentional)
        {
            if (intentional == null) return false;
            for (string path = original; ; path = ClipSnapshot.Parent(path))
            {
                if (intentional.Contains("p:" + path)) return true;
                if (path.Length == 0) return false;
            }
        }
        public static string IntentionalStatus(string status) => status == "存在する" ? "マーカー付き（存在する）" : "意図的に未解決（" + status + "）";
    }
}
