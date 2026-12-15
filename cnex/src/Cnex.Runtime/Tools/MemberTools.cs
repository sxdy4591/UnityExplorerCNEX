using System;
using System.Reflection;
using UnityExplorer.Cnex.Protocol;
using UnityExplorer.Cnex.Runtime.Inspection;
using UnityExplorer.Cnex.Runtime.Values;

namespace UnityExplorer.Cnex.Runtime.Tools
{
    public sealed class MemberTools
    {
        private readonly ToolRegistry registry;
        private readonly TypeIndex index;

        public MemberTools(ToolRegistry registry, TypeIndex index)
        {
            this.registry = registry;
            this.index = index;
        }

        public void RegisterAll()
        {
            var getProps = new JsonObject()
                .Set("member", Schemas.StringProp("types_get 返回的 memberRef（typeId|field:... / property:...）。"))
                .Set("ref", Schemas.StringProp("实例成员的所属对象句柄；静态成员不需要。"));
            registry.Register(new ToolDescriptor(
                "cnex_members_get",
                "读取成员值",
                "读取字段或属性的当前值。字段是无副作用快照；属性 getter 会执行游戏代码（工具描述已标明）。对象引用返回句柄，集合/字符串/常见 Unity 值返回有界预览。",
                Schemas.Object(getProps, "member"), MembersGet,
                executesGameCode: true, defaultTimeoutMs: 15000, maxTimeoutMs: 30000));

            var setProps = new JsonObject()
                .Set("member", Schemas.StringProp("types_get 返回的 memberRef。"))
                .Set("ref", Schemas.StringProp("实例成员的所属对象句柄；静态成员不需要。"))
                .Set("value", new JsonObject().Set("description", "写入的新值：基础值/字符串/枚举名或数字/Unity 值对象；引用类型用 {\"$ref\":\"o_...\"}。"));
            registry.Register(new ToolDescriptor(
                "cnex_members_set",
                "设置字段或可写属性",
                "把一个值写入字段或可写属性，并读回校验。会执行属性 setter（游戏代码）；立即生效，无撤销。返回旧值、新值与读回结果。静态成员省略 ref。",
                Schemas.Object(setProps, "member", "value"), MembersSet,
                executesGameCode: true, defaultTimeoutMs: 15000, maxTimeoutMs: 30000));

            var invokeProps = new JsonObject()
                .Set("member", Schemas.StringProp("methods_get 返回的 method/constructor memberRef；重载由 memberRef 唯一定位。"))
                .Set("ref", Schemas.StringProp("实例方法的所属对象句柄；静态方法和构造函数不需要。"))
                .Set("arguments", Schemas.ArrayProp("按声明顺序的实际参数数组；可省略空参数方法。省略可选参数时使用默认值。", new JsonObject()))
                .Set("genericArguments", Schemas.ArrayProp("泛型方法的类型参数 typeId 列表（按声明顺序），非泛型方法省略。", Schemas.StringProp("类型 typeId")));
            registry.Register(new ToolDescriptor(
                "cnex_methods_invoke",
                "调用方法或构造函数",
                "在游戏主线程调用指定方法/构造函数，按参数类型转换 JSON 实参并返回结果、out/ref 参数与异常详情。可执行任意游戏代码，无撤销。调用前先用 cnex_types_get 确认签名。",
                Schemas.Object(invokeProps, "member"), MethodsInvoke,
                executesGameCode: true, defaultTimeoutMs: 20000, maxTimeoutMs: 60000));

            registry.Register(new ToolDescriptor(
                "cnex_handles_release",
                "释放对象句柄",
                "主动释放当前会话中的一个对象句柄（可选）。会话过期/退出也会统一清理；释放后旧句柄返回 stale_handle。",
                Schemas.Object(new JsonObject().Set("ref", Schemas.StringProp("要释放的对象句柄。")), "ref"), HandlesRelease,
                defaultTimeoutMs: 5000, maxTimeoutMs: 10000));
        }

        private ToolResult MembersGet(ToolCallContext context, JsonObject args)
        {
            MemberInfo member = ReflectionHelpers.ResolveMemberRef(index, ToolArgs.String(args, "member", true));
            object target = ResolveTarget(context, args, member, true);
            var ctx = new ValueContext(context.Session);
            object value;
            try { value = Read(member, target); }
            catch (Exception ex) { throw RuntimeFailure("读取", member, ex); }

            var data = new JsonObject()
                .Set("member", ReflectionHelpers.MemberJson(member.DeclaringType, member))
                .Set("value", ValueFormatter.Describe(value, ctx))
                .Set("executesGameCode", member is PropertyInfo);
            var result = ToolResult.Success(data);
            if (ctx.Truncated) result.With("truncated", true).With("truncationReason", ctx.TruncationReason);
            return result;
        }

