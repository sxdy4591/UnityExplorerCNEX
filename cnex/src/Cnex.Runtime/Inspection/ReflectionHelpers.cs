using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityExplorer.Cnex.Protocol;
using UnityExplorer.Cnex.Runtime.Tools;

namespace UnityExplorer.Cnex.Runtime.Inspection
{
    public static class ReflectionHelpers
    {
        public const BindingFlags DeclaredAll = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        public static string KindOf(Type type)
        {
            if (type.IsEnum) return "enum";
            if (type.IsInterface) return "interface";
            if (typeof(Delegate).IsAssignableFrom(type)) return "delegate";
            if (type.IsValueType) return "struct";
            return "class";
        }

        public static bool IsCompilerGeneratedName(string name)
        {
            return string.IsNullOrEmpty(name) || name[0] == '<' || name.IndexOf("__", StringComparison.Ordinal) == 0;
        }

        public static JsonObject TypeSummary(Type type)
        {
            string ns = type.Namespace ?? string.Empty;
            string baseType = null;
            if (type.BaseType != null) baseType = TypeIndex.MakeId(type.BaseType);
            return new JsonObject()
                .Set("typeId", TypeIndex.MakeId(type))
                .Set("fullName", type.FullName ?? type.Name)
                .Set("name", type.Name)
                .Set("namespace", ns)
                .Set("assembly", type.Assembly.GetName().Name)
                .Set("kind", KindOf(type))
                .Set("visibility", type.IsPublic || type.IsNestedPublic ? "public" : "nonpublic")
                .Set("isAbstract", type.IsAbstract)
                .Set("isSealed", type.IsSealed)
                .Set("isGeneric", type.IsGenericType)
                .Set("baseType", baseType);
        }

        public static string TypeDisplay(Type type)
        {
            return type == null ? "void" : (type.FullName ?? type.Name);
        }

        public static string MemberId(MemberInfo member)
        {
            var field = member as FieldInfo;
            if (field != null) return "field:" + field.Name;
            var property = member as PropertyInfo;
            if (property != null) return "property:" + property.Name;
            var constructor = member as ConstructorInfo;
            if (constructor != null) return "ctor:" + ParametersId(constructor.GetParameters());
            var method = member as MethodInfo;
            if (method != null)
            {
                string generic = method.IsGenericMethodDefinition ? "``" + method.GetGenericArguments().Length : string.Empty;
                return "method:" + method.Name + generic + ParametersId(method.GetParameters());
            }
            return member.MemberType + ":" + member.Name;
        }

        private static string ParametersId(ParameterInfo[] parameters)
        {
            var parts = new string[parameters.Length];
            for (int i = 0; i < parameters.Length; i++) parts[i] = TypeDisplay(parameters[i].ParameterType);
            return "(" + string.Join(",", parts) + ")";
        }

        public static string MemberRef(Type declaringType, MemberInfo member)
        {
            return TypeIndex.MakeId(declaringType) + "|" + MemberId(member);
        }

        public static JsonObject ParameterJson(ParameterInfo parameter)
        {
            var obj = new JsonObject()
                .Set("name", parameter.Name ?? string.Empty)
                .Set("type", TypeDisplay(parameter.ParameterType))
                .Set("optional", parameter.IsOptional)
                .Set("out", parameter.IsOut)
                .Set("byRef", parameter.ParameterType.IsByRef);
            if (parameter.ParameterType.IsByRef)
            {
                Type element = parameter.ParameterType.GetElementType();
                if (element != null) obj.Set("elementType", TypeDisplay(element));
            }
            if (parameter.IsOptional)
            {
                try
                {
                    object def = parameter.DefaultValue;
                    if (def == null || def == DBNull.Value) obj.Set("hasDefault", false);
                    else
                    {
                        obj.Set("hasDefault", true);
                        if (def is bool || def is string || def.GetType().IsPrimitive || def.GetType().IsEnum)
                            obj.Set("default", def.GetType().IsEnum ? def.ToString() : def);
                    }
                }
                catch { }
            }
            return obj;
        }

        public static JsonObject MemberJson(Type declaringType, MemberInfo member)
        {
            var obj = new JsonObject()
                .Set("memberRef", MemberRef(declaringType, member))
                .Set("declaringType", TypeIndex.MakeId(declaringType));
            var field = member as FieldInfo;
            if (field != null)
            {
                obj.Set("kind", "field")
                   .Set("name", field.Name)
                   .Set("static", field.IsStatic)
                   .Set("readonly", field.IsInitOnly || field.IsLiteral)
                   .Set("literal", field.IsLiteral)
                   .Set("fieldType", TypeDisplay(field.FieldType));
                return obj;
            }
            var property = member as PropertyInfo;
            if (property != null)
            {
                obj.Set("kind", "property")
                   .Set("name", property.Name)
                   .Set("static", (property.GetGetMethod(true) != null && property.GetGetMethod(true).IsStatic) ||
                               (property.GetSetMethod(true) != null && property.GetSetMethod(true).IsStatic))
                   .Set("propertyType", TypeDisplay(property.PropertyType))
                   .Set("canRead", property.GetGetMethod(true) != null)
                   .Set("canWrite", property.GetSetMethod(true) != null);
                return obj;
            }
            var method = member as MethodInfo;
            if (method != null)
            {
                obj.Set("kind", "method")
                   .Set("name", method.Name)
                   .Set("static", method.IsStatic)
                   .Set("isGeneric", method.IsGenericMethodDefinition)
                   .Set("genericArity", method.IsGenericMethodDefinition ? method.GetGenericArguments().Length : 0)
                   .Set("returnType", TypeDisplay(method.ReturnType))
                   .Set("parameters", ParameterArray(method.GetParameters()));
                return obj;
            }
            var ctor = member as ConstructorInfo;
            if (ctor != null)
            {
                obj.Set("kind", "constructor")
                   .Set("name", ".ctor")
                   .Set("static", false)
                   .Set("parameters", ParameterArray(ctor.GetParameters()));
                return obj;
            }
            obj.Set("kind", "other").Set("name", member.Name);
            return obj;
        }

