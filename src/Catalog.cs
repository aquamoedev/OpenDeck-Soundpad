using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenDeckSoundpad
{
    internal sealed class Category
    {
        public string Key, Label;
        public SoundpadCategory Data;

        public static Category[] Flatten(SoundpadCategory[] roots)
        {
            var rows = new List<Category>();
            Add(roots, "", "", rows);
            return rows.ToArray();
        }

        static void Add(IEnumerable<SoundpadCategory> nodes, string parentKey, string prefix, List<Category> rows)
        {
            foreach (var node in nodes)
            {
                string key = parentKey + "/" + node.Name.Replace("~", "~0").Replace("/", "~1");
                string label = prefix + node.Name;
                if (!node.Hidden) rows.Add(new Category { Key = key, Label = label, Data = node });
                Add(node.Children, key, label + " / ", rows);
            }
        }

        public static Category Find(Category[] rows, string key, int index)
        {
            var matches = rows.Where(c => c.Key == key).ToArray();
            if (matches.Length == 1) return matches[0];
            return matches.FirstOrDefault(c => c.Data.Index == index);
        }

        public SoundpadSound FindSound(int index, string path, string name)
        {
            var sounds = Data.Sounds;
            if (index < 1 || (String.IsNullOrEmpty(path) && String.IsNullOrEmpty(name))) return null;
            // Soundpad can reorder a category. Verify the saved file before using its old row.
            var matches = sounds.Where(s => String.IsNullOrEmpty(path) ? s.Name == name :
                String.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length == 1) return matches[0];
            var named = matches.Where(s => s.Name == name).ToArray();
            return named.Length == 1 ? named[0] : named.FirstOrDefault(s => s.Index == index);
        }
    }

    // Both encoders on a device refer to this cursor. Keypad presets never modify it.
    internal sealed class Cursor
    {
        public Category Category;
        public SoundpadSound Sound;

        public void SetCategory(Category category)
        {
            Category = category;
            Sound = category == null ? null : category.Data.Sounds.FirstOrDefault();
        }

        public void Reconcile(Category[] rows)
        {
            var next = Category == null ? null : OpenDeckSoundpad.Category.Find(rows, Category.Key, Category.Data.Index);
            if (next == null) { SetCategory(rows.FirstOrDefault()); return; }
            var old = Sound;
            SetCategory(next);
            if (old != null) Sound = next.FindSound(old.Index, old.Path, old.Name) ?? Sound;
        }

        public static int Wrap(int position, int ticks, int count)
        {
            return (int)((((long)position + ticks) % count + count) % count);
        }
    }
}