        private ToolResult MembersSet(ToolCallContext context, JsonObject args)
        {
            MemberInfo member = ReflectionHelpers.ResolveMemberRef(index, ToolArgs.String(args, "member", true));
            if (!args.ContainsKey("value"))
                throw CnexToolException.InvalidArgument("缺少必需参数 'value'。");
            object rawValue = args["value"];
            bool isStatic = ReflectionHelpers.IsStatic(member);
            object target = isStatic ? null : ResolveTarget(context, args, member, true);

            var field = member as FieldInfo;
            var property = member as PropertyInfo;
            if (field == null && property == null)
                throw CnexToolException.InvalidArgument("member 必须指向字段或可写属性，实际为 " + member.MemberType + "。");

            object before = null;
            bool hasBefore = false;
            Type valueType;
            if (field != null)
            {
                if (field.IsInitOnly || field.IsLiteral)
                    throw CnexToolException.InvalidArgument("字段 " + field.Name + " 是只读/常量，不能设置。");
                valueType = field.FieldType;
                try { before = field.GetValue(isStatic ? null : target); hasBefore = true; } catch { }
            }
            else
            {
                if (!property.CanWrite)
                    throw CnexToolException.InvalidArgument("属性 " + property.Name + " 没有可写 setter。");
                valueType = property.PropertyType;
                if (property.GetGetMethod(true) != null)
                {
                    try { before = property.GetValue(isStatic ? null : target, null); hasBefore = true; } catch { }
                }
            }

            object converted = ValueConverter.Convert(rawValue, valueType, context.Session, "value");
            try
            {
                if (field != null) field.SetValue(isStatic ? null : target, converted);
                else property.SetValue(isStatic ? null : target, converted, null);
            }
            catch (Exception ex) { throw RuntimeFailure("设置", member, ex); }

            var ctx = new ValueContext(context.Session);
            object after;
            try { after = Read(member, isStatic ? null : target); }
            catch (Exception ex) { throw RuntimeFailure("设置后读回", member, ex); }

            var data = new JsonObject()
                .Set("member", ReflectionHelpers.MemberJson(member.DeclaringType, member))
                .Set("before", hasBefore ? ValueFormatter.Describe(before, ctx) : null)
                .Set("after", ValueFormatter.Describe(after, ctx))
                .Set("readBackOk", true);
            var result = ToolResult.Success(data);
            if (ctx.Truncated) result.With("truncated", true).With("truncationReason", ctx.TruncationReason);
            return result;
        }

