using System;
using System.Collections.Generic;
using UnityExplorer.Cnex.Protocol;

namespace UnityExplorer.Cnex.Runtime.Tools
{
    public sealed class ToolRegistry
    {
        private readonly Dictionary<string, ToolDescriptor> byName =
            new Dictionary<string, ToolDescriptor>(StringComparer.Ordinal);

        public ToolDescriptor Register(ToolDescriptor descriptor)
        {
            if (descriptor == null) throw new ArgumentNullException("descriptor");
            if (byName.ContainsKey(descriptor.Name))
                throw new InvalidOperationException("重复注册工具：" + descriptor.Name);
            byName.Add(descriptor.Name, descriptor);
            return descriptor;
        }

        public ToolDescriptor Find(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            ToolDescriptor descriptor;
            byName.TryGetValue(name, out descriptor);
            return descriptor;
        }

        public JsonArray GetDescriptorJson(bool allowExperiments)
        {
            var names = new List<string>(byName.Keys);
            names.Sort(StringComparer.Ordinal);
            var arr = new JsonArray();
            for (int i = 0; i < names.Count; i++)
            {
                var descriptor = byName[names[i]];
                if (!allowExperiments && (descriptor.ExecutesGameCode || descriptor.MutatesState)) continue;
                arr.Add(descriptor.ToJson());
            }
            return arr;
        }
    }
}
