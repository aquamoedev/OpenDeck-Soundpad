using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace OpenDeckSoundpad
{
    internal static class Program
    {
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };

        static async Task<string> Receive(ClientWebSocket socket)
        {
            var buffer = new byte[8192];
            using (var stream = new MemoryStream())
            {
                while (true)
                {
                    var part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None).ConfigureAwait(false);
                    if (part.MessageType == WebSocketMessageType.Close) return null;
                    if (part.MessageType != WebSocketMessageType.Text || stream.Length + part.Count > 1024 * 1024)
                        throw new InvalidDataException("Invalid OpenDeck frame");
                    stream.Write(buffer, 0, part.Count);
                    if (part.EndOfMessage) return Encoding.UTF8.GetString(stream.ToArray());
                }
            }
        }

        static void Send(ClientWebSocket socket, object frame)
        {
            byte[] data = Encoding.UTF8.GetBytes(Json.Serialize(frame));
            using (var timeout = new CancellationTokenSource(5000))
                socket.SendAsync(new ArraySegment<byte>(data), WebSocketMessageType.Text, true, timeout.Token).GetAwaiter().GetResult();
        }

        public static int Main(string[] args)
        {
            try
            {
                var flags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i + 1 < args.Length; i += 2) flags[args[i].TrimStart('-')] = args[i + 1];
                string portText, uuid, register;
                int port;
                if (!flags.TryGetValue("port", out portText) || !Int32.TryParse(portText, out port) || port < 1 || port > 65535 ||
                    !flags.TryGetValue("pluginUUID", out uuid) || !flags.TryGetValue("registerEvent", out register))
                {
                    Console.Error.WriteLine("请从 OpenDeck 启动 Soundpad 插件。");
                    return 2;
                }
                using (var socket = new ClientWebSocket())
                {
                    socket.Options.Proxy = null;
                    using (var timeout = new CancellationTokenSource(5000))
                        socket.ConnectAsync(new Uri("ws://127.0.0.1:" + port), timeout.Token).GetAwaiter().GetResult();
                    Send(socket, new { @event = register, uuid });
                    var remote = new SoundpadClient();
                    var engine = new Actions(remote.GetCategories, remote.SelectCategory, remote.Play, frame => Send(socket, frame));
                    var clock = Stopwatch.StartNew();
                    var receiving = Receive(socket);
                    while (socket.State == WebSocketState.Open)
                    {
                        if (receiving.Wait(500))
                        {
                            string text = receiving.GetAwaiter().GetResult();
                            if (text == null) break;
                            receiving = Receive(socket);
                            var message = Json.DeserializeObject(text) as Map;
                            if (message != null) engine.Dispatch(message, clock.ElapsedMilliseconds);
                        }
                        engine.Tick(clock.ElapsedMilliseconds);
                    }
                    if (socket.State == WebSocketState.CloseReceived)
                        using (var timeout = new CancellationTokenSource(1000))
                            socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token).GetAwaiter().GetResult();
                }
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("SoundpadDeck: " + ex.GetBaseException().Message);
                return 1;
            }
        }
    }
}
