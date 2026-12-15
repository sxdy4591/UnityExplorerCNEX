using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityExplorer.Cnex.Protocol;
using UnityExplorer.Cnex.Runtime.Tools;

namespace UnityExplorer.Cnex.Runtime.Values
{
    /// <summary>Converts JSON tool arguments into CLR values for reflection invocation and member writes.</summary>
    public static class ValueConverter
    {
        public static object Convert(object node, Type targetType, Session.SessionContext session, string path = "value")
        {
            if (targetType == null) throw new ArgumentNullException("targetType");

            Type nullable = Nullable.GetUnderlyingType(targetType);
            if (nullable != null)
            {
                if (node == null) return null;
                targetType = nullable;
            }

            if (node == null)
            {
                if (targetType.IsValueType) throw Invalid(path, "不能把 null 转换为值类型 " + targetType.FullName + "。");
                return null;
            }

            if (targetType == typeof(object))
                return ConvertUntyped(node, session, path);

            if (targetType == typeof(string))
            {
                var s = node as string;
                if (s == null) throw Invalid(path, "需要字符串。");
                return s;
            }
            if (targetType == typeof(char))
            {
                var s = node as string;
                if (s == null || s.Length != 1) throw Invalid(path, "需要一个字符的字符串。");
                return s[0];
            }
            if (targetType == typeof(bool))
            {
                if (node is bool) return node;
                throw Invalid(path, "需要布尔值。");
            }
            if (targetType.IsEnum)
            {
                if (node is string)
                {
                    try { return Enum.Parse(targetType, (string)node, true); }
                    catch { throw Invalid(path, "枚举 '" + targetType.FullName + "' 不接受值 '" + node + "'。"); }
                }
                if (IsInteger(node))
                {
                    long numeric = ToInt64(node);
                    try { return Enum.ToObject(targetType, numeric); }
                    catch { throw Invalid(path, "无法把数字转换为枚举 " + targetType.FullName + "。"); }
                }
                throw Invalid(path, "枚举 " + targetType.FullName + " 需要名称字符串或整数。");
            }

            if (IsNumericType(targetType))
                return ConvertNumber(node, targetType, path);

            if (targetType == typeof(Vector2)) return ReadVector2(node, path);
            if (targetType == typeof(Vector3)) return ReadVector3(node, path);
            if (targetType == typeof(Vector4)) return ReadVector4(node, path);
            if (targetType == typeof(Quaternion)) return ReadQuaternion(node, path);
            if (targetType == typeof(Color)) return ReadColor(node, path);
            if (targetType == typeof(Color32)) return ReadColor32(node, path);
            if (targetType == typeof(Rect)) return ReadRect(node, path);
            if (targetType == typeof(Bounds)) return ReadBounds(node, path, session);

            if (targetType.IsArray)
            {
                var arrNode = node as JsonArray;
                if (arrNode == null) throw Invalid(path, "需要 JSON 数组。");
                Type elementType = targetType.GetElementType();
                Array arr = Array.CreateInstance(elementType, arrNode.Count);
                for (int i = 0; i < arrNode.Count; i++)
                    arr.SetValue(Convert(arrNode[i], elementType, session, path + "[" + i + "]"), i);
                return arr;
            }
            if (targetType.IsGenericType && targetType.GetGenericTypeDefinition() == typeof(List<>))
            {
                var arrNode = node as JsonArray;
                if (arrNode == null) throw Invalid(path, "需要 JSON 数组。");
                Type elementType = targetType.GetGenericArguments()[0];
                var list = (IList)Activator.CreateInstance(targetType);
                for (int i = 0; i < arrNode.Count; i++)
                    list.Add(Convert(arrNode[i], elementType, session, path + "[" + i + "]"));
                return list;
            }

            // Reference values must already be live runtime objects referenced by an opaque session handle.
            var objNode = node as JsonObject;
            if (objNode != null)
            {
                string handle = Json.GetString(objNode, "$ref", null);
                if (!string.IsNullOrEmpty(handle))
                {
                    object target = session.Handles.Resolve(handle);
                    if (target == null || !targetType.IsInstanceOfType(target))
                        throw Invalid(path, "句柄 " + handle + " 的类型与目标类型 " + targetType.FullName + " 不兼容。");
                    return target;
                }
            }
            throw Invalid(path, "引用类型 " + targetType.FullName + " 需要句柄参数 {\"$ref\":\"o_...\"}。");
        }

