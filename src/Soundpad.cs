using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using Microsoft.Win32.SafeHandles;

namespace OpenDeckSoundpad
{
    public sealed class SoundpadCategory
    {
        public int Index { get; private set; }
        public string Name { get; private set; }
        public bool Hidden { get; private set; }
        public SoundpadCategory[] Children { get; private set; }
        public SoundpadSound[] Sounds { get; private set; }

        internal SoundpadCategory(int index, string name, bool hidden, SoundpadCategory[] children, SoundpadSound[] sounds)
        {
            Index = index;
            Name = name;
            Hidden = hidden;
            Children = children;
            Sounds = sounds;
        }
    }

    public sealed class SoundpadSound
    {
        // One-based row in CategoryIndex, independent of the global <Sound index="...">.
        public int Index { get; private set; }
        public int CategoryIndex { get; private set; }
        public string Name { get; private set; }
        public string Path { get; private set; }

        internal SoundpadSound(int index, int categoryIndex, string name, string path)
        {
            Index = index;
            CategoryIndex = categoryIndex;
            Name = name;
            Path = path;
        }
    }

    public sealed class SoundpadClient
    {
        private const int MaxReplyBytes = 64 * 1024 * 1024;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly string pipeName;
        private readonly object requestLock = new object();

        public SoundpadClient() : this("sp_remote_control") { }
        internal SoundpadClient(string pipeName) { this.pipeName = pipeName; }

        public SoundpadCategory[] GetCategories()
        {
            return ParseCategories(Request("GetCategories(true,false)"));
        }

        public void SelectCategory(int categoryIndex)
        {
            if (categoryIndex < 0) throw new ArgumentOutOfRangeException("categoryIndex");
            CheckStatus(Request(String.Format(CultureInfo.InvariantCulture, "DoSelectCategory({0})", categoryIndex)));
        }

        public void Play(SoundpadSound sound)
        {
            if (sound == null) throw new ArgumentNullException("sound");
            CheckStatus(Request(String.Format(CultureInfo.InvariantCulture, "DoPlaySoundFromCategory({0},{1})", sound.CategoryIndex, sound.Index)));
        }

        private static void CheckStatus(string reply)
        {
            if (reply == "R-200" || reply.StartsWith("R-200:", StringComparison.Ordinal)) return;
            throw new InvalidDataException("Soundpad: " + reply);
        }

        private string Request(string command)
        {
            // A new connection per command recovers naturally after Soundpad restarts.
            // Commands are never replayed after a lost response (playback may have started).
            lock (requestLock)
            using (var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                try { pipe.Connect(750); }
                catch (TimeoutException ex) { throw new TimeoutException("连接 Soundpad 超时，请确认 Soundpad 已运行。", ex); }
                using (var deadline = new CancellationTokenSource())
                {
                    var reply = ExchangeAsync(pipe, command);
                    var timeout = Task.Delay(5000, deadline.Token);
                    if (Task.WhenAny(reply, timeout).GetAwaiter().GetResult() != reply)
                    {
                        CancelIoEx(pipe.SafePipeHandle, IntPtr.Zero);
                        reply.ContinueWith(t => { t.Exception.Handle(e => true); }, TaskContinuationOptions.OnlyOnFaulted);
                        throw new TimeoutException("等待 Soundpad 响应超时。");
                    }
                    deadline.Cancel();
                    return reply.GetAwaiter().GetResult();
                }
            }
        }

