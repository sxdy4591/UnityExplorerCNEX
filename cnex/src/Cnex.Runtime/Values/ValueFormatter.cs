using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityExplorer.Cnex.Protocol;
using UnityExplorer.Cnex.Runtime.Inspection;
using UnityExplorer.Cnex.Runtime.Session;

namespace UnityExplorer.Cnex.Runtime.Values
{
    /// <summary>Per-result budget and truncation accumulator.</summary>
    public sealed class ValueContext
    {
        public SessionContext Session;
        public int MaxDepth = 3;
        public int MaxItems = 20;
        public int MaxStringChars = 2000;
        public bool Truncated;
        public string TruncationReason;

        public ValueContext(SessionContext session)
        {
            Session = session;
        }

        public void MarkTruncated(string reason)
        {
            Truncated = true;
            if (string.IsNullOrEmpty(TruncationReason)) TruncationReason = reason;
        }
    }

    /// <summary>
    /// Converts live objects to bounded, model-friendly JSON values: primitives/known structs inline,
    /// collections as bounded previews, and live references as opaque session handles.
    /// </summary>
    public static class ValueFormatter
    {
        public static object Describe(object value, ValueContext context)
        {
            return Describe(value, 0, context);
        }

        private static object Describe(object value, int depth, ValueContext context)
        {
            if (value == null) return null;

            var unityObject = value as UnityEngine.Object;
            if (!ReferenceEquals(unityObject, null))
            {
                if (unityObject == null) return null; // destroyed native object
                return Reference(unityObject, unityObject.GetType(), context);
            }

            if (value is string) return ClipString((string)value, context);
            if (value is char) return value.ToString();
            if (value is bool) return value;
            if (value is byte || value is sbyte || value is short || value is ushort ||
                value is int || value is uint || value is long || value is ulong ||
                value is float || value is double || value is decimal)
                return value;

            var type = value.GetType();
            if (type.IsEnum)
            {
                var e = new JsonObject()
                    .Set("$type", TypeIndex.MakeId(type))
                    .Set("name", value.ToString());
                try { e.Set("numeric", Convert.ToInt64(value, CultureInfo.InvariantCulture)); } catch { }
                return e;
            }
            if (value is DateTime)
                return ((DateTime)value).ToString("o", CultureInfo.InvariantCulture);
            if (value is Type)
            {
                var t = (Type)value;
                return new JsonObject()
                    .Set("$type", "System.Type")
                    .Set("typeId", TypeIndex.MakeId(t))
                    .Set("fullName", t.FullName ?? t.Name);
            }

            if (value is Vector2) { var v = (Vector2)value; return Json.Obj("$type", "UnityEngine.Vector2", "x", v.x, "y", v.y); }
            if (value is Vector3) { var v = (Vector3)value; return Json.Obj("$type", "UnityEngine.Vector3", "x", v.x, "y", v.y, "z", v.z); }
            if (value is Vector4) { var v = (Vector4)value; return Json.Obj("$type", "UnityEngine.Vector4", "x", v.x, "y", v.y, "z", v.z, "w", v.w); }
            if (value is Quaternion) { var v = (Quaternion)value; return Json.Obj("$type", "UnityEngine.Quaternion", "x", v.x, "y", v.y, "z", v.z, "w", v.w); }
            if (value is Color) { var v = (Color)value; return Json.Obj("$type", "UnityEngine.Color", "r", v.r, "g", v.g, "b", v.b, "a", v.a); }
            if (value is Color32) { var v = (Color32)value; return Json.Obj("$type", "UnityEngine.Color32", "r", (int)v.r, "g", (int)v.g, "b", (int)v.b, "a", (int)v.a); }
            if (value is Rect) { var v = (Rect)value; return Json.Obj("$type", "UnityEngine.Rect", "x", v.x, "y", v.y, "width", v.width, "height", v.height); }
            if (value is Bounds) { var v = (Bounds)value; return Json.Obj("$type", "UnityEngine.Bounds", "center", Describe(v.center, depth + 1, context), "size", Describe(v.size, depth + 1, context)); }
            if (type.IsValueType)
            {
                return new JsonObject()
                    .Set("$type", TypeIndex.MakeId(type))
                    .Set("text", ClipString(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty, context));
            }