        private ToolResult MethodsInvoke(ToolCallContext context, JsonObject args)
        {
            MemberInfo memberInfo = ReflectionHelpers.ResolveMemberRef(index, ToolArgs.String(args, "member", true));
            MethodBase method = memberInfo as MethodBase;
            if (method == null)
                throw CnexToolException.InvalidArgument("member 必须指向方法或构造函数，实际为 " + memberInfo.MemberType + "。");

            var methodInfo = method as MethodInfo;
            if (methodInfo != null && methodInfo.IsGenericMethodDefinition)
            {
                JsonArray genericArgs = ToolArgs.Array(args, "genericArguments", true);
                Type[] typeArgs = new Type[genericArgs.Count];
                for (int i = 0; i < genericArgs.Count; i++)
                {
                    string typeId = genericArgs[i] as string;
                    if (string.IsNullOrEmpty(typeId))
                        throw CnexToolException.InvalidArgument("genericArguments[" + i + "] 必须是类型 typeId 字符串。");
                    typeArgs[i] = index.Resolve(typeId);
                }
                try { methodInfo = methodInfo.MakeGenericMethod(typeArgs); }
                catch (Exception ex) { throw new CnexToolException(CnexErrorCodes.InvalidArgument, "泛型参数无效：" + ex.Message, MainThreadDispatcher.ExceptionDetail(ex)); }
                method = methodInfo;
            }

            bool isStatic = method.IsStatic;
            object target = isStatic ? null : ResolveTarget(context, args, method, true);
            JsonArray argNodes = ToolArgs.Array(args, "arguments", false);
            ParameterInfo[] parameters = method.GetParameters();
            if (argNodes == null) argNodes = new JsonArray();
            if (argNodes.Count > parameters.Length)
                throw CnexToolException.InvalidArgument("实参数量 " + argNodes.Count + " 超过签名参数数量 " + parameters.Length + "。");

            object[] callArgs = new object[parameters.Length];
            for (int i = 0; i < parameters.Length; i++)
            {
                ParameterInfo p = parameters[i];
                Type paramType = p.ParameterType;
                Type convertType = paramType.IsByRef ? paramType.GetElementType() : paramType;
                if (i < argNodes.Count)
                {
                    object node = argNodes[i];
                    if (p.IsOut && node == null) callArgs[i] = null;
                    else callArgs[i] = ValueConverter.Convert(node, convertType, context.Session, "arguments[" + i + "]");
                }
                else if (p.IsOptional)
                {
                    callArgs[i] = (p.DefaultValue == null || p.DefaultValue == DBNull.Value) ? Type.Missing : p.DefaultValue;
                }
                else
                {
                    throw CnexToolException.InvalidArgument("缺少第 " + i + " 个参数 '" + p.Name + "'（类型 " + convertType.FullName + "）。");
                }
            }

            object returnValue = null;
            try
            {
                var ctor = method as ConstructorInfo;
                if (ctor != null) returnValue = ctor.Invoke(callArgs);
                else returnValue = ((MethodInfo)method).Invoke(isStatic ? null : target, callArgs);
            }
            catch (Exception ex)
            {
                Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                throw new CnexToolException(CnexErrorCodes.RuntimeException,
                    "调用成员时发生异常：" + inner.GetType().Name + "：" + inner.Message,
                    MainThreadDispatcher.ExceptionDetail(inner));
            }

            var ctx = new ValueContext(context.Session);
            var data = new JsonObject()
                .Set("method", ReflectionHelpers.MemberJson(method.DeclaringType, method));
            if (method is ConstructorInfo) data.Set("created", ValueFormatter.Describe(returnValue, ctx));
            else
            {
                var mi = (MethodInfo)method;
                data.Set("returnType", ReflectionHelpers.TypeDisplay(mi.ReturnType));
                data.Set("isVoid", mi.ReturnType == typeof(void));
                data.Set("returnValue", mi.ReturnType == typeof(void) ? null : ValueFormatter.Describe(returnValue, ctx));
            }

            var outParams = new JsonArray();
            for (int i = 0; i < parameters.Length; i++)
            {
                if (!parameters[i].ParameterType.IsByRef) continue;
                outParams.Add(new JsonObject()
                    .Set("name", parameters[i].Name ?? ("arg" + i))
                    .Set("type", ReflectionHelpers.TypeDisplay(parameters[i].ParameterType.GetElementType()))
                    .Set("value", ValueFormatter.Describe(callArgs[i], ctx)));
            }
            if (outParams.Count > 0) data.Set("outParameters", outParams);

            var result = ToolResult.Success(data);
            if (ctx.Truncated) result.With("truncated", true).With("truncationReason", ctx.TruncationReason);
            return result;
        }

        private ToolResult HandlesRelease(ToolCallContext context, JsonObject args)
        {
            string handle = ToolArgs.String(args, "ref", true);
            context.Session.Handles.Release(handle);
            return ToolResult.Success(new JsonObject().Set("released", true).Set("ref", handle));
        }

        private static object Read(MemberInfo member, object target)
        {
            var field = member as FieldInfo;
            if (field != null) return field.GetValue(field.IsStatic ? null : target);
            var property = member as PropertyInfo;
            if (property != null) return property.GetValue(property.GetGetMethod(true).IsStatic ? null : target, null);
            throw CnexToolException.InvalidArgument("member 不是可读取的字段或属性。");
        }

        private static object ResolveTarget(ToolCallContext context, JsonObject args, MemberInfo member, bool required)
        {
            if (ReflectionHelpers.IsStatic(member)) return null;
            string handle = ToolArgs.String(args, "ref", required, null);
            if (string.IsNullOrEmpty(handle))
            {
                if (required) throw CnexToolException.InvalidArgument("实例成员需要参数 'ref'（对象句柄）。");
                return null;
            }
            object target = context.Session.Handles.Resolve(handle);
            Type declaring = member.DeclaringType;
            if (declaring != null && !declaring.IsInstanceOfType(target))
                throw CnexToolException.InvalidArgument("对象句柄 " + handle + " 的类型 " + target.GetType().FullName + " 不兼容成员声明类型 " + declaring.FullName + "。");
            return target;
        }

        private static CnexToolException RuntimeFailure(string action, MemberInfo member, Exception ex)
        {
            Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
            return new CnexToolException(CnexErrorCodes.RuntimeException,
                action + "成员 " + member.Name + " 失败：" + inner.GetType().Name + "：" + inner.Message,
                MainThreadDispatcher.ExceptionDetail(inner));
        }
    }
}
