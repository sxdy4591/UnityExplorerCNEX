using System;
using System.Collections.Generic;

namespace UnityExplorer.Cnex.Bridge
{
    public sealed class ParsedCommand
    {
        public List<string> Positionals { get; } = new();
        public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Flags { get; } = new(StringComparer.Ordinal);

        public bool HasFlag(string name) => Flags.Contains(name);
        public string? Value(string name) => Values.TryGetValue(name, out var value) ? value : null;
    }

    public static class CommandLine
    {
        private static readonly HashSet<string> BooleanFlags = new(StringComparer.Ordinal)
        {
            "pretty", "human", "json", "new-session", "help", "version", "verbose",
        };

        private static readonly HashSet<string> ValueOptions = new(StringComparer.Ordinal)
        {
            "pid", "session", "args", "args-file", "timeout", "after-seq", "limit", "level", "query", "source",
        };

        public static ParsedCommand Parse(string[] args)
        {
            var parsed = new ParsedCommand();
            bool positionalOnly = false;
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (positionalOnly)
                {
                    parsed.Positionals.Add(arg);
                    continue;
                }
                if (arg == "--")
                {
                    positionalOnly = true;
                    continue;
                }
                if (arg == "-h" || arg == "--help")
                {
                    parsed.Flags.Add("help");
                    continue;
                }
                if (arg.StartsWith("--", StringComparison.Ordinal))
                {
                    string body = arg.Substring(2);
                    string name;
                    string? inlineValue = null;
                    int eq = body.IndexOf('=');
                    if (eq >= 0)
                    {
                        name = body.Substring(0, eq);
                        inlineValue = body.Substring(eq + 1);
                    }
                    else name = body;

                    if (BooleanFlags.Contains(name))
                    {
                        if (inlineValue != null) throw new BridgeException("invalid_argument", $"选项 --{name} 不接受参数。");
                        parsed.Flags.Add(name);
                        continue;
                    }
                    if (!ValueOptions.Contains(name))
                        throw new BridgeException("invalid_argument", $"未知选项 --{name}。运行 `cnex --help` 查看用法。");
                    string value = inlineValue ?? (i + 1 < args.Length ? args[++i] : throw new BridgeException("invalid_argument", $"选项 --{name} 需要一个值。"));
                    parsed.Values[name] = value;
                    continue;
                }
                if (arg.StartsWith("-", StringComparison.Ordinal))
                    throw new BridgeException("invalid_argument", $"未知选项 {arg}。运行 `cnex --help` 查看用法。");
                parsed.Positionals.Add(arg);
            }
            return parsed;
        }

        public static int? OptionalInt(ParsedCommand cmd, string name)
        {
            string? raw = cmd.Value(name);
            if (string.IsNullOrEmpty(raw)) return null;
            if (!int.TryParse(raw, out int value))
                throw new BridgeException("invalid_argument", $"选项 --{name} 必须是整数。");
            return value;
        }

        public static long? OptionalLong(ParsedCommand cmd, string name)
        {
            string? raw = cmd.Value(name);
            if (string.IsNullOrEmpty(raw)) return null;
            if (!long.TryParse(raw, out long value))
                throw new BridgeException("invalid_argument", $"选项 --{name} 必须是整数。");
            return value;
        }
    }
}
