using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace UnityExplorer.Cnex.Bridge
{
    public static class BridgeJson
    {
        public static readonly JsonSerializerOptions Compact = new()
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            WriteIndented = false,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        };

        public static readonly JsonSerializerOptions Pretty = new()
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            WriteIndented = true,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        };

        public static string Serialize(JsonNode? node, bool pretty = false)
        {
            return node == null ? "null" : node.ToJsonString(pretty ? Pretty : Compact);
        }
    }
}
