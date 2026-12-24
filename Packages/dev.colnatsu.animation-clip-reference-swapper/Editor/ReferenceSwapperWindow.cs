using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Kakinatsu.UnityTools.AnimationClipReferenceSwapper
{
    internal sealed class ReferenceSwapperWindow : EditorWindow
    {
        [SerializeField] private AnimationClip source;
        [SerializeField] private GameObject root;
        [SerializeField] private float listFraction = .25f;
        private ClipSnapshot snapshot;
        private TargetHierarchy target;
        private RemapPlan plan;
        private readonly Dictionary<string, PathMapping> paths = new Dictionary<string, PathMapping>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> shapes = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly HashSet<string> selected = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> intentional = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> validRows = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> originalStates = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> finalStates = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly HashSet<string> collidingPaths = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> intentionalPaths = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, PlannedCurve> shapePlans = new Dictionary<string, PlannedCurve>(StringComparer.Ordinal);
        private Vector2 rowsScroll, editScroll;
        private string search = "", error, result;
        private int filter, kind;
        private bool dirty, details;
        private float headerBottom = 140f;
        private Rect splitterRect, editViewport;
        private float dragStartY, dragStartHeight;
        private static readonly string[] Filters = { "要確認", "すべて", "変更あり" };
        private static readonly string[] Kinds = { "すべて", "オブジェクト", "ブレンドシェイプ" };

        [MenuItem("Tools/Kakinatsu Unity Tools/AnimationClip の参照先をスワップする君")]
        internal static void Open()
        {
            var window = GetWindow<ReferenceSwapperWindow>("AnimationClip 参照先スワップ");
            if (!window.source && Selection.activeObject is AnimationClip clip) window.SetInputs(clip, window.root);
            if (window.position.width < 1000) window.position = new Rect(window.position.position, new Vector2(1100, 800));
            window.Show();
        }
        private const string AssetMenu = "Assets/Kakinatsu Unity Tools/AnimationClip の参照先をスワップする君";
        [MenuItem(AssetMenu, false, 2000)]
        internal static void OpenSelectedClip()
        {
            if (!(Selection.activeObject is AnimationClip clip)) return;
            var window = GetWindow<ReferenceSwapperWindow>("AnimationClip 参照先スワップ");
            if (!window.RequestSource(clip)) return;
            if (window.position.width < 1000) window.position = new Rect(window.position.position, new Vector2(1100, 800));
            window.Show();
            window.Focus();
        }
        [MenuItem(AssetMenu, true)]
        internal static bool CanOpenSelectedClip() => Selection.activeObject is AnimationClip;
        private void OnEnable()
        {
            minSize = new Vector2(800, 580);
            EditorApplication.hierarchyChanged += HierarchyChanged;
            EditorApplication.projectChanged += Invalidate;
            Undo.undoRedoPerformed += Invalidate;
        }
        private void OnDisable()
        {
            EditorApplication.hierarchyChanged -= HierarchyChanged;
            EditorApplication.projectChanged -= Invalidate;
            Undo.undoRedoPerformed -= Invalidate;
            Release();
        }
        private void Release() { target?.Dispose(); target = null; snapshot = null; plan = null; validRows.Clear(); }
        private void HierarchyChanged() { if (root && !EditorUtility.IsPersistent(root)) Invalidate(); }
        private void Invalidate() { if (snapshot != null) { dirty = true; Repaint(); } }
        private void Rebuild()
        {
            if (snapshot != null && target != null)
            {
                plan = RemapPlanner.Build(snapshot, target, paths, shapes, intentional);
                originalStates.Clear(); finalStates.Clear(); collidingPaths.Clear(); shapePlans.Clear();
                intentionalPaths.Clear();
                var unmarkedPaths = new HashSet<string>(StringComparer.Ordinal);
                foreach (string path in snapshot.Paths)
                {
                    originalStates[path] = target.NodeStatus(path);
                    finalStates[path] = target.NodeStatus(RemapPlanner.Resolve(path, paths));
                }
                foreach (var curve in plan.Curves.Where(x => !x.Source.Protected))
                {
                    string path = curve.Source.Binding.path;
                    if (!curve.Intentional && originalStates[path] == "存在する" && curve.OriginalStatus != "存在する") originalStates[path] = curve.OriginalStatus;
                    if (!curve.Intentional && finalStates[path] == "存在する" && curve.Status != "存在する") finalStates[path] = curve.Status;
                    if (curve.Collision) collidingPaths.Add(path);
                    if (curve.Source.Shape != null) shapePlans[ClipSnapshot.ShapeKey(curve.Source)] = curve;
                    var ancestry = curve.Intentional ? intentionalPaths : unmarkedPaths;
                    for (string ancestor = path; ; ancestor = ClipSnapshot.Parent(ancestor))
                    {
                        ancestry.Add(ancestor);
                        if (ancestor.Length == 0) break;
                    }
                }
                intentionalPaths.ExceptWith(unmarkedPaths);
            }
            Repaint();
        }
        internal void SetInputs(AnimationClip clip, GameObject destination)
        {
            if (source != clip) { paths.Clear(); shapes.Clear(); selected.Clear(); intentional.Clear(); }
            source = clip; root = destination;
            Release(); dirty = true; result = null;
        }
        internal void Analyze()
        {
            try
            {
                Release();
                snapshot = new ClipSnapshot(source);
                target = new TargetHierarchy(root);
                validRows.UnionWith(snapshot.Paths.Select(x => "p:" + x));
                validRows.UnionWith(snapshot.Curves.Where(x => x.Shape != null).Select(x => "s:" + ClipSnapshot.ShapeKey(x)));
                var valid = ValidRowKeys();
                selected.RemoveWhere(x => !valid.Contains(x));
                Rebuild(); dirty = false; error = null; result = null;
            }
            catch (Exception ex) { Release(); error = ex.Message; }
        }
        private void OnGUI()
        {
            DrawInputs();
            if (snapshot != null && (!source || !root || target == null || !target.Root))
            {
                Release(); dirty = true;
                error = "元 Clip または移植先が失効しました。入力を指定して再解析してください。";
            }
            if (error != null) EditorGUILayout.HelpBox(Compact(error, 240), MessageType.Error);
            if (result != null) EditorGUILayout.HelpBox(result, MessageType.Info);
            if (snapshot == null || plan == null)
            {
                EditorGUILayout.HelpBox("元 Clip と、Clip を評価する Animator / Animation の基準となるルートを指定して解析してください。再コンパイル後は再解析が必要です。", MessageType.Info);
                return;
            }
            if (dirty) EditorGUILayout.HelpBox("解析後にプロジェクトまたは階層が変わりました。保存前に再解析してください。入力した対応は保持します。", MessageType.Warning);
            if (root && !root.GetComponent<Animator>() && !root.GetComponent<Animation>())
                EditorGUILayout.HelpBox("指定ルートに Animator / Animation がありません。パスの基準が正しいか確認してください。", MessageType.None);
            EditorGUILayout.LabelField("Binding: " + plan.Curves.Count + " / 変更: " + plan.ChangedCount + " / 変更後未解決: " + plan.UnresolvedCount +
                " / 意図的未解決: " + plan.IntentionalCount + " / 衝突: " + plan.Curves.Count(x => x.Collision), EditorStyles.boldLabel);
            foreach (string issue in plan.Errors.Take(2)) EditorGUILayout.HelpBox(Compact(issue, 160), MessageType.Error);
            if (plan.Errors.Count > 2) EditorGUILayout.LabelField("ほか " + (plan.Errors.Count - 2) + " 件。変更一覧で確認してください。");
            if (StaleSettingCount > 0 && GUILayout.Button("失効した設定だけを解除（" + StaleSettingCount + " 件）")) ClearStaleSettings();
            using (new EditorGUILayout.HorizontalScope())
            {
                filter = EditorGUILayout.Popup("表示", filter, Filters, GUILayout.Width(270));
                kind = EditorGUILayout.Popup("種類", kind, Kinds, GUILayout.Width(260));
                search = EditorGUILayout.TextField("検索", search);
            }
            if (Event.current.type == EventType.Repaint) headerBottom = GUILayoutUtility.GetLastRect().yMax;
            // The list gets a share of the remaining body, rather than a fixed share of the whole window.
            // Keep the individual editors at their natural height inside a single expanding viewport.
            float bodyHeight = Mathf.Max(200f, position.height - headerBottom - 60f);
            float listHeight = Mathf.Clamp(bodyHeight * listFraction, 80f, bodyHeight - 120f);
            float listTop = headerBottom + 4f;
            GUILayout.BeginArea(new Rect(0, listTop, position.width, listHeight));
            rowsScroll = EditorGUILayout.BeginScrollView(rowsScroll, GUILayout.Height(listHeight));
            if (kind != 2) foreach (string path in snapshot.Paths) DrawPathRow(path);
            if (kind != 1) foreach (var curve in snapshot.Curves.Where(x => x.Shape != null)) DrawShapeRow(curve);
            EditorGUILayout.EndScrollView();
            GUILayout.EndArea();
            Rect divider = new Rect(0, listTop + listHeight, position.width, 9f);
            DrawSplitter(divider, bodyHeight, listHeight);
            float editTop = divider.yMax;
            float editHeight = Mathf.Max(144f, position.height - editTop - 32f);
            GUILayout.BeginArea(new Rect(0, editTop, position.width, editHeight));
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("選択行の編集（" + selected.Count + " 行）", EditorStyles.boldLabel);
                using (new EditorGUI.DisabledScope(selected.Count == 0))
                {
                    if (GUILayout.Button("意図的未解決にする", GUILayout.Width(145))) MarkSelected(true);
                    if (GUILayout.Button("マーカー解除", GUILayout.Width(100))) MarkSelected(false);
                }
            }
            editScroll = EditorGUILayout.BeginScrollView(editScroll, GUILayout.Height(editHeight - 24f));
            foreach (string path in snapshot.Paths.Where(x => selected.Contains("p:" + x)).ToArray()) DrawPathEdit(path);
            foreach (var curve in snapshot.Curves.Where(x => x.Shape != null && selected.Contains("s:" + ClipSnapshot.ShapeKey(x))).ToArray()) DrawShapeEdit(curve);
            if (selected.Count == 0) EditorGUILayout.LabelField("一覧で編集したい行を選択してください。正常な参照は「すべて」に表示されます。");
            if (details) DrawDetails();
            EditorGUILayout.EndScrollView();
            if (Event.current.type == EventType.Repaint) editViewport = new Rect(0, editTop + 24f, position.width, editHeight - 24f);
            GUILayout.EndArea();
            GUILayout.BeginArea(new Rect(0, position.height - 28f, position.width, 28f));
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("選択行の変更を解除"))
                {
                    foreach (string key in selected) { if (key.StartsWith("p:", StringComparison.Ordinal)) paths.Remove(key.Substring(2)); else shapes.Remove(key.Substring(2)); intentional.Remove(key); }
                    Rebuild();
                }
                if (GUILayout.Button("全変更をリセット")) { paths.Clear(); shapes.Clear(); intentional.Clear(); Rebuild(); }
                details = GUILayout.Toggle(details, "変更一覧 / カーブ詳細", "Button");
                using (new EditorGUI.DisabledScope(dirty || !plan.CanSave))
                    if (GUILayout.Button("新しい AnimationClip として保存")) Save();
            }
            GUILayout.EndArea();
        }
        private void DrawSplitter(Rect rect, float bodyHeight, float listHeight)
        {
            int control = GUIUtility.GetControlID("AnimationSwapperSplitter".GetHashCode(), FocusType.Passive, rect);
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.ResizeVertical);
            var e = Event.current;
            switch (e.GetTypeForControl(control))
            {
                case EventType.Repaint:
                    splitterRect = rect;
                    EditorGUI.DrawRect(new Rect(rect.x, rect.center.y - 1f, rect.width, 2f), new Color(.45f, .45f, .45f, .65f));
                    EditorGUI.DrawRect(new Rect(rect.center.x - 18f, rect.center.y - 2f, 36f, 4f), new Color(.65f, .65f, .65f));
                    break;
                case EventType.MouseDown:
                    if (e.button == 0 && rect.Contains(e.mousePosition))
                    {
                        if (e.clickCount == 2) listFraction = .25f;
                        else
                        {
                            GUIUtility.hotControl = control;
                            dragStartY = e.mousePosition.y;
                            dragStartHeight = listHeight;
                        }
                        e.Use(); Repaint();
                    }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == control)
                    {
                        listFraction = Mathf.Clamp(dragStartHeight + e.mousePosition.y - dragStartY, 80f, bodyHeight - 120f) / bodyHeight;
                        e.Use(); Repaint();
                    }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == control && e.button == 0) { GUIUtility.hotControl = 0; e.Use(); }
                    break;
            }
        }
        private bool RequestSource(AnimationClip nextSource)
        {
            if (nextSource == source) return true;
            if ((paths.Count > 0 || shapes.Count > 0 || intentional.Count > 0) && !EditorUtility.DisplayDialog("元 Clip の変更", "入力済みの対応・マーカーを破棄して Clip を変更しますか？", "変更する", "戻る")) return false;
            SetInputs(nextSource, root);
            return true;
        }
        private void DrawInputs()
        {
            var nextSource = (AnimationClip)EditorGUILayout.ObjectField("元 AnimationClip", source, typeof(AnimationClip), false);
            if (nextSource != source)
            {
                RequestSource(nextSource);
            }
            var nextRoot = (GameObject)EditorGUILayout.ObjectField("移植先ルート", root, typeof(GameObject), true);
            if (nextRoot != root) SetInputs(source, nextRoot);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!source || !root))
                    if (GUILayout.Button("解析 / 再解析", GUILayout.Width(160))) Analyze();
                EditorGUILayout.LabelField("基準: " + (root ? root.name : "未指定") + "（ルート自身は空パス）", EditorStyles.miniLabel);
            }
        }
        private bool Visible(string original, string final, string status, bool changed, bool issue)
        {
            if (filter == 0 && !issue) return false;
            if (filter == 2 && !changed) return false;
            return (original + " " + final + " " + status).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
        }
        private string PathStatus(string path, bool original)
        {
            var states = original ? originalStates : finalStates;
            return states.TryGetValue(path, out var status) ? status : "再解析が必要";
        }
        private void SelectionToggle(string key)
        {
            bool before = selected.Contains(key);
            bool after = GUILayout.Toggle(before, "", GUILayout.Width(22));
            if (after != before) { if (after) selected.Add(key); else selected.Remove(key); }
        }
        internal void MarkSelected(bool enabled)
        {
            foreach (string key in selected) { if (enabled) intentional.Add(key); else intentional.Remove(key); }
            Rebuild();
        }
        private HashSet<string> ValidRowKeys() => validRows;
        internal int StaleSettingCount
        {
            get
            {
                var valid = ValidRowKeys();
                return paths.Keys.Count(x => !valid.Contains("p:" + x)) + shapes.Keys.Count(x => !valid.Contains("s:" + x)) + intentional.Count(x => !valid.Contains(x));
            }
        }
        internal void ClearStaleSettings()
        {
            var valid = ValidRowKeys();
            foreach (string path in paths.Keys.Where(x => !valid.Contains("p:" + x)).ToArray()) paths.Remove(path);
            foreach (string shape in shapes.Keys.Where(x => !valid.Contains("s:" + x)).ToArray()) shapes.Remove(shape);
            intentional.RemoveWhere(x => !valid.Contains(x));
            selected.RemoveWhere(x => !valid.Contains(x));
            Rebuild();
        }
        private void DrawIntentionalToggle(string key, bool descendants)
        {
            bool before = intentional.Contains(key);
            bool after = EditorGUILayout.ToggleLeft(descendants ? "意図的に未解決にする（このオブジェクトと子孫）" : "意図的に未解決にする（このシェイプだけ）", before);
            if (after != before) { if (after) intentional.Add(key); else intentional.Remove(key); Rebuild(); }
            if (after) EditorGUILayout.HelpBox("Missing の警告・保存確認から除外します。カーブと参照先は保持します。", MessageType.None);
            else if (key.StartsWith("p:", StringComparison.Ordinal) ? RemapPlanner.IsPathIntentional(key.Substring(2), intentional) : shapePlans[key.Substring(2)].Intentional)
                EditorGUILayout.HelpBox("親オブジェクトのマーカーが適用されています。解除する場合は親のマーカーを外してください。", MessageType.None);
        }
        private void DrawPathRow(string path)
        {
            string final = RemapPlanner.Resolve(path, paths);
            string originalStatus = PathStatus(path, true), status = PathStatus(path, false);
            bool collision = collidingPaths.Contains(path);
            bool invalid = paths.TryGetValue(path, out var mapping) && RemapPlanner.Validate(mapping) != null;
            bool marked = intentionalPaths.Contains(path);
            if (!Visible(path, final, marked ? RemapPlanner.IntentionalStatus(status) : status, final != path || marked,
                collision || invalid || (!marked && (originalStatus != "存在する" || status != "存在する")))) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                SelectionToggle("p:" + path);
                GUILayout.Label(new GUIContent(TargetHierarchy.Display(path), path), GUILayout.MinWidth(240));
                GUILayout.Label(originalStatus + " → " + (collision ? "衝突" : marked ? RemapPlanner.IntentionalStatus(status) : status), GUILayout.Width(270));
                GUILayout.Label(new GUIContent("→ " + TargetHierarchy.Display(final), final), GUILayout.MinWidth(240));
            }
        }
        private void DrawShapeRow(CurveData curve)
        {
            var planned = shapePlans[ClipSnapshot.ShapeKey(curve)];
            string original = curve.Binding.path + " / " + curve.Shape;
            string final = planned.Destination.path + " / " + planned.Destination.propertyName;
            if (!Visible(original, final, planned.DisplayStatus, planned.Changed || planned.Intentional,
                planned.Collision || (!planned.Intentional && planned.OriginalStatus != "存在する") || planned.Unresolved)) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                SelectionToggle("s:" + ClipSnapshot.ShapeKey(curve));
                GUILayout.Label(new GUIContent("Shape: " + original, original), GUILayout.MinWidth(240));
                GUILayout.Label(planned.OriginalStatus + " → " + (planned.Collision ? "衝突" : planned.DisplayStatus), GUILayout.Width(270));
                GUILayout.Label(new GUIContent("→ " + final, final), GUILayout.MinWidth(240));
            }
        }
        private void DrawPathEdit(string path)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.ExpandHeight(false));
            EditorGUILayout.LabelField("元: " + TargetHierarchy.Display(path), EditorStyles.wordWrappedLabel);
            DrawIntentionalToggle("p:" + path, true);
            paths.TryGetValue(path, out var mapping);
            MappingMode mode = mapping?.Mode ?? (path.Length == 0 ? MappingMode.FullPath : MappingMode.Name);
            MappingMode nextMode;
            using (new EditorGUI.DisabledScope(path.Length == 0))
                nextMode = (MappingMode)EditorGUILayout.Popup("指定方法", (int)mode, new[] { "名前要素（親に追従）", "完全相対パス（個別指定を優先）" });
            if (nextMode != mode && path.Length > 0)
            {
                paths[path] = mapping = new PathMapping { Mode = nextMode, Value = nextMode == MappingMode.Name ? ClipSnapshot.Name(path) : RemapPlanner.Resolve(path, paths) };
                mode = nextMode; Rebuild();
            }
            if (path.Length > 0 || mode == MappingMode.FullPath)
            {
                string value = mapping?.Value ?? (mode == MappingMode.Name ? ClipSnapshot.Name(path) : RemapPlanner.Resolve(path, paths));
                using (new EditorGUI.DisabledScope(mapping != null && mapping.Root))
                {
                    string next = EditorGUILayout.TextField(mode == MappingMode.Name ? "変更先の名前" : "変更先の完全相対パス", value);
                    if (next != value) { paths[path] = mapping = new PathMapping { Mode = mode, Value = next }; Rebuild(); }
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("オブジェクトを選ぶ ▼")) PickObject(path, GUILayoutUtility.GetLastRect());
                if (GUILayout.Button("ルートを指定")) { paths[path] = new PathMapping { Mode = MappingMode.FullPath, Root = true, Value = "" }; Rebuild(); }
                if (GUILayout.Button("この行の指定を解除")) { paths.Remove(path); intentional.Remove("p:" + path); Rebuild(); }
            }
            if (!EditorUtility.IsPersistent(root))
            {
                var drag = (GameObject)EditorGUILayout.ObjectField("階層から指定（ドラッグ可）", null, typeof(GameObject), true);
                if (drag)
                {
                    if (drag.transform == root.transform || drag.transform.IsChildOf(root.transform))
                        SetFullPath(path, AnimationUtility.CalculateTransformPath(drag.transform, root.transform));
                    else error = "移植先ルート配下のオブジェクトを指定してください。";
                }
            }
            if (mapping != null && RemapPlanner.Validate(mapping) is string invalid) EditorGUILayout.HelpBox(invalid, MessageType.Error);
            EditorGUILayout.LabelField("変更後: " + TargetHierarchy.Display(RemapPlanner.Resolve(path, paths)) + " / " +
                (intentionalPaths.Contains(path) ? RemapPlanner.IntentionalStatus(PathStatus(path, false)) : PathStatus(path, false)), EditorStyles.wordWrappedLabel);
            EditorGUILayout.EndVertical();
        }
        private void SetFullPath(string original, string destination)
        {
            if (!target.Selectable(destination)) { error = "選択した対象は一意のパスで参照できません。"; return; }
            paths[original] = new PathMapping { Mode = MappingMode.FullPath, Value = destination, Root = destination.Length == 0 };
            error = null; Rebuild();
        }
        private void PickObject(string path, Rect rect)
        {
            var currentSnapshot = snapshot;
            var choices = target.Objects.Keys.OrderBy(x => x, StringComparer.Ordinal).Select(x => new PickerChoice
            {
                Value = x, Enabled = target.Selectable(x), Label = TargetHierarchy.Display(x) + "   [" + CandidateStatus(path, x) + "]"
            }).ToArray();
            PopupWindow.Show(rect, new SearchPicker(choices, x => { if (snapshot == currentSnapshot && target != null) SetFullPath(path, x); }));
        }
        private string CandidateStatus(string original, string destination)
        {
            var bindings = snapshot.Curves.Where(x => !x.Protected && x.Binding.path == original);
            foreach (var curve in bindings)
            {
                var binding = curve.Binding; binding.path = destination;
                if (curve.Shape != null && shapes.TryGetValue(ClipSnapshot.ShapeKey(curve), out var shape)) binding.propertyName = "blendShape." + shape;
                string status = target.Check(binding);
                if (status != "存在する") return status;
            }
            return target.NodeStatus(destination);
        }
        private void DrawShapeEdit(CurveData curve)
        {
            string key = ClipSnapshot.ShapeKey(curve);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.ExpandHeight(false));
            EditorGUILayout.LabelField("Shape: " + curve.Binding.path + " / " + curve.Shape, EditorStyles.wordWrappedLabel);
            DrawIntentionalToggle("s:" + key, false);
            string mesh = RemapPlanner.Resolve(curve.Binding.path, paths);
            EditorGUILayout.LabelField("変更後メッシュ: " + TargetHierarchy.Display(mesh), EditorStyles.wordWrappedLabel);
            if (GUILayout.Button("メッシュパスを手入力（オブジェクト行を選択）")) selected.Add("p:" + curve.Binding.path);
            if (GUILayout.Button("メッシュ先を選ぶ ▼（同じ元パスの全カーブに適用）")) PickObject(curve.Binding.path, GUILayoutUtility.GetLastRect());
            string before = shapes.TryGetValue(key, out var value) ? value : curve.Shape;
            string after = EditorGUILayout.TextField("変更先シェイプ名", before);
            if (after != before) { shapes[key] = after; Rebuild(); }
            if (GUILayout.Button("変更後 Mesh のシェイプから選ぶ ▼"))
            {
                var current = snapshot;
                var names = target.Shapes(mesh);
                var choices = names.Select(x => new PickerChoice { Value = x, Label = x, Enabled = names.Count(y => y == x) == 1 }).ToArray();
                PopupWindow.Show(GUILayoutUtility.GetLastRect(), new SearchPicker(choices, x => { if (snapshot == current) { shapes[key] = x; Rebuild(); } }));
            }
            var planned = shapePlans[ClipSnapshot.ShapeKey(curve)];
            EditorGUILayout.LabelField("変更後: " + planned.Destination.propertyName + " / " + planned.DisplayStatus, EditorStyles.wordWrappedLabel);
            if (GUILayout.Button("シェイプ名の変更を解除")) { shapes.Remove(key); Rebuild(); }
            EditorGUILayout.EndVertical();
        }
        private void DrawDetails()
        {
            foreach (string issue in plan.Errors) EditorGUILayout.HelpBox(issue, MessageType.Error);
            foreach (var curve in plan.Curves)
                EditorGUILayout.LabelField(TargetHierarchy.Display(curve.Source.Binding.path) + " / " + curve.Source.Binding.type.Name + " / " + curve.Source.Binding.propertyName +
                    " → " + TargetHierarchy.Display(curve.Destination.path) + " / " + curve.Destination.propertyName +
                    "  [" + (curve.Source.IsObject ? "参照" : curve.Source.Binding.isDiscreteCurve ? "離散" : "数値") + ", キー " +
                    (curve.Source.IsObject ? curve.Source.ObjectKeys.Length : curve.Source.FloatCurve.length) + "] " + (curve.Collision ? "衝突" : curve.DisplayStatus), EditorStyles.wordWrappedMiniLabel);
        }
        private void Save()
        {
            string filename = source.name + "_" + root.name + "_Remapped";
            foreach (char invalid in Path.GetInvalidFileNameChars()) filename = filename.Replace(invalid, '_');
            string assetPath = EditorUtility.SaveFilePanelInProject("新しい AnimationClip として保存", filename, "anim", "元 Clip は保持し、新しい .anim を作成します。");
            if (assetPath.Length == 0) return;
            if (File.Exists(assetPath) || File.Exists(assetPath + ".meta") || AssetDatabase.LoadMainAssetAtPath(assetPath))
            {
                string unique = AssetDatabase.GenerateUniqueAssetPath(assetPath);
                assetPath = EditorUtility.SaveFilePanelInProject("既存ファイルは上書きしません。別名を選んでください", Path.GetFileNameWithoutExtension(unique), "anim", "新規保存先を指定してください。", Path.GetDirectoryName(unique));
                if (assetPath.Length == 0) return;
            }
            try
            {
                var saved = ClipRemapWriter.Save(snapshot, target, paths, shapes, assetPath, unresolved =>
                {
                    return EditorUtility.DisplayDialog("未解決の参照があります", UnresolvedSummary(unresolved) +
                        "\n\n指定した Binding のまま保持して保存しますか？", "戻って修正", "未解決を保持して保存") == false;
                }, intentional);
                if (saved)
                {
                    Selection.activeObject = saved; EditorGUIUtility.PingObject(saved);
                    result = "保存しました: " + assetPath + "\n変更 " + plan.ChangedCount + " 件 / 未解決 " + plan.UnresolvedCount + " 件 / 意図的未解決 " + plan.IntentionalCount + " 件。Controller への割当てと再生確認を行ってください。";
                    error = null;
                }
            }
            catch (Exception ex) { error = ex.Message; }
        }
        internal static string UnresolvedSummary(RemapPlan unresolved)
        {
            const int maximum = 5;
            string list = string.Join("\n", unresolved.Curves.Where(x => x.Unresolved).Take(maximum).Select(x =>
                (x.Changed ? "変更済み: " : "未変更: ") + Compact(TargetHierarchy.Display(x.Destination.path), 60) + " / " +
                Compact(x.Destination.propertyName, 40) + " [" + Compact(x.Status, 40) + "]"));
            int remaining = unresolved.UnresolvedCount - maximum;
            if (remaining > 0) list += "\nほか " + remaining + " 件";
            return list + "\n\n全文・全件は「変更一覧 / カーブ詳細」で確認できます。";
        }
        private static string Compact(string value, int maximum) => value.Length <= maximum ? value :
            value.Substring(0, maximum / 2) + "…" + value.Substring(value.Length - maximum / 2 + 1);
    }
}
