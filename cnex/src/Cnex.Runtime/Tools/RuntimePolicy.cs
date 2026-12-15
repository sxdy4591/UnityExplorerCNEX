namespace UnityExplorer.Cnex.Runtime.Tools
{
    /// <summary>Runtime-enforced capability switches. Prompts and MCP clients cannot bypass these values.</summary>
    public sealed class RuntimePolicy
    {
        private volatile bool paused;
        private volatile bool allowExperiments;

        public RuntimePolicy(bool allowExperiments)
        {
            this.allowExperiments = allowExperiments;
            paused = false;
        }

        public bool Paused
        {
            get { return paused; }
            set { paused = value; }
        }

        public bool AllowExperiments
        {
            get { return allowExperiments; }
            set { allowExperiments = value; }
        }
    }
}
