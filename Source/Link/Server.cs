using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace ColonyLink
{
    // A very small web server for this computer only. HttpListener is not used because it can ask for admin rights.
    // Every call needs the secret from link.json in a custom header, so web pages cannot reach the game.
    public sealed class Server
    {
        const int MaxBody = 1 << 20, MaxHead = 16384;
        readonly int wanted;
        readonly byte[] token;
        TcpListener listener;
        volatile bool closed;
        int open;
        public int Port { get; private set; }

        public Server(int port, string token)
        {
            wanted = port;
            this.token = Encoding.ASCII.GetBytes(token);
        }

        public void Open()
        {
            try
            {
                Listen(wanted);
            }
            catch (SocketException)
            {
                Listen(0);
            }

            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            new Thread(Accept)
            {
                IsBackground = true,
                Name = "ColonyLink"
            }.Start();
        }

        void Listen(int port)
        {
            listener = new TcpListener(IPAddress.Loopback, port)
            {
                ExclusiveAddressUse = true
            };
            listener.Start(16);
        }

        public void Close()
        {
            closed = true;
            try
            {
                listener?.Stop();
            }
            catch
            {
            }
        }

        void Accept()
        {
            while (!closed)
            {
                TcpClient c;
                try
                {
                    c = listener.AcceptTcpClient();
                }
                catch
                {
                    if (closed)
                        return;
                    Thread.Sleep(100);
                    continue;
                }

                if (Interlocked.Increment(ref open) > 16)
                {
                    Interlocked.Decrement(ref open);
                    c.Close();
                    continue;
                }

                new Thread(() =>
                {
                    try
                    {
                        using (c)
                            Serve(c);
                    }
                    catch
                    {
                    }
                    finally
                    {
                        Interlocked.Decrement(ref open);
                    }
                })
                {
                    IsBackground = true,
                    Name = "ColonyLink call"
                }.Start();
            }
        }

        void Serve(TcpClient c)
        {
            c.ReceiveTimeout = 10000;
            c.SendTimeout = 10000;
            c.NoDelay = true;
            NetworkStream s = c.GetStream();
            var head = new MemoryStream();
            int state = 0;
            while (state < 4)
            {
                int b = s.ReadByte();
                if (b < 0 || head.Length > MaxHead)
                    return;
                head.WriteByte((byte)b);
                state = b == (state % 2 == 0 ? '\r' : '\n') ? state + 1 : b == '\r' ? 1 : 0;
            }

            string[] lines = Encoding.ASCII.GetString(head.ToArray()).Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string l in lines.Skip(1))
            {
                int i = l.IndexOf(':');
                if (i > 0)
                    h[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
            }

            string host = h.TryGetValue("Host", out string v) ? v : "";
            if (h.ContainsKey("Origin") || host != "127.0.0.1:" + Port && host != "localhost:" + Port)
            {
                Send(s, 403, "{\"ok\":false,\"error\":\"not allowed\"}");
                return;
            }

            if (!h.TryGetValue("X-Colony-Link", out string t) || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(t), token))
            {
                Send(s, 401, "{\"ok\":false,\"error\":\"wrong key\"}");
                return;
            }

            if (!lines[0].StartsWith("POST /run "))
            {
                Send(s, 404, "{\"ok\":false,\"error\":\"use POST /run\"}");
                return;
            }

            if (!h.TryGetValue("Content-Length", out string len) || !int.TryParse(len, out int n) || n < 0 || n > MaxBody)
            {
                Send(s, 413, "{\"ok\":false,\"error\":\"request too big\"}");
                return;
            }

            var body = new byte[n];
            for (int got = 0; got < n;)
            {
                int r = s.Read(body, got, n - got);
                if (r <= 0)
                    return;
                got += r;
            }

            Link.Request q;
            try
            {
                q = Parse(Encoding.UTF8.GetString(body));
            }
            catch (Exception e)
            {
                Send(s, 400, Json.Write(new Dictionary<string, object> { ["ok"] = false, ["error"] = "bad request: " + e.Message }));
                return;
            }

            Send(s, 200, Link.Submit(q));
        }

        public static Link.Request Parse(string text)
        {
            var o = Json.Read(text) as Dictionary<string, object> ?? throw new ArgumentException("not an object");
            RequestShape.Check(o);
            var q = new Link.Request
            {
                Scope = o.TryGetValue("scope", out object scope) ? (string)scope : null,
                Cmds = new List<(string, IDictionary<string, object>)>(),
                NoNews = o.TryGetValue("noNews", out object nn) && nn is true,
                LookOnly = o.TryGetValue("lookOnly", out object lo) && lo is true
            };
            if (o.TryGetValue("cmds", out object many))
            {
                q.Batch = true;
                q.StopOnError = !(o.TryGetValue("stopOnError", out object so) && so is false);
                var requestIds = new HashSet<string>();
                foreach (object x in many as List<object> ?? throw new ArgumentException("cmds must be a list"))
                {
                    var entry = x as Dictionary<string, object> ?? throw new ArgumentException("each cmd must be an object");
                    RequestShape.Check(entry, true);
                    var item = One(entry);
                    if (item.Item2.TryGetValue("requestId", out object key) && !requestIds.Add((string)key))
                        throw new ArgumentException("duplicate requestId in batch");
                    q.Cmds.Add(item);
                }
                if (q.Cmds.Count == 0 || q.Cmds.Count > 100)
                    throw new ArgumentException("give 1-100 cmds");
            }
            else
                q.Cmds.Add(One(o));
            return q;
        }

        static (string, IDictionary<string, object>) One(Dictionary<string, object> o)
        {
            string cmd = o.TryGetValue("cmd", out object c) ? c as string : null;
            if (cmd == null)
                throw new ArgumentException("missing cmd");
            return (cmd, o.TryGetValue("args", out object a) && a is Dictionary<string, object> d ? d : new Dictionary<string, object>());
        }

        static void Send(Stream s, int code, string body)
        {
            byte[] b = Encoding.UTF8.GetBytes(body);
            byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + (code == 200 ? " OK" : " Error") + "\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: " + b.Length + "\r\nConnection: close\r\n\r\n");
            s.Write(head, 0, head.Length);
            s.Write(b, 0, b.Length);
            s.Flush();
        }
    }
}
