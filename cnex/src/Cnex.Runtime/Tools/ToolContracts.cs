using System;
using UnityExplorer.Cnex.Protocol;

namespace UnityExplorer.Cnex.Runtime.Tools
{
    public delegate ToolResult ToolHandler(ToolCallContext context, JsonObject arguments);

    /// <summary>Immutable tool contract. The game-side registry is the single source of truth.</summary>
    public sealed class ToolDescriptor
    {
        public string Name { get; private set; }
        public string Title { get; private set; }
        public string Description { get; private set; }
        public string Version { get; private set; }
        public JsonObject InputSchema { get; private set; }
        public JsonObject OutputSchema { get; private set; }
        public bool ExecutesGameCode { get; private set; }
        public bool MutatesState { get; private set; }
        public int DefaultTimeoutMs { get; private set; }
        public int MaxTimeoutMs { get; private set; }
        public ToolHandler Handler { get; private set; }

        public ToolDescriptor(
            string name,
            string title,
            string description,
            JsonObject inputSchema,
            ToolHandler handler,
            bool executesGameCode = false,
            int defaultTimeoutMs = 15000,
            int maxTimeoutMs = 60000,
            string version = "1.0",
            JsonObject outputSchema = null,
            bool mutatesState = false)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("工具名不能为空。", "name");
            if (handler == null) throw new ArgumentNullException("handler");
            Name = name;
            Title = title ?? name;
            Description = description ?? string.Empty;
            Version = version;
            InputSchema = inputSchema ?? Schemas.Object(null);
            OutputSchema = outputSchema ?? Schemas.Object(null);
            Handler = handler;
            ExecutesGameCode = executesGameCode;
            MutatesState = mutatesState;
            DefaultTimeoutMs = defaultTimeoutMs;
            MaxTimeoutMs = Math.Max(defaultTimeoutMs, maxTimeoutMs);
        }

        public JsonObject ToJson()
        {
            return new JsonObject()
                .Set("name", Name)
                .Set("version", Version)
                .Set("title", Title)
                .Set("description", Description)
                .Set("inputSchema", InputSchema)
                .Set("outputSchema", OutputSchema)
                .Set("executesGameCode", ExecutesGameCode)
                .Set("mutatesState", MutatesState)
                .Set("defaultTimeoutMs", DefaultTimeoutMs)
                .Set("maxTimeoutMs", MaxTimeoutMs);
        }
    }

    public sealed class ToolCallContext
    {
        public CnexHost Host { get; private set; }
        public Session.SessionContext Session { get; private set; }
        public ToolDescriptor Descriptor { get; private set; }
        public long RequestId { get; private set; }

        public ToolCallContext(CnexHost host, Session.SessionContext session, ToolDescriptor descriptor, long requestId)
        {
            Host = host;
            Session = session;
            Descriptor = descriptor;
            RequestId = requestId;
        }
    }

    public sealed class ToolResult
    {
        public bool Ok { get; private set; }
        public object Data { get; private set; }
        public JsonObject Error { get; private set; }
        public JsonObject Meta { get; private set; }

        private ToolResult(bool ok, object data, JsonObject error, JsonObject meta)
        {
            Ok = ok;
            Data = data;
            Error = error;
            Meta = meta ?? new JsonObject();
        }

        public static ToolResult Success(object data)
        {
            return new ToolResult(true, data, null, new JsonObject());
        }

        public static ToolResult Success(object data, JsonObject meta)
        {
            return new ToolResult(true, data, null, meta);
        }

        public static ToolResult Failure(string code, string message, object detail = null, bool retryable = false)
        {
            var error = new JsonObject()
                .Set("code", code)
                .Set("message", message)
                .Set("retryable", retryable);
            if (detail != null) error.Set("detail", detail);
            return new ToolResult(false, null, error, new JsonObject());
        }

        public ToolResult With(string key, object value)
        {
            Meta[key] = value;
            return this;
        }

        public ToolResult WithMeta(JsonObject extra)
        {
            if (extra != null)
            {
                foreach (var pair in extra) Meta[pair.Key] = pair.Value;
            }
            return this;
        }
    }

    public sealed class CnexToolException : Exception
    {
        public string Code { get; private set; }
        public object Detail { get; private set; }
        public bool Retryable { get; private set; }

        public CnexToolException(string code, string message, object detail = null, bool retryable = false)
            : base(message)
        {
            Code = code;
            Detail = detail;
            Retryable = retryable;
        }

        public static CnexToolException InvalidArgument(string message, object detail = null)
        {
            return new CnexToolException(CnexErrorCodes.InvalidArgument, message, detail);
        }

        public static CnexToolException NotFound(string message, object detail = null)
        {
            return new CnexToolException(CnexErrorCodes.NotFound, message, detail);
        }

        public static CnexToolException Unsupported(string message, object detail = null)
        {
            return new CnexToolException(CnexErrorCodes.Unsupported, message, detail);
        }

        public static CnexToolException StaleHandle(string message, object detail = null)
        {
            return new CnexToolException(CnexErrorCodes.StaleHandle, message, detail);
        }

        public static CnexToolException PermissionDenied(string message, object detail = null)
        {
            return new CnexToolException(CnexErrorCodes.PermissionDenied, message, detail);
        }
    }
}
