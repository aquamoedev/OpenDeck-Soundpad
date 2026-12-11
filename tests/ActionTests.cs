using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace OpenDeckSoundpad
{
    internal static class ActionTests
    {
        const string First = "<Sound index='52' url='C:\\clips\\a.wav' tag='掌声 &amp; 欢呼'/>";
        const string Second = "<Sound index='7' url='C:\\clips\\b.wav' title='片尾音乐'/>";
        static string Library(string clips)
        {
            return "<Categories><Category index='0' name='全部' hidden='1'/><Category index='12' name='直播'>" + clips +
                "<Category index='28' name='转场'><Sound index='300' url='C:\\clips\\Next.wav'/></Category></Category>" +
                "<Category index='43' name='空分类'/></Categories>";
        }
        static void Check(bool value, string what) { if (!value) throw new Exception(what); }
        static void PipeTest()
        {
            string pipe = "opendeck_soundpad_test_" + Guid.NewGuid().ToString("N");
            // Make the XML response larger than one 64 KiB pipe buffer.
            string xml = Library(First + Second) + new string(' ', 110000);
            var commands = new[] { "GetCategories(true,false)", "DoSelectCategory(12)", "DoPlaySoundFromCategory(12,2)" };
            var server = Task.Run(() => {
                for (int i = 0; i < commands.Length; i++)
                {
                    using (var stream = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Message, PipeOptions.None, 4096, 4096))
                    {
                        stream.WaitForConnection();
                        var buffer = new byte[256];
                        int n = stream.Read(buffer, 0, buffer.Length);
                        Check(Encoding.UTF8.GetString(buffer, 0, n) == commands[i], "wire command " + i);
                        var reply = Encoding.UTF8.GetBytes(i == 0 ? xml : "R-200");
                        stream.Write(reply, 0, reply.Length);
                        stream.WaitForPipeDrain();
                    }
                }
            });
            var client = new SoundpadClient(pipe);
            var groups = client.GetCategories();
            Check(groups[1].Sounds[0].Name == "掌声 & 欢呼", "UTF-8 XML tags");
            client.SelectCategory(groups[1].Index);
            client.Play(groups[1].Sounds[1]);
            Check(server.Wait(5000), "fixture server completion");
        }

        public static int Main(string[] args)
        {
            try
            {
                if (args.Contains("--pipe")) { PipeTest(); Console.WriteLine("PASS: Windows named pipe and commands"); }
                RunActions();
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.GetBaseException().Message); return 1; }
        }

        static void RunActions()
        {
            var json = new JavaScriptSerializer();
            var frames = new List<Map>();
            var played = new List<SoundpadSound>();
            var categories = new List<int>();
            string xml = Library(First + Second);
            bool offline = false;
            var engine = new Actions(() => {
                if (offline) throw new IOException("fixture offline");
                return SoundpadClient.ParseCategories(xml);
            }, categories.Add, played.Add, frame => frames.Add((Map)json.DeserializeObject(json.Serialize(frame))));
            var preset = new Map { {"category", "/直播"}, {"categoryIndex", 12}, {"index", 1}, {"path", @"C:\clips\a.wav"}, {"name", "掌声 & 欢呼"} };
            Action<string,string,string,string,int> dispatch = (device, kind, slot, ev, ticks) => engine.Dispatch(new Map {
                {"device", device}, {"context", device + slot}, {"event", ev}, {"action", "com.local.soundpad." + kind},
                {"payload", new Map {{"settings", kind == "play" ? preset : new Map()}, {"ticks", ticks}, {"request", "catalog"}}}
            }, 1);
            Func<string,Map> feedback = context => (Map)frames.Last(m => (string)m["event"] == "setFeedback" && (string)m["context"] == context)["payload"];
            dispatch("D", "category", "A", "willAppear", 0);
            dispatch("D", "sound", "B", "willAppear", 0);
            dispatch("E", "sound", "B", "willAppear", 0);
            Check((string)feedback("DB")["value"] == "掌声 & 欢呼", "default tag");
            string png = (string)feedback("DB")["screen"];
            using (var file = new MemoryStream(Convert.FromBase64String(png.Substring(png.IndexOf(',') + 1))))
            using (var image = new Bitmap(file)) Check(image.Width == 200 && image.Height == 100, "screen PNG dimensions");
            dispatch("D", "sound", "B", "dialRotate", -3);
            Check((string)feedback("DB")["value"] == "片尾音乐" && (string)feedback("EB")["value"] == "掌声 & 欢呼", "signed wrap and independent devices");
            dispatch("D", "sound", "B", "dialDown", 0);
            dispatch("D", "sound", "B", "dialUp", 0);
            dispatch("D", "sound", "B", "dialPress", 0);
            Check(played.Count == 1 && played[0].Index == 2 && played[0].CategoryIndex == 12, "play once on down");
            dispatch("D", "category", "A", "dialRotate", 1);
            Check(categories.SequenceEqual(new[]{28}) && (string)feedback("DA")["value"] == "转场" && (string)feedback("DB")["value"] == "Next", "category selection resets both screens");
            dispatch("D", "category", "A", "dialDown", 0);
            Check(played.Count == 2 && played.Last().CategoryIndex == 28, "press category dial");
            dispatch("D", "category", "A", "dialRotate", 1);
            dispatch("D", "sound", "B", "dialDown", 0);
            Check(played.Count == 2 && (string)feedback("DB")["value"] == "暂无音效", "empty categories");
            dispatch("D", "play", "K", "sendToPlugin", 0);
            var reply = (Map)frames.Last(m => (string)m["event"] == "sendToPropertyInspector")["payload"];
            Check(((object[])reply["categories"]).Length == 3, "catalog includes nested and empty visible categories");
            xml = Library(Second + First);
            dispatch("D", "play", "K", "keyDown", 0);
            dispatch("D", "play", "K", "keyUp", 0);
            Check(played.Count == 3 && played.Last().Index == 2 && played.Last().Name == "掌声 & 欢呼", "fixed preset follows reordered file");
            xml = Library(Second);
            dispatch("D", "play", "K", "keyDown", 0);
            Check(played.Count == 3, "deleted preset never plays another sound");
            offline = true;
            dispatch("D", "category", "A", "dialDown", 0);
            Check((string)feedback("DB")["value"] == "连接失败" && played.Count == 3, "offline");
            offline = false;
            engine.Tick(6000);
            Check((string)feedback("DB")["value"] == "暂无音效" && played.Count == 3, "reconnect without replay");
            Console.WriteLine("PASS: XML tags, Chinese PNG feedback, signed ticks, linked dials, independent devices, presets, reorder/removal, offline recovery");
        }
    }
}
