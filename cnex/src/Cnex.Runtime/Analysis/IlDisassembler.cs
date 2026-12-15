using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;

namespace UnityExplorer.Cnex.Runtime.Analysis
{
    public sealed class IlReferenceHit
    {
        public int Offset;
        public string OpCode;
        public MemberInfo Member;
        public Type Type;
        public string Display;
    }

    /// <summary>Small dependency-free IL reader used by cnex_method_il and cnex_find_references.</summary>
    public static class IlDisassembler
    {
        private static readonly Dictionary<ushort, OpCode> OpCodeMap = BuildOpCodeMap();

        private static Dictionary<ushort, OpCode> BuildOpCodeMap()
        {
            var map = new Dictionary<ushort, OpCode>();
            foreach (FieldInfo field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.FieldType != typeof(OpCode)) continue;
                var value = (OpCode)field.GetValue(null);
                map[unchecked((ushort)value.Value)] = value;
            }
            return map;
        }

        private static bool TryReadOpCode(byte[] il, ref int position, out OpCode opCode)
        {
            opCode = default(OpCode);
            if (position >= il.Length) return false;
            byte first = il[position++];
            ushort key = first;
            if (first == 0xFE)
            {
                if (position >= il.Length) return false;
                key = (ushort)(0xFE00 | il[position++]);
            }
            return OpCodeMap.TryGetValue(key, out opCode);
        }

        private static Type[] GenericTypeArguments(MethodBase method)
        {
            Type declaring = method.DeclaringType;
            if (declaring != null && declaring.IsGenericType) return declaring.GetGenericArguments();
            return Type.EmptyTypes;
        }

        private static Type[] GenericMethodArguments(MethodBase method)
        {
            if (method.IsGenericMethod) return method.GetGenericArguments();
            return Type.EmptyTypes;
        }

        private static string TypeName(Type type)
        {
            if (type == null) return "<unknown>";
            return type.FullName ?? type.Name;
        }

        private static string FormatMember(MemberInfo member)
        {
            if (member == null) return "<null>";
            var type = member as Type;
            if (type != null) return TypeName(type);
            string owner = member.DeclaringType == null ? "" : TypeName(member.DeclaringType) + "::";
            var method = member as MethodBase;
            if (method != null)
            {
                var sb = new StringBuilder();
                sb.Append(owner).Append(method.Name).Append("(");
                ParameterInfo[] ps = method.GetParameters();
                for (int i = 0; i < ps.Length; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(TypeName(ps[i].ParameterType));
                }
                sb.Append(")");
                return sb.ToString();
            }
            return owner + member.Name;
        }

        private static bool HasTypeArguments(MethodBase method)
        {
            return (method.DeclaringType != null && method.DeclaringType.IsGenericType) || method.IsGenericMethod;
        }

        private static string ResolveToken(MethodBase context, int token, OpCode opCode, out MemberInfo member, out Type type)
        {
            member = null;
            type = null;
            try
            {
                Type[] typeArgs = GenericTypeArguments(context);
                Type[] methodArgs = GenericMethodArguments(context);
                switch (opCode.OperandType)
                {
                    case OperandType.InlineString:
                        return Quote(context.Module.ResolveString(token));
                    case OperandType.InlineType:
                        type = HasTypeArguments(context) ? context.Module.ResolveType(token, typeArgs, methodArgs) : context.Module.ResolveType(token);
                        return "type " + TypeName(type);
                    case OperandType.InlineMethod:
                    case OperandType.InlineField:
                    case OperandType.InlineTok:
                        member = HasTypeArguments(context)
                            ? context.Module.ResolveMember(token, typeArgs, methodArgs)
                            : context.Module.ResolveMember(token);
                        if (member is Type) { type = (Type)member; return "type " + TypeName(type); }
                        return (member is MethodBase ? "method " : "field ") + FormatMember(member);
                    default:
                        return "token 0x" + token.ToString("X8", CultureInfo.InvariantCulture);
                }
            }
            catch
            {
                return "token 0x" + token.ToString("X8", CultureInfo.InvariantCulture);
            }
        }

        private static string Quote(string value)
        {
            if (value == null) return "null";
            return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t") + "\"";
        }

        private static int ReadInt32(byte[] il, int position)
        {
            return BitConverter.ToInt32(il, position);
        }

        private static long ReadInt64(byte[] il, int position)
        {
            return BitConverter.ToInt64(il, position);
        }

