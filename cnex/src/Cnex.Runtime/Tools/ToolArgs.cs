using System;
using UnityExplorer.Cnex.Protocol;

namespace UnityExplorer.Cnex.Runtime.Tools
{
    public static class ToolArgs
    {
        public static string String(JsonObject args, string key, bool required, string fallback = null)
        {
            object value;
            if (!Json.TryGet(args, key, out value) || value == null)
            {
                if (required) throw CnexToolException.InvalidArgument("缺少必需参数 '" + key + "'。");
                return fallback;
            }
            var s = value as string;
            if (s == null) throw CnexToolException.InvalidArgument("参数 '" + key + "' 必须是字符串。");
            return s;
        }

        public static bool Bool(JsonObject args, string key, bool fallback)
        {
            object value;
            if (!Json.TryGet(args, key, out value) || value == null) return fallback;
            if (!(value is bool)) throw CnexToolException.InvalidArgument("参数 '" + key + "' 必须是布尔值。");
            return (bool)value;
        }

        public static int Int(JsonObject args, string key, int fallback, int min, int max)
        {
            object value;
            if (!Json.TryGet(args, key, out value) || value == null) return fallback;
            long l;
            if (value is long) l = (long)value;
            else if (value is int) l = (int)value;
            else if (value is double)
            {
                double d = (double)value;
                if (Math.Floor(d) != d || d < long.MinValue || d > long.MaxValue)
                    throw CnexToolException.InvalidArgument("参数 '" + key + "' 必须是整数。");
                l = (long)d;
            }
            else throw CnexToolException.InvalidArgument("参数 '" + key + "' 必须是整数。");

            if (l < min || l > max)
                throw CnexToolException.InvalidArgument("参数 '" + key + "' 必须在 " + min + " 到 " + max + " 之间。");
            return (int)l;
        }

        public static long Long(JsonObject args, string key, long fallback, long min, long max)
        {
            object value;
            if (!Json.TryGet(args, key, out value) || value == null) return fallback;
            long l;
            if (value is long) l = (long)value;
            else if (value is int) l = (int)value;
            else if (value is double)
            {
                double d = (double)value;
                if (Math.Floor(d) != d || d < long.MinValue || d > long.MaxValue)
                    throw CnexToolException.InvalidArgument("参数 '" + key + "' 必须是整数。");
                l = (long)d;
            }
            else throw CnexToolException.InvalidArgument("参数 '" + key + "' 必须是整数。");
            if (l < min || l > max)
                throw CnexToolException.InvalidArgument("参数 '" + key + "' 必须在 " + min + " 到 " + max + " 之间。");
            return l;
        }

        public static JsonArray Array(JsonObject args, string key, bool required)
        {
            object value;
            if (!Json.TryGet(args, key, out value) || value == null)
            {
                if (required) throw CnexToolException.InvalidArgument("缺少必需参数 '" + key + "'。");
                return null;
            }
            var arr = value as JsonArray;
            if (arr == null) throw CnexToolException.InvalidArgument("参数 '" + key + "' 必须是数组。");
            return arr;
        }

        public static JsonObject Object(JsonObject args, string key, bool required)
        {
            object value;
            if (!Json.TryGet(args, key, out value) || value == null)
            {
                if (required) throw CnexToolException.InvalidArgument("缺少必需参数 '" + key + "'。");
                return null;
            }
            var obj = value as JsonObject;
            if (obj == null) throw CnexToolException.InvalidArgument("参数 '" + key + "' 必须是对象。");
            return obj;
        }

        public static object Raw(JsonObject args, string key, bool required)
        {
            object value;
            if (!Json.TryGet(args, key, out value) || value == null)
            {
                if (required) throw CnexToolException.InvalidArgument("缺少必需参数 '" + key + "'。");
                return null;
            }
            return value;
        }

        public static string Cursor(JsonObject args, string key = "cursor")
        {
            string cursor = String(args, key, false, null);
            if (string.IsNullOrEmpty(cursor)) return null;
            int offset;
            if (!int.TryParse(cursor, out offset) || offset < 0)
                throw CnexToolException.InvalidArgument("参数 'cursor' 必须是本服务返回的分页游标。");
            return cursor;
        }

        public static int Offset(JsonObject args)
        {
            string cursor = Cursor(args);
            return cursor == null ? 0 : int.Parse(cursor);
        }
    }
}
