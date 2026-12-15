using UnityExplorer.Cnex.Protocol;

namespace UnityExplorer.Cnex.Runtime.Tools
{
    public static class Schemas
    {
        public static JsonObject Object(JsonObject properties, params string[] required)
        {
            var schema = new JsonObject()
                .Set("type", "object")
                .Set("properties", properties ?? new JsonObject())
                .Set("additionalProperties", false);
            if (required != null && required.Length > 0)
                schema.Set("required", Json.Arr((object[])required));
            return schema;
        }

        public static JsonObject Prop(string type, string description)
        {
            return new JsonObject().Set("type", type).Set("description", description);
        }

        public static JsonObject StringProp(string description)
        {
            return Prop("string", description);
        }

        public static JsonObject IntProp(string description)
        {
            return Prop("integer", description);
        }

        public static JsonObject BoolProp(string description)
        {
            return Prop("boolean", description);
        }

        public static JsonObject ArrayProp(string description, JsonObject items)
        {
            return new JsonObject().Set("type", "array").Set("description", description).Set("items", items);
        }

        public static JsonObject ObjectProp(string description, JsonObject properties)
        {
            return new JsonObject().Set("type", "object").Set("description", description).Set("properties", properties ?? new JsonObject());
        }

        public static JsonObject WithEnum(JsonObject prop, params string[] values)
        {
            prop.Set("enum", Json.Arr((object[])values));
            return prop;
        }
    }
}