        private static JsonArray ParameterArray(ParameterInfo[] parameters)
        {
            var arr = new JsonArray();
            for (int i = 0; i < parameters.Length; i++) arr.Add(ParameterJson(parameters[i]));
            return arr;
        }

        public static List<MemberInfo> GetDeclaredMembers(Type type, bool includeCompilerGenerated, string kindFilter, string nameContains)
        {
            var result = new List<MemberInfo>();
            foreach (FieldInfo field in type.GetFields(DeclaredAll))
            {
                if (!includeCompilerGenerated && IsCompilerGeneratedName(field.Name)) continue;
                if (nameContains != null && field.Name.IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (kindFilter != null && kindFilter != "field") continue;
                result.Add(field);
            }
            foreach (PropertyInfo property in type.GetProperties(DeclaredAll))
            {
                if (!includeCompilerGenerated && IsCompilerGeneratedName(property.Name)) continue;
                if (property.GetIndexParameters().Length > 0) continue; // indexers need argument binding, not P0
                if (nameContains != null && property.Name.IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (kindFilter != null && kindFilter != "property") continue;
                result.Add(property);
            }
            foreach (MethodInfo method in type.GetMethods(DeclaredAll))
            {
                if (!includeCompilerGenerated && IsCompilerGeneratedName(method.Name)) continue;
                if (method.IsSpecialName) continue; // property/event accessors and operators
                if (nameContains != null && method.Name.IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (kindFilter != null && kindFilter != "method") continue;
                result.Add(method);
            }
            foreach (ConstructorInfo ctor in type.GetConstructors(DeclaredAll))
            {
                if (kindFilter != null && kindFilter != "constructor" && kindFilter != "ctor") continue;
                result.Add(ctor);
            }
            result.Sort((a, b) =>
            {
                int k = string.CompareOrdinal(a.MemberType.ToString(), b.MemberType.ToString());
                if (k != 0) return k;
                k = string.CompareOrdinal(a.Name, b.Name);
                if (k != 0) return k;
                return string.CompareOrdinal(MemberId(a), MemberId(b));
            });
            return result;
        }

        public static MemberInfo ResolveMemberRef(TypeIndex index, string memberRef)
        {
            if (string.IsNullOrEmpty(memberRef))
                throw CnexToolException.InvalidArgument("缺少参数 'member'，请传 cnex_types_get 返回的 memberRef。");
            int split = memberRef.IndexOf('|');
            if (split <= 0 || split >= memberRef.Length - 1)
                throw CnexToolException.InvalidArgument("memberRef 格式无效，应为 typeId|kind:...。");
            string typeId = memberRef.Substring(0, split);
            string memberId = memberRef.Substring(split + 1);
            Type type = index.Resolve(typeId);
            MemberInfo fallback = null;
            foreach (MemberInfo member in GetDeclaredMembers(type, true, null, null))
            {
                if (member == null) continue;
                if (fallback == null) fallback = member;
                if (MemberId(member) == memberId) return member;
            }
            // Shorthand allows an unambiguous field/property name; keeps hand-written calls tolerant.
            if (memberId.StartsWith("field:", StringComparison.Ordinal) ||
                memberId.StartsWith("property:", StringComparison.Ordinal))
            {
                string wantedKind = memberId.StartsWith("field:", StringComparison.Ordinal) ? "field" : "property";
                string wantedName = memberId.Substring(memberId.IndexOf(':') + 1);
                MemberInfo match = null;
                foreach (MemberInfo m in GetDeclaredMembers(type, true, wantedKind, null))
                {
                    if (m.Name == wantedName)
                    {
                        if (match != null) throw CnexToolException.InvalidArgument("成员名 '" + wantedName + "' 不唯一，请用完整 memberId。");
                        match = m;
                    }
                }
                if (match != null) return match;
            }
            throw CnexToolException.NotFound("在类型 " + type.FullName + " 上找不到成员：" + memberId);
        }

        public static bool IsStatic(MemberInfo member)
        {
            var field = member as FieldInfo;
            if (field != null) return field.IsStatic;
            var property = member as PropertyInfo;
            if (property != null)
            {
                MethodInfo get = property.GetGetMethod(true);
                if (get != null) return get.IsStatic;
                MethodInfo set = property.GetSetMethod(true);
                return set != null && set.IsStatic;
            }
            var method = member as MethodInfo;
            if (method != null) return method.IsStatic;
            return false;
        }

        public static JsonObject UnwrapTargetException(Exception ex)
        {
            var tie = ex as TargetInvocationException;
            return RuntimeToolsExceptionDetail(tie != null && tie.InnerException != null ? tie.InnerException : ex);
        }

        private static JsonObject RuntimeToolsExceptionDetail(Exception ex)
        {
            return MainThreadDispatcher.ExceptionDetail(ex);
        }
    }
}
