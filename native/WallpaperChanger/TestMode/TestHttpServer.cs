using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WallpaperChanger
{
    // Minimal loopback HTTP/1.1 server for the test protocol.
    // TcpListener bound to IPAddress.Loopback only; one request per connection,
    // Connection: close, Bearer auth before routing/body parsing, hard limits on
    // request line / headers / body and concurrent connections.
    internal sealed class TestHttpServer : IDisposable
    {
        private readonly TestSession session;
        private readonly int requestedPort;
        private readonly byte[] tokenBytes;
        private TcpListener listener;
        private Thread acceptThread;
        private volatile bool stopping;
        private int activeConnections;

        public int Port { get; private set; }

        public TestHttpServer(TestSession session, int port, string tokenHex)
        {
            this.session = session;
            this.requestedPort = port;
            this.tokenBytes = Encoding.UTF8.GetBytes(tokenHex ?? "");
        }

        public void Start()
        {
            listener = new TcpListener(IPAddress.Loopback, requestedPort);
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            acceptThread = new Thread(AcceptLoop);
            acceptThread.IsBackground = true;
            acceptThread.Name = "wc-test-http-accept";
            acceptThread.Start();
        }

        public void Stop()
        {
            stopping = true;
            try { if (listener != null) listener.Stop(); } catch { }
        }

        public void Dispose()
        {
            Stop();
        }

        private void AcceptLoop()
        {
            while (!stopping)
            {
                TcpClient client;
                try
                {
                    client = listener.AcceptTcpClient();
                }
                catch
                {
                    break;
                }
                int count = Interlocked.Increment(ref activeConnections);
                if (count > TestOptions.MaxConcurrentConnections)
                {
                    Task.Run(delegate
                    {
                        try
                        {
                            using (client)
                            {
                                client.NoDelay = true;
                                client.ReceiveTimeout = 1000;
                                client.SendTimeout = 1000;
                                NetworkStream s = client.GetStream();
                                DrainBriefly(s);
                                SendError(s, 503, "server_busy", "too many concurrent connections", null, null, null);
                                try { s.Flush(); } catch { }
                                try { client.Client.Shutdown(SocketShutdown.Send); } catch { }
                                Thread.Sleep(20);
                            }
                        }
                        catch { }
                        finally { Interlocked.Decrement(ref activeConnections); }
                    });
                    continue;
                }
                Task.Run(delegate { HandleClient(client); });
            }
        }

        // Best-effort short drain before closing a rejected connection, so the
        // TCP close does not turn into a reset that discards the 503 response.
        private static void DrainBriefly(NetworkStream stream)
        {
            try
            {
                byte[] buf = new byte[4096];
                MemoryStream seen = new MemoryStream();
                Stopwatch sw = Stopwatch.StartNew();
                long need = -1;
                while (sw.ElapsedMilliseconds < 700)
                {
                    if (!stream.DataAvailable)
                    {
                        Thread.Sleep(5);
                        if (seen.Length > 0 && sw.ElapsedMilliseconds > 250) break;
                        continue;
                    }
                    int n = stream.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    seen.Write(buf, 0, n);
                    byte[] arr = seen.ToArray();
                    int headEnd = FindHeaderEnd(arr, arr.Length);
                    if (headEnd >= 0 && need < 0)
                    {
                        string head = Encoding.ASCII.GetString(arr, 0, headEnd);
                        need = 0;
                        foreach (string line in head.Split(new string[] { "\r\n" }, StringSplitOptions.None))
                        {
                            int c = line.IndexOf(':');
                            if (c > 0 && line.Substring(0, c).Trim().Equals("Content-Length",
                                StringComparison.OrdinalIgnoreCase))
                            {
                                long cl;
                                if (long.TryParse(line.Substring(c + 1).Trim(), NumberStyles.None,
                                    CultureInfo.InvariantCulture, out cl) && cl >= 0 && cl <= 256 * 1024)
                                    need = cl;
                            }
                        }
                    }
                    if (headEnd >= 0 && need >= 0 && seen.Length >= headEnd + 4 + need) break;
                }
            }
            catch { }
        }

        private sealed class HttpFail : Exception
        {
            public int Status;
            public string Code;
            public HttpFail(int status, string code, string message) : base(message)
            {
                Status = status;
                Code = code;
            }
        }

        private sealed class ParsedRequest
        {
            public string Method;
            public string Path;
            public string Query;
            public Dictionary<string, string> Headers =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> QueryParams =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public byte[] PendingBody = new byte[0];
            public byte[] Body = new byte[0];
            public bool HasBody;
        }

        private void HandleClient(TcpClient client)
        {
            try
            {
                using (client)
                {
                    client.NoDelay = true;
                    client.ReceiveTimeout = TestOptions.IoTimeoutMs;
                    client.SendTimeout = TestOptions.IoTimeoutMs;
                    if (session.IsShuttingDown) return;
                    NetworkStream stream = client.GetStream();
                    ParsedRequest req;
                    try
                    {
                        req = ReadRequest(stream);
                    }
                    catch (HttpFail f)
                    {
                        SendError(stream, f.Status, f.Code, f.Message, null, null, null);
                        return;
                    }

                    // Authentication precedes routing and body parsing.
                    if (!IsAuthorized(req))
                    {
                        SendError(stream, 401, "unauthorized", "missing or invalid bearer token", null, null, null);
                        return;
                    }

                    string path = req.Path;
                    string route = MatchRoute(path);
                    if (route == null)
                    {
                        SendError(stream, 404, "not_found", "unknown route", null, null, null);
                        return;
                    }

                    string allow = AllowedMethod(route);
                    if (!string.Equals(req.Method, allow, StringComparison.Ordinal))
                    {
                        SendError(stream, 405, "method_not_allowed", "method not allowed for this route",
                            null, null, allow);
                        return;
                    }

                    if (allow == "POST")
                    {
                        try
                        {
                            ReadBody(stream, req);
                        }
                        catch (HttpFail f)
                        {
                            SendError(stream, f.Status, f.Code, f.Message, null, null, null);
                            return;
                        }
                    }

                    switch (route)
                    {
                        case "health":
                            Send(stream, 200, BuildHealthJson());
                            return;
                        case "state":
                            HandleState(stream, req);
                            return;
                        case "actions":
                        {
                            int waitMs;
                            if (!TryWaitMs(req, 5000, out waitMs))
                            {
                                SendError(stream, 422, "invalid_argument", "waitMs must be 0..30000",
                                    "waitMs", null, null);
                                return;
                            }
                            JsonDocument doc;
                            try { doc = JsonDocument.Parse(req.Body); }
                            catch { SendError(stream, 400, "bad_json", "request body is not valid JSON", null, null, null); return; }
                            using (doc)
                            {
                                int st;
                                string json;
                                session.HandleActionPost(doc.RootElement, waitMs, out st, out json);
                                Send(stream, st, json);
                            }
                            return;
                        }
                        case "action_status":
                        {
                            string id = req.Path.Substring("/v1/actions/".Length);
                            int st;
                            string json;
                            session.HandleActionGet(id, out st, out json);
                            Send(stream, st, json);
                            return;
                        }
                        case "shutdown":
                            Send(stream, 200, "{\"ok\":true,\"shuttingDown\":true}");
                            // The response is fully written before the host begins stopping.
                            try { stream.Flush(); } catch { }
                            try { client.Client.Shutdown(SocketShutdown.Send); } catch { }
                            session.RequestShutdown(TestOptions.ExitOk);
                            return;
                    }
                    SendError(stream, 404, "not_found", "unknown route", null, null, null);
                }
            }
            catch (Exception ex)
            {
                try { Log.Write("test-http: internal error: " + ex.GetType().Name); } catch { }
                try
                {
                    using (client)
                    {
                        if (client.Client != null && client.Client.Connected)
                        {
                            SendError(client.GetStream(), 500, "internal_error", "internal error", null, null, null);
                        }
                    }
                }
                catch { }
            }
            finally
            {
                Interlocked.Decrement(ref activeConnections);
            }
        }

        private static string MatchRoute(string path)
        {
            if (path == "/v1/health") return "health";
            if (path == "/v1/state") return "state";
            if (path == "/v1/actions") return "actions";
            if (path == "/v1/shutdown") return "shutdown";
            if (path.StartsWith("/v1/actions/", StringComparison.Ordinal))
            {
                string id = path.Substring("/v1/actions/".Length);
                if (id.Length > 0 && id.IndexOf('/') < 0) return "action_status";
            }
            return null;
        }

        private static string AllowedMethod(string route)
        {
            switch (route)
            {
                case "health": return "GET";
                case "state": return "GET";
                case "actions": return "POST";
                case "action_status": return "GET";
                case "shutdown": return "POST";
            }
            return "GET";
        }

        private static bool TryWaitMs(ParsedRequest req, int defaultMs, out int waitMs)
        {
            waitMs = defaultMs;
            string raw;
            if (!req.QueryParams.TryGetValue("waitMs", out raw)) return true;
            if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out waitMs)
                || waitMs < 0 || waitMs > 30000)
            {
                return false;
            }
            return true;
        }

        private void HandleState(NetworkStream stream, ParsedRequest req)
        {
            int waitMs = 0;
            string raw;
            if (req.QueryParams.TryGetValue("waitMs", out raw))
            {
                if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out waitMs)
                    || waitMs < 0 || waitMs > 30000)
                {
                    SendError(stream, 422, "invalid_argument", "waitMs must be 0..30000",
                        "waitMs", null, null);
                    return;
                }
            }
            long? since = null;
            if (req.QueryParams.TryGetValue("sinceRevision", out raw))
            {
                long v;
                if (!long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out v) || v < 0)
                {
                    SendError(stream, 422, "invalid_argument", "sinceRevision must be a non-negative integer",
                        "sinceRevision", null, null);
                    return;
                }
                since = v;
            }
            try
            {
                string json = session.GetStateJson(since, waitMs);
                Send(stream, 200, json);
            }
            catch (Exception ex)
            {
                try { Log.Write("test-http: state failed: " + ex.GetType().Name); } catch { }
                SendError(stream, 500, "internal_error", "internal error", null, null, null);
            }
        }

        private string BuildHealthJson()
        {
            using (MemoryStream ms = new MemoryStream())
            {
                using (Utf8JsonWriter w = new Utf8JsonWriter(ms))
                {
                    w.WriteStartObject();
                    w.WriteBoolean("ok", true);
                    w.WriteNumber("protocol", TestOptions.Protocol);
                    w.WriteNumber("pid", Process.GetCurrentProcess().Id);
                    w.WriteString("version", Application.ProductVersion);
                    w.WriteBoolean("uiAttached", session.UiAttached);
                    w.WriteEndObject();
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        private ParsedRequest ReadRequest(NetworkStream stream)
        {
            const int cap = TestOptions.MaxRequestLineBytes + TestOptions.MaxHeaderBytes + 8;
            byte[] buf = new byte[cap];
            int len = 0;
            int headEnd = -1;
            Stopwatch sw = Stopwatch.StartNew();
            while (headEnd < 0)
            {
                if (sw.ElapsedMilliseconds > TestOptions.IoTimeoutMs)
                    throw new HttpFail(400, "bad_request", "request timeout");
                if (len >= cap)
                    throw new HttpFail(400, "bad_request", "request headers too large");
                int n;
                try { n = stream.Read(buf, len, cap - len); }
                catch { throw new HttpFail(400, "bad_request", "request read failed"); }
                if (n <= 0) throw new HttpFail(400, "bad_request", "incomplete request");
                len += n;
                headEnd = FindHeaderEnd(buf, len);
            }

            int lineEnd = -1;
            for (int i = 0; i + 1 < headEnd; i++)
            {
                if (buf[i] == 13 && buf[i + 1] == 10) { lineEnd = i; break; }
            }
            if (lineEnd < 0)
                throw new HttpFail(400, "bad_request", "malformed request line");
            if (lineEnd > TestOptions.MaxRequestLineBytes)
                throw new HttpFail(400, "bad_request", "request line too long");
            int headerBytes = headEnd - (lineEnd + 2);
            if (headerBytes > TestOptions.MaxHeaderBytes)
                throw new HttpFail(400, "bad_request", "request headers too large");

            for (int i = 0; i < headEnd; i++)
            {
                if (buf[i] > 126)
                    throw new HttpFail(400, "bad_request", "non-ASCII request head");
            }
            string head = Encoding.ASCII.GetString(buf, 0, headEnd);
            string[] lines = head.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0) throw new HttpFail(400, "bad_request", "empty request");
            string[] rl = lines[0].Split(' ');
            if (rl.Length != 3 || rl[0].Length == 0 || rl[1].Length == 0 || rl[2].Length == 0)
                throw new HttpFail(400, "bad_request", "malformed request line");
            string method = rl[0];
            string target = rl[1];
            string version = rl[2];
            if (version != "HTTP/1.1" && version != "HTTP/1.0")
                throw new HttpFail(400, "bad_request", "unsupported HTTP version");
            if (target.IndexOf('#') >= 0 || target[0] != '/')
                throw new HttpFail(400, "bad_request", "malformed request target");

            ParsedRequest req = new ParsedRequest();
            req.Method = method;
            int q = target.IndexOf('?');
            string rawPath = q >= 0 ? target.Substring(0, q) : target;
            string rawQuery = q >= 0 ? target.Substring(q + 1) : "";
            req.Path = rawPath;
            req.Query = rawQuery;
            if (q >= 0)
            {
                string qerr;
                if (!ParseQuery(rawQuery, req.QueryParams, out qerr))
                    throw new HttpFail(400, "bad_request", qerr);
            }

            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0) continue;
                if (line[0] == ' ' || line[0] == '\t')
                    throw new HttpFail(400, "bad_request", "folded header not allowed");
                int colon = line.IndexOf(':');
                if (colon <= 0)
                    throw new HttpFail(400, "bad_request", "malformed header");
                string name = line.Substring(0, colon);
                for (int k = 0; k < name.Length; k++)
                {
                    char c = name[k];
                    if (c <= 32 || c >= 127) throw new HttpFail(400, "bad_request", "invalid header name");
                }
                string value = line.Substring(colon + 1).Trim();
                string existing;
                if (req.Headers.TryGetValue(name, out existing))
                {
                    if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                    {
                        if (existing != value) throw new HttpFail(400, "bad_request", "conflicting content-length");
                    }
                    else
                    {
                        req.Headers[name] = existing + ", " + value;
                    }
                }
                else
                {
                    req.Headers[name] = value;
                }
            }
            int extra = len - (headEnd + 4);
            if (extra > 0)
            {
                req.PendingBody = new byte[extra];
                Buffer.BlockCopy(buf, headEnd + 4, req.PendingBody, 0, extra);
            }
            return req;
        }

        private void ReadBody(NetworkStream stream, ParsedRequest req)
        {
            string te;
            if (req.Headers.TryGetValue("Transfer-Encoding", out te))
                throw new HttpFail(400, "bad_request", "transfer-encoding is not supported");
            string ct;
            if (!req.Headers.TryGetValue("Content-Type", out ct) || !IsJsonContentType(ct))
                throw new HttpFail(415, "unsupported_media_type", "Content-Type must be application/json");
            string clRaw;
            if (!req.Headers.TryGetValue("Content-Length", out clRaw))
                throw new HttpFail(400, "bad_request", "Content-Length is required");
            long cl;
            if (!long.TryParse(clRaw, NumberStyles.None, CultureInfo.InvariantCulture, out cl))
                throw new HttpFail(400, "bad_request", "invalid Content-Length");
            if (cl > TestOptions.MaxBodyBytes)
                throw new HttpFail(413, "payload_too_large", "request body too large");
            req.HasBody = true;
            if (cl == 0)
            {
                req.Body = new byte[0];
                return;
            }
            byte[] body = new byte[(int)cl];
            int got = 0;
            if (req.PendingBody != null && req.PendingBody.Length > 0)
            {
                int take = Math.Min(req.PendingBody.Length, body.Length);
                Buffer.BlockCopy(req.PendingBody, 0, body, 0, take);
                got = take;
            }
            Stopwatch sw = Stopwatch.StartNew();
            while (got < body.Length)
            {
                if (sw.ElapsedMilliseconds > TestOptions.IoTimeoutMs)
                    throw new HttpFail(400, "bad_request", "body read timeout");
                int n;
                try { n = stream.Read(body, got, body.Length - got); }
                catch { throw new HttpFail(400, "bad_request", "body read failed"); }
                if (n <= 0) throw new HttpFail(400, "bad_request", "incomplete body");
                got += n;
            }
            req.Body = body;
            if (cl > 0)
            {
                // Syntax check for every JSON POST; a second Parse in the route
                // handler is cheap for bodies capped at 64 KiB.
                try
                {
                    using (JsonDocument.Parse(body)) { }
                }
                catch
                {
                    throw new HttpFail(400, "bad_json", "request body is not valid JSON");
                }
            }
        }

        private static bool IsJsonContentType(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            string media = value;
            int semi = media.IndexOf(';');
            if (semi >= 0) media = media.Substring(0, semi);
            return media.Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase);
        }

        private bool IsAuthorized(ParsedRequest req)
        {
            // A token in the URL query is always rejected (even if valid).
            if (req.QueryParams.ContainsKey("token")) return false;
            string auth;
            if (!req.Headers.TryGetValue("Authorization", out auth)) return false;
            if (string.IsNullOrEmpty(auth)) return false;
            string v = auth.Trim();
            int sp = v.IndexOf(' ');
            if (sp <= 0) return false;
            string scheme = v.Substring(0, sp);
            if (!scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase)) return false;
            string cred = v.Substring(sp + 1).Trim();
            byte[] provided = Encoding.UTF8.GetBytes(cred);
            if (provided.Length != tokenBytes.Length)
            {
                // Compare against the real token anyway so timing does not depend
                // on the length of a wrong credential.
                byte[] dummy = new byte[tokenBytes.Length];
                CryptographicOperations.FixedTimeEquals(dummy, tokenBytes);
                return false;
            }
            return CryptographicOperations.FixedTimeEquals(provided, tokenBytes);
        }

        private static bool ParseQuery(string raw, Dictionary<string, string> into, out string error)
        {
            error = null;
            if (raw.Length == 0) return true;
            string[] pairs = raw.Split('&');
            for (int i = 0; i < pairs.Length; i++)
            {
                string p = pairs[i];
                if (p.Length == 0) continue;
                int eq = p.IndexOf('=');
                string k = eq >= 0 ? p.Substring(0, eq) : p;
                string v = eq >= 0 ? p.Substring(eq + 1) : "";
                string dk, dv;
                if (!TryPercentDecode(k, out dk) || !TryPercentDecode(v, out dv))
                {
                    error = "invalid percent-encoding in query";
                    return false;
                }
                if (dk.Length == 0)
                {
                    error = "empty query key";
                    return false;
                }
                if (!into.ContainsKey(dk)) into[dk] = dv;
            }
            return true;
        }

        private static bool TryPercentDecode(string s, out string decoded)
        {
            decoded = null;
            byte[] bytes = new byte[s.Length];
            int n = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '%')
                {
                    if (i + 2 >= s.Length) return false;
                    int hi = HexVal(s[i + 1]);
                    int lo = HexVal(s[i + 2]);
                    if (hi < 0 || lo < 0) return false;
                    bytes[n++] = (byte)((hi << 4) | lo);
                    i += 2;
                }
                else if (c == '+')
                {
                    bytes[n++] = (byte)' ';
                }
                else if (c < 128)
                {
                    bytes[n++] = (byte)c;
                }
                else
                {
                    return false;
                }
            }
            try
            {
                decoded = Encoding.UTF8.GetString(bytes, 0, n);
                return true;
            }
            catch { return false; }
        }

        private static int HexVal(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        private static int FindHeaderEnd(byte[] buf, int len)
        {
            for (int i = 0; i + 3 < len; i++)
            {
                if (buf[i] == 13 && buf[i + 1] == 10 && buf[i + 2] == 13 && buf[i + 3] == 10)
                    return i;
            }
            return -1;
        }

        // ---- responses -----------------------------------------------------

        internal static string ErrorJson(string code, string message, string field,
            string activeActionId)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                using (Utf8JsonWriter w = new Utf8JsonWriter(ms))
                {
                    w.WriteStartObject();
                    w.WriteBoolean("ok", false);
                    w.WriteStartObject("error");
                    w.WriteString("code", code);
                    w.WriteString("message", message ?? "");
                    if (field != null) w.WriteString("field", field);
                    if (activeActionId != null) w.WriteString("activeActionId", activeActionId);
                    w.WriteEndObject();
                    w.WriteEndObject();
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        private static string ReasonPhrase(int status)
        {
            switch (status)
            {
                case 200: return "OK";
                case 202: return "Accepted";
                case 400: return "Bad Request";
                case 401: return "Unauthorized";
                case 404: return "Not Found";
                case 405: return "Method Not Allowed";
                case 409: return "Conflict";
                case 413: return "Payload Too Large";
                case 415: return "Unsupported Media Type";
                case 422: return "Unprocessable Entity";
                case 500: return "Internal Server Error";
                case 503: return "Service Unavailable";
                default: return "Error";
            }
        }

        internal static void Send(NetworkStream stream, int status, string json,
            string allowHeader = null)
        {
            byte[] body = Encoding.UTF8.GetBytes(json ?? "{}");
            StringBuilder sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(status).Append(' ').Append(ReasonPhrase(status)).Append("\r\n");
            sb.Append("Content-Type: application/json; charset=utf-8\r\n");
            sb.Append("Cache-Control: no-store\r\n");
            sb.Append("X-Content-Type-Options: nosniff\r\n");
            if (!string.IsNullOrEmpty(allowHeader))
                sb.Append("Allow: ").Append(allowHeader).Append("\r\n");
            sb.Append("Content-Length: ").Append(body.Length).Append("\r\n");
            sb.Append("Connection: close\r\n\r\n");
            byte[] head = Encoding.ASCII.GetBytes(sb.ToString());
            stream.Write(head, 0, head.Length);
            stream.Write(body, 0, body.Length);
            stream.Flush();
        }

        internal static void SendError(NetworkStream stream, int status, string code,
            string message, string field, string activeActionId, string allowHeader)
        {
            Send(stream, status, ErrorJson(code, message, field, activeActionId), allowHeader);
        }
    }
}
