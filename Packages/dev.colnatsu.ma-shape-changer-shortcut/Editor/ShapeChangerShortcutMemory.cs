using System;
using System.Collections.Generic;
using System.Linq;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEngine;

namespace Kakinatsu.ShapeChangerShortcut.Editor
{
    [Serializable]
    internal sealed class ShapeSetting
    {
        public string name;
        public ShapeChangeType type;
        public float value = 100;
        /// <summary>前回付けたキーか。falseは、もっと前に使ったキー。</summary>
        public bool last;
    }

    /// <summary>使ったシェイプキーを、靴とそれ以外に分けて覚える。別のプロジェクトでも使えるように、EditorPrefsに置く。</summary>
    [Serializable]
    internal sealed class ShapeChangerShortcutMemory
    {
        internal const string DefaultPrefsKey = "Kakinatsu.ShapeChangerShortcut.Memory";
        private const int MaxCount = 20;

        // テストで、利用者の記憶を書き換えないために差し替える
        internal static string PrefsKey = DefaultPrefsKey;

        public List<ShapeSetting> shoes = new List<ShapeSetting>();
        public List<ShapeSetting> others = new List<ShapeSetting>();

        internal static ShapeChangerShortcutMemory Load()
        {
            var memory = new ShapeChangerShortcutMemory();
            try
            {
                JsonUtility.FromJsonOverwrite(EditorPrefs.GetString(PrefsKey, "{}"), memory);
            }
            catch (ArgumentException)
            {
                return new ShapeChangerShortcutMemory();
            }
            return memory;
        }

        internal List<ShapeSetting> Get(bool forShoes) => forShoes ? shoes : others;

        internal static void Remember(bool forShoes, IEnumerable<ShapeSetting> used)
        {
            var memory = Load();
            var latest = used.Select(s => new ShapeSetting { name = s.name, type = s.type, value = s.value, last = true }).ToList();
            var names = new HashSet<string>(latest.Select(s => s.name), StringComparer.OrdinalIgnoreCase);
            var older = memory.Get(forShoes).Where(s => !names.Contains(s.name)).ToList();
            foreach (var setting in older) setting.last = false;
            var merged = latest.Concat(older).Take(Math.Max(MaxCount, latest.Count)).ToList();
            if (forShoes) memory.shoes = merged;
            else memory.others = merged;
            EditorPrefs.SetString(PrefsKey, JsonUtility.ToJson(memory));
        }
    }
}
