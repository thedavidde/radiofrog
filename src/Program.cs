using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Radiofrog
{
    /// <summary>Einstiegspunkt: lädt eingebettete DLLs (NAudio, WPF-UI …) aus der Exe – Radiofrog ist eine einzige Datei.</summary>
    public static class Program
    {
        static readonly Dictionary<string, Assembly> Loaded = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);

        [STAThread]
        public static void Main()
        {
            AppDomain.CurrentDomain.AssemblyResolve += ResolveEmbedded;
            if (RunPluginWorker()) return;
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--engine") > 0) { Environment.ExitCode = RunEngine(); return; }
            StartupTrace.Mark("Programmeinstieg");
            Run();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool RunPluginWorker() => Win.Plugins.PluginWorker.TryRun(Environment.GetCommandLineArgs());

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int RunEngine() => Win.EngineMode.Run();

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Run()
        {
            if(Win.ExecutableName.Migrate())return;
            var app = new App();
            app.InitializeComponent();
            app.Run();
        }

        static Assembly ResolveEmbedded(object sender, ResolveEventArgs e)
        {
            var name = new AssemblyName(e.Name).Name;
            if (name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)) return null;
            lock (Loaded)
            {
                if (Loaded.TryGetValue(name, out var cached)) return cached;
                using (var stream = typeof(Program).Assembly.GetManifestResourceStream("deps." + name + ".dll"))
                {
                    if (stream == null) return null;
                    using (var ms = new MemoryStream())
                    {
                        stream.CopyTo(ms);
                        var asm = Assembly.Load(ms.ToArray());
                        Loaded[name] = asm;
                        return asm;
                    }
                }
            }
        }
    }
}
