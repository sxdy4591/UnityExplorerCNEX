using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Mono.CSharp;

namespace UnityExplorer.Cnex.Runtime.Eval
{
    /// <summary>Empty interactive base; CNEX intentionally does not inherit UnityExplorer UI-bound helpers.</summary>
    public class CnexInteractive : InteractiveBase
    {
    }

    public sealed class CnexEvalOutcome
    {
        public bool Ok;
        public bool RuntimeError;
        public object Value;
        public Exception Error;
        public string CompilerOutput;
        public string StdOut;
        public string StdErr;
        public int ErrorCount;
        public int WarningCount;
    }

    internal sealed class CnexMonoEvaluator : Evaluator
    {
        [ThreadStatic]
        private static StreamReportPrinter constructingPrinter;

        private readonly StreamReportPrinter printer;
        private readonly HashSet<string> stdLib = new HashSet<string>(StringComparer.InvariantCultureIgnoreCase)
        {
            "mscorlib", "System.Core", "System", "System.Xml",
        };

        public CnexMonoEvaluator(TextWriter reportWriter)
            : base(CreateContext(reportWriter))
        {
            printer = constructingPrinter;
            constructingPrinter = null;
        }

        public StreamReportPrinter Printer
        {
            get { return printer; }
        }

        private static CompilerContext CreateContext(TextWriter reportWriter)
        {
            var p = new StreamReportPrinter(reportWriter);
            constructingPrinter = p;
            var settings = new CompilerSettings
            {
                Version = LanguageVersion.Experimental,
                GenerateDebugInfo = false,
                StdLib = true,
                Target = Target.Library,
                WarningLevel = 0,
                EnhancedWarnings = false,
                Unsafe = true,
            };
            return new CompilerContext(settings, p);
        }

        public void AddAppDomainReferences()
        {
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                var assembly = assemblies[i];
                string name;
                try { name = assembly.GetName().Name; }
                catch { continue; }
                if (string.IsNullOrEmpty(name) || stdLib.Contains(name) || name == "completions")
                    continue;
                try { ReferenceAssembly(assembly); }
                catch { /* Some dynamic/game assemblies cannot be referenced; ignore that assembly. */ }
            }
        }
    }

    /// <summary>
    /// Per-session C# REPL evaluator with its own report printer. Must only be used on the Unity main thread.
    /// </summary>
    public sealed class CnexEvaluator : IDisposable
    {
        private CnexMonoEvaluator evaluator;
        private StringWriter reportWriter;
        private StringWriter outWriter;
        private StringWriter errWriter;
        private bool disposed;

        public CnexEvaluator()
        {
            Create();
        }

        private void Create()
        {
            reportWriter = new StringWriter();
            outWriter = new StringWriter();
            errWriter = new StringWriter();
            evaluator = new CnexMonoEvaluator(reportWriter);
            evaluator.InteractiveBaseClass = typeof(CnexInteractive);
            evaluator.AddAppDomainReferences();

            // Convenient defaults for runtime experiments. They stay for the lifetime of this session's REPL.
            CnexEvalOutcome init = EvaluateInternal(
                "using System;\nusing System.Linq;\nusing System.Collections.Generic;\nusing System.Reflection;\nusing UnityEngine;");
            if (!init.Ok)
            {
                // Initial usings should never fail. Keep the evaluator usable even if a game strips one assembly.
            }
        }

        public CnexEvalOutcome Evaluate(string code)
        {
            if (disposed) throw new ObjectDisposedException("CnexEvaluator");
            evaluator.AddAppDomainReferences();
            return EvaluateInternal(code);
        }

        private CnexEvalOutcome EvaluateInternal(string code)
        {
            reportWriter.GetStringBuilder().Length = 0;
            outWriter.GetStringBuilder().Length = 0;
            errWriter.GetStringBuilder().Length = 0;
            int errorsBefore = evaluator.Printer.ErrorsCount;
            int warningsBefore = evaluator.Printer.WarningsCount;

            var outcome = new CnexEvalOutcome();
            TextWriter originalOut = Console.Out;
            TextWriter originalError = Console.Error;
            Console.SetOut(outWriter);
            Console.SetError(errWriter);
            try
            {
                CompiledMethod compiled = null;
                try
                {
                    compiled = evaluator.Compile(code);
                }
                catch (Exception ex)
                {
                    outcome.Error = ex;
                    outcome.RuntimeError = false;
                }

                outcome.CompilerOutput = reportWriter.ToString();
                outcome.WarningCount = Math.Max(0, evaluator.Printer.WarningsCount - warningsBefore);
                outcome.ErrorCount = Math.Max(0, evaluator.Printer.ErrorsCount - errorsBefore);

                if (outcome.Error == null && outcome.ErrorCount > 0)
                {
                    outcome.Ok = false;
                    return outcome;
                }

                if (outcome.Error == null && compiled != null)
                {
                    object ret = null;
                    try
                    {
                        compiled.Invoke(ref ret);
                        outcome.Value = ret;
                    }
                    catch (Exception ex)
                    {
                        outcome.Error = Unwrap(ex);
                        outcome.RuntimeError = true;
                    }
                }

                if (outcome.Error == null && outcome.ErrorCount == 0)
                    outcome.Ok = true;
            }
            finally
            {
                Console.SetOut(originalOut);
                Console.SetError(originalError);
                outcome.StdOut = outWriter.ToString();
                outcome.StdErr = errWriter.ToString();
            }
            return outcome;
        }

        private static Exception Unwrap(Exception ex)
        {
            var tie = ex as TargetInvocationException;
            if (tie != null && tie.InnerException != null) return tie.InnerException;
            return ex;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            evaluator = null;
            reportWriter = null;
            outWriter = null;
            errWriter = null;
        }
    }
}