        private static object ConvertUntyped(object node, Session.SessionContext session, string path)
        {
            var objNode = node as JsonObject;
            if (objNode != null)
            {
                string handle = Json.GetString(objNode, "$ref", null);
                if (!string.IsNullOrEmpty(handle)) return session.Handles.Resolve(handle);
                var copy = new JsonObject();
                foreach (var pair in objNode) copy[pair.Key] = ConvertUntyped(pair.Value, session, path + "." + pair.Key);
                return copy;
            }
            var arrNode = node as JsonArray;
            if (arrNode != null)
            {
                var list = new List<object>();
                for (int i = 0; i < arrNode.Count; i++)
                    list.Add(ConvertUntyped(arrNode[i], session, path + "[" + i + "]"));
                return list;
            }
            return node;
        }

        private static bool IsNumericType(Type type)
        {
            return type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort) ||
                   type == typeof(int) || type == typeof(uint) || type == typeof(long) || type == typeof(ulong) ||
                   type == typeof(float) || type == typeof(double) || type == typeof(decimal);
        }

        private static bool IsInteger(object node)
        {
            return node is long || node is int || node is double || node is float || node is decimal;
        }

        private static long ToInt64(object node)
        {
            if (node is long) return (long)node;
            if (node is int) return (int)node;
            if (node is double)
            {
                double d = (double)node;
                if (Math.Floor(d) != d || d < long.MinValue || d > long.MaxValue)
                    throw new FormatException("不是整数");
                return (long)d;
            }
            throw new FormatException("不是整数");
        }

        private static object ConvertNumber(object node, Type targetType, string path)
        {
            if (!(node is long || node is int || node is double || node is float || node is decimal))
                throw Invalid(path, "需要数字，但收到 " + (node == null ? "null" : node.GetType().Name) + "。");

            try
            {
                if (targetType == typeof(float) || targetType == typeof(double) || targetType == typeof(decimal))
                {
                    return System.Convert.ChangeType(node, targetType, CultureInfo.InvariantCulture);
                }

                long value;
                if (node is long) value = (long)node;
                else if (node is double)
                {
                    double d = (double)node;
                    if (Math.Floor(d) != d) throw new FormatException("目标为整数类型但收到小数");
                    if (d < long.MinValue || d > long.MaxValue) throw new OverflowException();
                    value = (long)d;
                }
                else value = ToInt64(node);

                if (targetType == typeof(byte)) { if (value < byte.MinValue || value > byte.MaxValue) throw new OverflowException(); return (byte)value; }
                if (targetType == typeof(sbyte)) { if (value < sbyte.MinValue || value > sbyte.MaxValue) throw new OverflowException(); return (sbyte)value; }
                if (targetType == typeof(short)) { if (value < short.MinValue || value > short.MaxValue) throw new OverflowException(); return (short)value; }
                if (targetType == typeof(ushort)) { if (value < ushort.MinValue || value > ushort.MaxValue) throw new OverflowException(); return (ushort)value; }
                if (targetType == typeof(int)) { if (value < int.MinValue || value > int.MaxValue) throw new OverflowException(); return (int)value; }
                if (targetType == typeof(uint)) { if (value < uint.MinValue || value > uint.MaxValue) throw new OverflowException(); return (uint)value; }
                if (targetType == typeof(long)) return value;
                if (targetType == typeof(ulong)) { if (value < 0) throw new OverflowException(); return (ulong)value; }
                if (targetType == typeof(decimal)) return (decimal)value;
            }
            catch (Exception ex)
            {
                if (ex is CnexToolException) throw;
                throw Invalid(path, "数字无法转换为 " + targetType.FullName + "。");
            }
            throw Invalid(path, "不支持的数值类型 " + targetType.FullName + "。");
        }

