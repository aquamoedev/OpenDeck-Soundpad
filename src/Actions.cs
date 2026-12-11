using System;
using System.Collections.Generic;
using System.Linq;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace OpenDeckSoundpad
{
    internal sealed class Actions
    {
        const string Prefix = "com.local.soundpad.";
        readonly Func<SoundpadCategory[]> read;
        readonly Action<int> select;
        readonly Action<SoundpadSound> play;
        readonly Action<object> send;
        readonly Dictionary<string, Slot> slots = new Dictionary<string, Slot>();
        readonly Dictionary<string, Cursor> cursors = new Dictionary<string, Cursor>();
        Category[] rows = new Category[0];
        string readError;
        long nextRead;

        sealed class Slot
        {
            public string Context, Kind, Device, LastHeading, LastLabel;
            public Map Settings = new Map();
        }

        public Actions(Func<SoundpadCategory[]> read, Action<int> select, Action<SoundpadSound> play, Action<object> send)
        {
            this.read = read; this.select = select; this.play = play; this.send = send;
        }

        static object Field(Map m, string key)
        {
            object value;
            return m != null && m.TryGetValue(key, out value) ? value : null;
        }
        static string Text(Map m, string key) { return Field(m, key) as string ?? ""; }
        static int Number(Map m, string key, int fallback)
        {
            int value;
            return Int32.TryParse(Convert.ToString(Field(m, key)), out value) ? value : fallback;
        }

        Cursor GetCursor(string device)
        {
            Cursor cursor;
            if (!cursors.TryGetValue(device, out cursor))
            {
                cursor = new Cursor(); cursor.Reconcile(rows); cursors.Add(device, cursor);
            }
            return cursor;
        }

        bool Refresh(long now)
        {
            try
            {
                rows = Category.Flatten(read());
                foreach (var cursor in cursors.Values) cursor.Reconcile(rows);
                readError = null;
                nextRead = now + 15000;
                return true;
            }
            catch (Exception ex)
            {
                if (readError != ex.Message) Console.Error.WriteLine("Soundpad: " + ex.Message);
                readError = ex.Message;
                nextRead = now + 3000;
                return false;
            }
        }

        public void Tick(long now)
        {
            if (slots.Count == 0 || now < nextRead) return;
            Refresh(now);
            DrawAll();
        }

        static SoundpadSound Preset(Category[] library, Map settings)
        {
            var category = Category.Find(library, Text(settings, "category"), Number(settings, "categoryIndex", -1));
            return category == null ? null : category.FindSound(Number(settings, "index", 0), Text(settings, "path"), Text(settings, "name"));
        }

        void Draw(Slot slot)
        {
            string heading, label;
            bool button = slot.Kind == "play";
            if (readError != null)
            {
                heading = "Soundpad"; label = "连接失败";
            }
            else if (button)
            {
                var sound = Preset(rows, slot.Settings);
                heading = sound == null ? "固定音效" : "播放  #" + sound.Index;
                label = sound != null ? sound.Name : (Text(slot.Settings, "category") == "" ? "请选择音效" : "音效已失效");
            }
            else
            {
                var cursor = GetCursor(slot.Device);
                var category = cursor.Category;
                var sound = cursor.Sound;
                if (slot.Kind == "category")
                {
                    heading = "类别" + (category == null ? "" : "  " + (Array.IndexOf(rows, category) + 1) + "/" + rows.Length);
                    label = category == null ? "无可用类别" : category.Data.Name;
                }
                else
                {
                    heading = sound == null ? "音效" : "音效  " + sound.Index + "/" + category.Data.Sounds.Length;
                    label = sound == null ? "暂无音效" : sound.Name;
                }
            }
            if (slot.LastHeading == heading && slot.LastLabel == label) return;
            string image = Screen.Draw(heading, label, button);
            if (button) send(new { @event = "setImage", context = slot.Context, payload = new { image, target = 0 } });
            else send(new { @event = "setFeedback", context = slot.Context, payload = new { title = heading, value = label, screen = image } });
            slot.LastHeading = heading; slot.LastLabel = label;
        }

        void DrawAll() { foreach (var slot in slots.Values) Draw(slot); }

        void Rotate(Slot slot, int ticks)
        {
            if (ticks == 0 || rows.Length == 0) return;
            var cursor = GetCursor(slot.Device);
            if (slot.Kind == "category")
            {
                int next = Cursor.Wrap(Array.IndexOf(rows, cursor.Category), ticks, rows.Length);
                select(rows[next].Data.Index);
                cursor.SetCategory(rows[next]);
            }
            else if (cursor.Category != null && cursor.Sound != null)
            {
                var sounds = cursor.Category.Data.Sounds;
                cursor.Sound = sounds[Cursor.Wrap(Array.IndexOf(sounds, cursor.Sound), ticks, sounds.Length)];
            }
        }

        void Press(Slot slot, long now)
        {
            // Revalidate immediately on down: edits/reordering in Soundpad can change both numbers.
            var cursor = GetCursor(slot.Device);
            var previousCategory = cursor.Category;
            var previousSound = cursor.Sound;
            if (!Refresh(now)) throw new InvalidOperationException(readError);
            SoundpadSound sound;
            if (slot.Kind == "play") sound = Preset(rows, slot.Settings);
            else if (previousCategory != null && previousSound != null)
            {
                var same = Category.Find(rows, previousCategory.Key, previousCategory.Data.Index);
                sound = same == null ? null : same.FindSound(previousSound.Index, previousSound.Path, previousSound.Name);
            }
            else sound = cursor.Sound;
            if (sound == null) throw new InvalidOperationException("没有可播放的所选音效");
            play(sound);
        }

        void Reply(string context, string action, long now)
        {
            Refresh(now);
            var choices = (readError == null ? rows : new Category[0]).Select(c => new {
                key = c.Key, index = c.Data.Index, name = c.Label,
                sounds = c.Data.Sounds.Select(s => new { index = s.Index, name = s.Name, path = s.Path }).ToArray()
            }).ToArray();
            send(new { @event = "sendToPropertyInspector", context, action, payload = new { categories = choices, error = readError } });
            DrawAll();
        }

        public void Dispatch(Map frame, long now)
        {
            string ev = Text(frame, "event"), context = Text(frame, "context"), action = Text(frame, "action");
            if (context == "") return;
            if (ev == "willDisappear") { slots.Remove(context); return; }
            if (action != Prefix + "category" && action != Prefix + "sound" && action != Prefix + "play") return;
            var payload = Field(frame, "payload") as Map;
            if (ev == "sendToPlugin")
            {
                if (Text(payload, "request") == "catalog") Reply(context, action, now);
                return;
            }
            if (ev != "willAppear" && ev != "didReceiveSettings" && ev != "dialRotate" && ev != "dialDown" && ev != "keyDown") return;
            string kind = action.Substring(Prefix.Length);
            Slot slot;
            if (!slots.TryGetValue(context, out slot) || slot.Kind != kind || ev == "willAppear")
                slots[context] = slot = new Slot { Context = context, Kind = kind, Device = Text(frame, "device") };
            if (Text(frame, "device") != "") slot.Device = Text(frame, "device");
            var settings = Field(payload, "settings") as Map;
            if (settings != null) slot.Settings = settings;
            try
            {
                if ((ev == "dialDown" && kind != "play") || (ev == "keyDown" && kind == "play")) Press(slot, now);
                else
                {
                    if (now >= nextRead) Refresh(now);
                    if (ev == "dialRotate" && kind != "play" && readError == null) Rotate(slot, Number(payload, "ticks", 0));
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Soundpad: " + ex.Message);
                send(new { @event = "showAlert", context });
            }
            DrawAll();
        }
    }
}