        /// <summary>Returns a readable IL listing. The caller still owns the method's metadata context.</summary>
        public static string Disassemble(MethodBase method, int maxInstructions, out int instructionCount, out bool truncated)
        {
            instructionCount = 0;
            truncated = false;
            byte[] il = method.GetMethodBody() == null ? null : method.GetMethodBody().GetILAsByteArray();
            if (il == null) throw new InvalidOperationException("该方法没有可用的 IL 方法体。");

            var lines = new List<string>();
            int position = 0;
            int guard = 0;
            while (position < il.Length)
            {
                if (instructionCount >= maxInstructions) { truncated = true; break; }
                if (++guard > 1000000) throw new InvalidOperationException("IL 解码超出安全步数上限。");
                int start = position;
                OpCode opCode;
                if (!TryReadOpCode(il, ref position, out opCode))
                    throw new InvalidOperationException("无法在偏移 0x" + start.ToString("X4", CultureInfo.InvariantCulture) + " 解析 IL 操作码。");

                string operandText = "";
                try
                {
                    switch (opCode.OperandType)
                    {
                        case OperandType.InlineNone: break;
                        case OperandType.ShortInlineI:
                            operandText = ((sbyte)il[position]).ToString(CultureInfo.InvariantCulture);
                            position += 1;
                            break;
                        case OperandType.InlineI:
                            operandText = ReadInt32(il, position).ToString(CultureInfo.InvariantCulture);
                            position += 4;
                            break;
                        case OperandType.InlineI8:
                            operandText = ReadInt64(il, position).ToString(CultureInfo.InvariantCulture);
                            position += 8;
                            break;
                        case OperandType.ShortInlineR:
                            operandText = BitConverter.ToSingle(il, position).ToString("R", CultureInfo.InvariantCulture);
                            position += 4;
                            break;
                        case OperandType.InlineR:
                            operandText = BitConverter.ToDouble(il, position).ToString("R", CultureInfo.InvariantCulture);
                            position += 8;
                            break;
                        case OperandType.ShortInlineVar:
                            operandText = "V_" + il[position].ToString(CultureInfo.InvariantCulture);
                            position += 1;
                            break;
                        case OperandType.InlineVar:
                            operandText = "V_" + BitConverter.ToUInt16(il, position).ToString(CultureInfo.InvariantCulture);
                            position += 2;
                            break;
                        case OperandType.ShortInlineBrTarget:
                        {
                            sbyte delta = (sbyte)il[position]; position += 1;
                            int target = position + delta;
                            operandText = "IL_" + target.ToString("X4", CultureInfo.InvariantCulture);
                            break;
                        }
                        case OperandType.InlineBrTarget:
                        {
                            int delta = ReadInt32(il, position); position += 4;
                            int target = position + delta;
                            operandText = "IL_" + target.ToString("X4", CultureInfo.InvariantCulture);
                            break;
                        }
                        case OperandType.InlineSwitch:
                        {
                            int count = ReadInt32(il, position); position += 4;
                            int[] deltas = new int[count];
                            for (int k = 0; k < count; k++) { deltas[k] = ReadInt32(il, position); position += 4; }
                            int basePos = position;
                            var sb = new StringBuilder("(");
                            for (int k = 0; k < count; k++)
                            {
                                if (k > 0) sb.Append(", ");
                                sb.Append("IL_").Append((basePos + deltas[k]).ToString("X4", CultureInfo.InvariantCulture));
                            }
                            sb.Append(")");
                            operandText = sb.ToString();
                            break;
                        }
                        case OperandType.InlineString:
                        case OperandType.InlineMethod:
                        case OperandType.InlineField:
                        case OperandType.InlineType:
                        case OperandType.InlineTok:
                        {
                            int token = ReadInt32(il, position); position += 4;
                            MemberInfo member; Type type;
                            operandText = ResolveToken(method, token, opCode, out member, out type);
                            break;
                        }
                        case OperandType.InlineSig:
                        {
                            int token = ReadInt32(il, position); position += 4;
                            operandText = "signature 0x" + token.ToString("X8", CultureInfo.InvariantCulture);
                            break;
                        }
                        default:
                            operandText = "<unsupported operand>";
                            position = il.Length;
                            break;
                    }
                }
                catch (Exception ex)
                {
                    operandText = "<operand error: " + ex.GetType().Name + ">";
                    break;
                }
                lines.Add("IL_" + start.ToString("X4", CultureInfo.InvariantCulture) + ": " + opCode.Name + (operandText.Length > 0 ? " " + operandText : ""));
                instructionCount++;
            }
            return string.Join("\n", lines.ToArray());
        }

        /// <summary>Return token references in a method body. Non-token operands are skipped.</summary>
        public static List<IlReferenceHit> FindReferences(MethodBase method)
        {
            var hits = new List<IlReferenceHit>();
            MethodBody body = method.GetMethodBody();
            if (body == null) return hits;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return hits;
            int position = 0;
            int guard = 0;
            while (position < il.Length)
            {
                if (++guard > 1000000) break;
                int start = position;
                OpCode opCode;
                if (!TryReadOpCode(il, ref position, out opCode)) break;
                int size = OperandSize(il, opCode.OperandType, ref position);
                if (size < 0) break;
                int operandPos = position;
                position += size;
                if (opCode.OperandType != OperandType.InlineMethod && opCode.OperandType != OperandType.InlineField &&
                    opCode.OperandType != OperandType.InlineType && opCode.OperandType != OperandType.InlineTok)
                    continue;
                int token = ReadInt32(il, operandPos);
                MemberInfo member; Type type;
                string display = ResolveToken(method, token, opCode, out member, out type);
                if (member == null && type == null) continue;
                hits.Add(new IlReferenceHit
                {
                    Offset = start,
                    OpCode = opCode.Name,
                    Member = member,
                    Type = type,
                    Display = display,
                });
            }
            return hits;
        }

        /// <summary>Gets the inline operand byte length and advances past switch data. Returns -1 on malformed IL.</summary>
        private static int OperandSize(byte[] il, OperandType operandType, ref int position)
        {
            switch (operandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                case OperandType.ShortInlineBrTarget: return 1;
                case OperandType.InlineI:
                case OperandType.ShortInlineR:
                case OperandType.InlineBrTarget:
                case OperandType.InlineString:
                case OperandType.InlineMethod:
                case OperandType.InlineField:
                case OperandType.InlineType:
                case OperandType.InlineTok:
                case OperandType.InlineSig:
                    return 4;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch:
                {
                    if (position + 4 > il.Length) return -1;
                    int count = ReadInt32(il, position);
                    if (count < 0 || count > 100000) return -1;
                    position += 4;
                    long bytes = (long)count * 4L;
                    if (position + bytes > il.Length) return -1;
                    position += (int)bytes;
                    return 0; // switch table was consumed here; no further operand bytes remain
                }
                default: return -1;
            }
        }
    }
}