        private static JsonObject NeedObject(object node, string path)
        {
            var obj = node as JsonObject;
            if (obj == null) throw Invalid(path, "需要对象 {\"x\":...,\"y\":...}。");
            return obj;
        }

        private static float ReadFloat(JsonObject obj, string field, string path)
        {
            object v;
            if (!obj.TryGetValue(field, out v) || v == null)
                throw Invalid(path, "缺少字段 '" + field + "'。");
            if (!(v is long || v is double || v is float || v is decimal || v is int))
                throw Invalid(path + "." + field, "需要数字。");
            return System.Convert.ToSingle(v, CultureInfo.InvariantCulture);
        }

        private static int ReadInt(JsonObject obj, string field, string path)
        {
            return System.Convert.ToInt32(ReadFloat(obj, field, path), CultureInfo.InvariantCulture);
        }

        private static Vector2 ReadVector2(object node, string path)
        {
            var o = NeedObject(node, path);
            return new Vector2(ReadFloat(o, "x", path), ReadFloat(o, "y", path));
        }
        private static Vector3 ReadVector3(object node, string path)
        {
            var o = NeedObject(node, path);
            return new Vector3(ReadFloat(o, "x", path), ReadFloat(o, "y", path), ReadFloat(o, "z", path));
        }
        private static Vector4 ReadVector4(object node, string path)
        {
            var o = NeedObject(node, path);
            return new Vector4(ReadFloat(o, "x", path), ReadFloat(o, "y", path), ReadFloat(o, "z", path), ReadFloat(o, "w", path));
        }
        private static Quaternion ReadQuaternion(object node, string path)
        {
            var o = NeedObject(node, path);
            return new Quaternion(ReadFloat(o, "x", path), ReadFloat(o, "y", path), ReadFloat(o, "z", path), ReadFloat(o, "w", path));
        }
        private static Color ReadColor(object node, string path)
        {
            var o = NeedObject(node, path);
            return new Color(ReadFloat(o, "r", path), ReadFloat(o, "g", path), ReadFloat(o, "b", path), GetOptionalFloat(o, "a", 1f, path));
        }
        private static Color32 ReadColor32(object node, string path)
        {
            var o = NeedObject(node, path);
            return new Color32((byte)ReadInt(o, "r", path), (byte)ReadInt(o, "g", path), (byte)ReadInt(o, "b", path), (byte)GetOptionalInt(o, "a", 255, path));
        }
        private static Rect ReadRect(object node, string path)
        {
            var o = NeedObject(node, path);
            return new Rect(ReadFloat(o, "x", path), ReadFloat(o, "y", path), ReadFloat(o, "width", path), ReadFloat(o, "height", path));
        }
        private static Bounds ReadBounds(object node, string path, Session.SessionContext session)
        {
            var o = NeedObject(node, path);
            object centerNode;
            object sizeNode;
            if (!o.TryGetValue("center", out centerNode) || !o.TryGetValue("size", out sizeNode))
                throw Invalid(path, "Bounds 需要 center 和 size。");
            return new Bounds((Vector3)Convert(centerNode, typeof(Vector3), session, path + ".center"),
                              (Vector3)Convert(sizeNode, typeof(Vector3), session, path + ".size"));
        }

        private static float GetOptionalFloat(JsonObject obj, string field, float fallback, string path)
        {
            object v;
            if (!obj.TryGetValue(field, out v) || v == null) return fallback;
            if (!(v is long || v is double || v is float || v is decimal || v is int))
                throw Invalid(path + "." + field, "需要数字。");
            return System.Convert.ToSingle(v, CultureInfo.InvariantCulture);
        }
        private static int GetOptionalInt(JsonObject obj, string field, int fallback, string path)
        {
            object v;
            if (!obj.TryGetValue(field, out v) || v == null) return fallback;
            if (!(v is long || v is double || v is float || v is decimal || v is int))
                throw Invalid(path + "." + field, "需要数字。");
            return System.Convert.ToInt32(v, CultureInfo.InvariantCulture);
        }

        private static CnexToolException Invalid(string path, string message)
        {
            return CnexToolException.InvalidArgument("参数 " + path + " 无效：" + message);
        }
    }
}
