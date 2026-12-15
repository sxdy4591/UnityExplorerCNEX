using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using UnityExplorer.Cnex.Protocol;
using UnityExplorer.Cnex.Runtime.Session;
using UnityExplorer.Cnex.Runtime.Tools;

namespace UnityExplorer.Cnex.Runtime.Transport
{
    /// <summary>
    /// Minimal loopback gateway. Transport is a length-prefixed JSON frame over 127.0.0.1 only.
    /// Network threads never touch Unity objects: tool calls are handed to the main-thread dispatcher.
    /// </summary>
    public sealed class GatewayServer : IDisposable
    {
        private const int HelloFrameLimit = 16 * 1024;
        private readonly CnexHost host;
        private readonly object clientsGate = new object();
        private readonly List<TcpClient> clients = new List<TcpClient>();
        private TcpListener listener;
        private Thread acceptThread;
        private volatile bool running;
        private string discoveryPath;

        public int Port { get; private set; }
        public string Token { get; private set; }
        public string DiscoveryPath { get { return discoveryPath; } }

        public GatewayServer(CnexHost host)
        {
            this.host = host;
        }

        public void Start()
        {
            Token = GenerateToken();
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start(16);
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            try
            {
                discoveryPath = GatewayDiscovery.Write(host.Options.DataDirectory, Port, Token);
            }
            catch
            {
                listener.Stop();
                throw;
            }
            running = true;
            acceptThread = new Thread(AcceptLoop);
            acceptThread.IsBackground = true;
            acceptThread.Name = "CNEX-Gateway-Accept";
            acceptThread.Start();
        }

        private static string GenerateToken()
        {
            byte[] bytes = new byte[32];
            var rng = new RNGCryptoServiceProvider();
            rng.GetBytes(bytes);
            return Convert.ToBase64String(bytes);
        }

        private void AcceptLoop()
        {
            while (running)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch (ObjectDisposedException) { break; }
                catch (SocketException)
                {
                    if (!running) break;
                    continue;
                }
                catch (Exception ex)
                {
                    if (running) host.LogWarning("CNEX 网关接受连接失败：" + ex.Message);
                    continue;
                }

                try
                {
                    client.NoDelay = true;
                    lock (clientsGate) clients.Add(client);
                    var worker = new Thread(delegate() { HandleClient(client); });
                    worker.IsBackground = true;
                    worker.Name = "CNEX-Gateway-Client";
                    worker.Start();
                }
                catch
                {
                    try { client.Close(); } catch { }
                }
            }
        }