            var dictionary = value as IDictionary;
            if (dictionary != null)
            {
                if (depth >= context.MaxDepth) return Reference(value, type, context);
                var preview = new JsonObject()
                    .Set("$type", TypeIndex.MakeId(type))
                    .Set("count", dictionary.Count)
                    .Set("entries", new JsonArray());
                var entries = (JsonArray)preview["entries"];
                int added = 0;
                foreach (DictionaryEntry item in dictionary)
                {
                    if (added >= context.MaxItems)
                    {
                        context.MarkTruncated("字典/键值集合超过 " + context.MaxItems + " 项");
                        preview.Set("truncated", true);
                        break;
                    }
                    entries.Add(new JsonObject()
                        .Set("key", Describe(item.Key, depth + 1, context))
                        .Set("value", Describe(item.Value, depth + 1, context)));
                    added++;
                }
                return preview;
            }

            var list = value as IList;
            if (list != null)
            {
                if (depth >= context.MaxDepth) return Reference(value, type, context);
                var preview = new JsonObject()
                    .Set("$type", TypeIndex.MakeId(type))
                    .Set("count", list.Count)
                    .Set("items", new JsonArray());
                var items = (JsonArray)preview["items"];
                int count = Math.Min(list.Count, context.MaxItems);
                for (int i = 0; i < count; i++)
                    items.Add(Describe(list[i], depth + 1, context));
                if (list.Count > count)
                {
                    context.MarkTruncated("集合元素超过 " + context.MaxItems + " 项");
                    preview.Set("truncated", true);
                }
                return preview;
            }

            // Other enumerables are not enumerated implicitly: custom iterators can execute game code or never end.
            return Reference(value, type, context);
        }

        private static JsonObject Reference(object target, Type type, ValueContext context)
        {
            var obj = new JsonObject()
                .Set("$ref", context.Session.Handles.GetOrCreate(target))
                .Set("type", TypeIndex.MakeId(type))
                .Set("typeName", type.FullName ?? type.Name);
            var go = target as GameObject;
            if (go != null) obj.Set("name", go.name);
            else
            {
                var component = target as Component;
                if (component != null) obj.Set("name", component.name);
                else
                {
                    var unityObject = target as UnityEngine.Object;
                    if (!ReferenceEquals(unityObject, null) && unityObject != null) obj.Set("name", unityObject.name);
                }
            }
            if (target is IEnumerable && !(target is string) && !(target is IList) && !(target is IDictionary))
                obj.Set("note", "该可枚举对象不自动展开，可使用 cnex_eval_csharp 显式枚举。");
            return obj;
        }

        private static string ClipString(string value, ValueContext context)
        {
            if (value == null) return null;
            if (value.Length <= context.MaxStringChars) return value;
            context.MarkTruncated("字符串超过 " + context.MaxStringChars + " 字符");
            return value.Substring(0, context.MaxStringChars) + "…";
        }

        public static string DescribeTypeName(Type type)
        {
            return type.FullName ?? type.Name;
        }

        public static string GetTransformPath(Transform transform)
        {
            if (transform == null) return string.Empty;
            var parts = new List<string>();
            Transform current = transform;
            int guard = 0;
            while (current != null && guard++ < 256)
            {
                parts.Add(current.gameObject.name);
                current = current.parent;
            }
            parts.Reverse();
            return "/" + string.Join("/", parts.ToArray());
        }

        public static string GetGameObjectPath(GameObject gameObject)
        {
            if (gameObject == null) return string.Empty;
            return GetTransformPath(gameObject.transform);
        }
    }
}
