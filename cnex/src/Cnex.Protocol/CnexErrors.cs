namespace UnityExplorer.Cnex.Protocol
{
    /// <summary>Stable error codes shared by the game runtime, CLI and MCP adapter.</summary>
    public static class CnexErrorCodes
    {
        public const string InvalidArgument = "invalid_argument";
        public const string NotFound = "not_found";
        public const string StaleHandle = "stale_handle";
        public const string NotReady = "not_ready";
        public const string Unsupported = "unsupported";
        public const string Busy = "busy";
        public const string Throttled = "throttled";
        public const string Timeout = "timeout";
        public const string Cancelled = "cancelled";
        public const string CompileError = "compile_error";
        public const string RuntimeException = "runtime_exception";
        public const string PermissionDenied = "permission_denied";
        public const string ProtocolError = "protocol_error";
    }
}