        // The vendor's sample reads one byte, obtains the remaining byte count, then reads
        // exactly that many. Soundpad writes a single reply without a line delimiter or EOF.
        // https://www.leppsoft.com/soundpad/files/rc/SoundpadRemoteControl.java
        private static async Task<string> ExchangeAsync(NamedPipeClientStream pipe, string command)
        {
            byte[] request = Utf8.GetBytes(command);
            await pipe.WriteAsync(request, 0, request.Length).ConfigureAwait(false);
            var first = new byte[1];
            if (await pipe.ReadAsync(first, 0, 1).ConfigureAwait(false) == 0)
                throw new EndOfStreamException("Soundpad 已断开连接。");
            uint available;
            if (!PeekNamedPipe(pipe.SafePipeHandle, IntPtr.Zero, 0, IntPtr.Zero, out available, IntPtr.Zero))
                throw new IOException("读取 Soundpad 管道失败。", new Win32Exception(Marshal.GetLastWin32Error()));
            if (available >= MaxReplyBytes) throw new InvalidDataException("Soundpad 响应超过 64 MiB。");
            byte[] data = new byte[1 + (int)available];
            data[0] = first[0];
            int offset = 1;
            while (offset < data.Length)
            {
                int count = await pipe.ReadAsync(data, offset, data.Length - offset).ConfigureAwait(false);
                if (count == 0) throw new EndOfStreamException("Soundpad 响应不完整。");
                offset += count;
            }
            return Utf8.GetString(data).TrimEnd('\0', '\r', '\n');
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool PeekNamedPipe(SafePipeHandle pipe, IntPtr buffer, uint bufferSize,
            IntPtr bytesRead, out uint totalBytesAvailable, IntPtr bytesLeftThisMessage);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CancelIoEx(SafePipeHandle pipe, IntPtr overlapped);

        internal static SoundpadCategory[] ParseCategories(string xml)
        {
            if (xml.StartsWith("R-", StringComparison.Ordinal)) throw new InvalidDataException("Soundpad: " + xml);
            var document = new XmlDocument { XmlResolver = null };
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxReplyBytes };
            using (var reader = XmlReader.Create(new StringReader(xml.TrimStart('\uFEFF')), settings))
                document.Load(reader);
            XmlElement root = document.DocumentElement;
            if (root == null || root.Name != "Categories") throw new InvalidDataException("Soundpad 返回的分类 XML 缺少 Categories 根元素。");
            var roots = new List<SoundpadCategory>();
            foreach (XmlNode entry in root.ChildNodes)
                if (entry.Name == "Category" && entry is XmlElement) roots.Add(ParseCategory((XmlElement)entry, 0));
            return roots.ToArray();
        }

        private static SoundpadCategory ParseCategory(XmlElement category, int depth)
        {
            if (depth >= 256) throw new InvalidDataException("Soundpad 分类层级过深。");
            int index;
            if (!Int32.TryParse(category.GetAttribute("index"), NumberStyles.None, CultureInfo.InvariantCulture, out index))
                throw new InvalidDataException("Soundpad 返回了无效的分类序号。");
            var children = new List<SoundpadCategory>();
            var sounds = new List<SoundpadSound>();
            foreach (XmlNode entry in category.ChildNodes)
            {
                var item = entry as XmlElement;
                if (item == null) continue;
                if (item.Name == "Category") children.Add(ParseCategory(item, depth + 1));
                if (item.Name == "Sound")
                {
                    int position = sounds.Count + 1;
                    string path = item.GetAttribute("url");
                    sounds.Add(new SoundpadSound(position, index, DisplayName(item, path, position), path));
                }
            }
            string hidden = category.GetAttribute("hidden");
            return new SoundpadCategory(index, category.GetAttribute("name"), hidden == "1" || String.Equals(hidden, "true", StringComparison.OrdinalIgnoreCase), children.ToArray(), sounds.ToArray());
        }

        private static string DisplayName(XmlElement item, string path, int position)
        {
            string tag = item.GetAttribute("tag").Trim();
            if (tag.Length > 0) return tag;
            string artist = item.GetAttribute("artist").Trim();
            string title = item.GetAttribute("title").Trim();
            if (artist.Length > 0 && title.Length > 0) return artist + " - " + title;
            if (title.Length > 0) return title;
            if (artist.Length > 0) return artist;
            string fileName = Path.GetFileNameWithoutExtension(path);
            return String.IsNullOrWhiteSpace(fileName) ? "音效 " + position.ToString(CultureInfo.InvariantCulture) : fileName;
        }
    }
}
