using UnityExplorer.Cnex.Runtime.Inspection;

namespace UnityExplorer.Cnex.Runtime.Tools
{
    /// <summary>Composition root for the P0 tool modules. Each module owns its schemas and handlers.</summary>
    public static class P0Tools
    {
        public static ToolRegistry CreateRegistry()
        {
            var registry = new ToolRegistry();
            var typeIndex = new TypeIndex();
            SessionTools.Register(registry);
            LogTools.Register(registry);
            new MetadataTools(registry, typeIndex).RegisterAll();
            new ObjectTools(registry, typeIndex).RegisterAll();
            new MemberTools(registry, typeIndex).RegisterAll();
            EvalTools.Register(registry);
            UiTools.Register(registry);
            new CollectionTools(registry, typeIndex).RegisterAll();
            new CodeTools(registry, typeIndex).RegisterAll();
            new ActionTools(registry, typeIndex).RegisterAll();
            return registry;
        }
    }
}
