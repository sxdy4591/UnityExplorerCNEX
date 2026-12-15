using System;
using System.Text;

namespace UnityExplorer.Cnex.Bridge
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            Console.InputEncoding = new UTF8Encoding(false);
            return Cli.Run(args, Console.In, Console.Out, Console.Error);
        }
    }
}