        private void HandleClient(TcpClient client)
        {
            NetworkStream stream = null;
            try
            {
                stream = client.GetStream();
                stream.ReadTimeout = 15000;
                stream.WriteTimeout = 15000;
                string helloText = FrameCodec.ReadFrame(stream, HelloFrameLimit);
                if (helloText == null) return;

                JsonObject hello;
                try { hello = Json.Parse(helloText, 32) as JsonObject; }
                catch (Exception ex) { WriteHelloError(stream, CnexErrorCodes.ProtocolError, "握手帧不是有效 JSON：" + ex.Message); return; }
                if (hello == null || Json.GetString(hello, "type", null) != "hello")
                {
                    WriteHelloError(stream, CnexErrorCodes.ProtocolError, "第一帧必须是 hello 握手。");
                    return;
                }

                int protocol;
                try { protocol = Json.GetInt(hello, "protocol", -1); }
                catch { protocol = -1; }
                if (protocol != FrameCodec.ProtocolVersion)
                {
                    WriteHelloError(stream, CnexErrorCodes.Unsupported,
                        "协议版本不兼容：本服务支持 " + FrameCodec.ProtocolVersion + "，收到 " + protocol + "。");
                    return;
                }

                string suppliedToken = Json.GetString(hello, "token", null);
                if (!FixedTimeEquals(suppliedToken, Token))
                {
                    WriteHelloError(stream, CnexErrorCodes.PermissionDenied, "令牌认证失败。请重新读取游戏进程的发现文件。");
                    return;
                }

                SessionContext session = host.Sessions.OpenOrResume(Json.GetString(hello, "sessionId", null));
                var helloResponse = new JsonObject()
                    .Set("type", "hello")
                    .Set("ok", true)
                    .Set("protocol", FrameCodec.ProtocolVersion)
                    .Set("sessionId", session.Id)
                    .Set("paused", host.Policy.Paused)
                    .Set("allowExperiments", host.Policy.AllowExperiments)
                    .Set("server", new JsonObject()
                        .Set("name", "UnityExplorer CNEX Runtime")
                        .Set("version", CnexHost.Version)
                        .Set("protocol", FrameCodec.ProtocolVersion));
                FrameCodec.WriteFrame(stream, Json.Serialize(helloResponse));
                stream.ReadTimeout = -1;

                while (running)
                {
                    string frame;
                    try { frame = FrameCodec.ReadFrame(stream, FrameCodec.MaxFrameBytes); }
                    catch (EndOfStreamException) { break; }
                    catch (InvalidDataException ex)
                    {
                        WriteProtocolError(stream, null, CnexErrorCodes.ProtocolError, "协议帧无效：" + ex.Message);
                        break;
                    }
                    if (frame == null) break;

                    JsonObject request;
                    try { request = Json.Parse(frame, 32) as JsonObject; }
                    catch (Exception ex)
                    {
                        WriteProtocolError(stream, null, CnexErrorCodes.ProtocolError, "请求不是有效 JSON：" + ex.Message);
                        break;
                    }
                    if (request == null)
                    {
                        WriteProtocolError(stream, null, CnexErrorCodes.ProtocolError, "请求必须是 JSON 对象。");
                        break;
                    }

                    object id = null;
                    Json.TryGet(request, "id", out id);
                    bool validId = id is long || id is int;
                    if (!validId)
                    {
                        WriteProtocolError(stream, null, CnexErrorCodes.InvalidArgument, "请求 id 必须是整数。");
                        break;
                    }
                    long numericId = id is long ? (long)id : (int)id;
                    JsonObject response;
                    try
                    {
                        response = ProcessRequest(session, request, numericId);
                    }
                    catch (Exception ex)
                    {
                        var failure = ToolResult.Failure(CnexErrorCodes.ProtocolError, "网关处理请求失败：" + ex.Message,
                            MainThreadDispatcher.ExceptionDetail(ex));
                        response = BuildResponse(id, failure);
                    }
                    FrameCodec.WriteFrame(stream, Json.Serialize(response));
                }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (SocketException) { }
            catch (Exception ex)
            {
                if (running) host.LogWarning("CNEX 网关客户端异常：" + ex.GetType().Name + "：" + ex.Message);
            }
            finally
            {
                try { client.Close(); } catch { }
                lock (clientsGate) clients.Remove(client);
            }
        }

        private JsonObject ProcessRequest(SessionContext session, JsonObject request, long numericId)
        {
            object rawId;
            Json.TryGet(request, "id", out rawId);
            string type = Json.GetString(request, "type", null);
            if (type != "request")
            {
                return BuildResponse(rawId, ToolResult.Failure(CnexErrorCodes.ProtocolError, "帧的 type 必须是 request。"));
            }
            string method = Json.GetString(request, "method", null);
            JsonObject p;
            try { p = Json.GetObject(request, "params", false) ?? new JsonObject(); }
            catch (FormatException ex)
            {
                return BuildResponse(rawId, ToolResult.Failure(CnexErrorCodes.InvalidArgument, ex.Message));
            }

            host.Sessions.Touch(session);
            ToolResult outcome;
            if (method == "ping")
            {
                outcome = ToolResult.Success(new JsonObject()
                    .Set("pong", true)
                    .Set("sessionId", session.Id)
                    .Set("paused", host.Policy.Paused)
                    .Set("allowExperiments", host.Policy.AllowExperiments)
                    .Set("protocol", FrameCodec.ProtocolVersion));
            }
            else if (method == "tools.list")
            {
                var tools = host.Tools.GetDescriptorJson(host.Policy.AllowExperiments);
                outcome = ToolResult.Success(new JsonObject().Set("tools", tools))
                    .With("paused", host.Policy.Paused)
                    .With("allowExperiments", host.Policy.AllowExperiments)
                    .With("count", tools.Count);
            }
            else if (method == "session.setPaused")
            {
                bool paused;
                try { paused = Json.GetBool(p, "paused", host.Policy.Paused); }
                catch (FormatException ex) { return BuildResponse(rawId, ToolResult.Failure(CnexErrorCodes.InvalidArgument, ex.Message)); }
                host.SetPaused(paused);
                outcome = ToolResult.Success(new JsonObject().Set("paused", host.Policy.Paused));
            }
            else if (method == "tools.call")
            {
                outcome = HandleToolCall(session, p, numericId);
            }
            else
            {
                outcome = ToolResult.Failure(CnexErrorCodes.InvalidArgument, "未知 RPC 方法：" + (method ?? "<null>") + "。支持 ping、tools.list、tools.call。");
            }
            return BuildResponse(rawId, outcome);
        }

        private ToolResult HandleToolCall(SessionContext session, JsonObject p, long numericId)
        {
            string name = Json.GetString(p, "name", null);
            ToolDescriptor descriptor = host.Tools.Find(name);
            if (descriptor == null)
                return ToolResult.Failure(CnexErrorCodes.InvalidArgument, "未知工具：" + (name ?? "<null>") + "。请先调用 tools.list。");
            JsonObject arguments;
            try { arguments = Json.GetObject(p, "arguments", false) ?? new JsonObject(); }
            catch (FormatException ex) { return ToolResult.Failure(CnexErrorCodes.InvalidArgument, ex.Message); }

            int timeoutMs = descriptor.DefaultTimeoutMs;
            if (p.ContainsKey("timeoutMs") && p["timeoutMs"] != null)
            {
                try { timeoutMs = ToolArgs.Int(p, "timeoutMs", timeoutMs, 100, descriptor.MaxTimeoutMs); }
                catch (CnexToolException ex) { return ToolResult.Failure(ex.Code, ex.Message, ex.Detail, ex.Retryable); }
            }
            return host.Dispatcher.InvokeBlocking(session, descriptor, arguments, numericId, timeoutMs);
        }

        private static JsonObject BuildResponse(object id, ToolResult result)
        {
            var response = new JsonObject()
                .Set("type", "response")
                .Set("id", id)
                .Set("ok", result.Ok);
            if (result.Ok) response.Set("data", result.Data);
            else response.Set("error", result.Error);
            if (result.Meta != null && result.Meta.Count > 0) response.Set("meta", result.Meta);
            return response;
        }

        private static void WriteProtocolError(NetworkStream stream, object id, string code, string message)
        {
            try
            {
                var result = ToolResult.Failure(code, message);
                FrameCodec.WriteFrame(stream, Json.Serialize(BuildResponse(id, result)));
            }
            catch { }
        }

        private static void WriteHelloError(NetworkStream stream, string code, string message)
        {
            try
            {
                var obj = new JsonObject()
                    .Set("type", "hello")
                    .Set("ok", false)
                    .Set("error", new JsonObject().Set("code", code).Set("message", message).Set("retryable", false));
                FrameCodec.WriteFrame(stream, Json.Serialize(obj));
            }
            catch { }
        }

        private static bool FixedTimeEquals(string supplied, string expected)
        {
            if (supplied == null || expected == null) return false;
            byte[] a = Encoding.UTF8.GetBytes(supplied);
            byte[] b = Encoding.UTF8.GetBytes(expected);
            int diff = a.Length ^ b.Length;
            int max = Math.Max(a.Length, b.Length);
            for (int i = 0; i < max; i++)
            {
                byte x = i < a.Length ? a[i] : (byte)0;
                byte y = i < b.Length ? b[i] : (byte)0;
                diff |= x ^ y;
            }
            return diff == 0;
        }

        public void Stop()
        {
            if (!running && listener == null) return;
            running = false;
            try { if (listener != null) listener.Stop(); } catch { }
            List<TcpClient> copy;
            lock (clientsGate)
            {
                copy = new List<TcpClient>(clients);
                clients.Clear();
            }
            for (int i = 0; i < copy.Count; i++) { try { copy[i].Close(); } catch { } }
            if (acceptThread != null && acceptThread.IsAlive) { try { acceptThread.Join(1000); } catch { } }
            listener = null;
            acceptThread = null;
            if (!string.IsNullOrEmpty(discoveryPath)) GatewayDiscovery.Delete(discoveryPath, Token);
            discoveryPath = null;
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
