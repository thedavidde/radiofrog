using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Radiofrog.Win.Plugins
{
    internal static class PluginProtocol
    {
        internal const int MaxFrames = 8192, MaxSamples = MaxFrames * 2;
        internal const int Input = 64, Output = Input + MaxSamples * 4, Bytes = Output + MaxSamples * 4;
        internal const int MaxMessage = 6 * 1024 * 1024;
        internal static string Read(StreamReader reader)
        {
            // Bounded framing also for a corrupted/native plug-in process; do not ReadLine unbounded.
            var text = new StringBuilder(); int c;
            while ((c = reader.Read()) != -1 && c != '\n') { if (text.Length >= MaxMessage) throw new InvalidDataException("VST3 message limit"); text.Append((char)c); }
            return c == -1 && text.Length == 0 ? null : text.ToString();
        }
    }

    internal static class PluginWorker
    {
        // Same executable, but a separate, disposable process. No license/user profile or engines
        // are initialized here, and only the private parent pipe can request plugin operations.
        internal static bool TryRun(string[] args)
        {
            if (args.Length < 2 || args[1] != "--vst3-worker") return false;
            if (args.Length != 4 || !Guid.TryParseExact(args[2], "N", out var token) || !int.TryParse(args[3], out var parentId)) return true;
            try { Run(token.ToString("N"), parentId); } catch { Environment.ExitCode = 1; }
            return true;
        }
        static void Run(string token, int parentId)
        {
            var parent = Process.GetProcessById(parentId);
            string name = "RadiofrogVst-" + token;
            using (var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut))
            using (var mapped = MemoryMappedFile.OpenExisting("Local\\" + name, MemoryMappedFileRights.ReadWrite))
            using (var memory = mapped.CreateViewAccessor(0, PluginProtocol.Bytes))
            using (var request = EventWaitHandle.OpenExisting("Local\\" + name + "-request"))
            using (var done = EventWaitHandle.OpenExisting("Local\\" + name + "-done"))
            using (var plugin = new Vst3Plugin())
            {
                pipe.Connect(5000);
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                bool loaded = false; volatileFlag run = new volatileFlag();
                var samples = new float[PluginProtocol.MaxSamples];
                PluginEditor editor = null;
                var audio = new Thread(() => {
                    try
                    {
                        Thread.CurrentThread.Priority = ThreadPriority.Highest;
                        while (run.Value)
                        {
                            if (!request.WaitOne(250)) continue;
                            int sequence = memory.ReadInt32(0), count = memory.ReadInt32(4);
                            int status = 0;
                            try
                            {
                                if (!loaded || count <= 0 || count > PluginProtocol.MaxSamples || (count & 1) != 0) throw new InvalidDataException();
                                memory.ReadArray(PluginProtocol.Input, samples, 0, count);
                                plugin.Process(samples, count);
                                memory.WriteArray(PluginProtocol.Output, samples, 0, count);
                            }
                            catch { status = 1; }
                            memory.Write(12, status); memory.Write(8, sequence); done.Set();
                        }
                    }
                    catch { Environment.Exit(2); }
                }) { IsBackground = true, Name = "Radiofrog VST3 DSP" };
                // Independent of the UI thread: even a hung editor/load must exit with its parent.
                var parentWatch = new Thread(() => {
                    while (run.Value) { Thread.Sleep(1000); try { if (parent.HasExited) Process.GetCurrentProcess().Kill(); } catch { Process.GetCurrentProcess().Kill(); } }
                }) { IsBackground = true, Name = "Radiofrog VST3 parent watch" };
                parentWatch.Start();
                audio.Start();
                var commands = new Thread(() => {
                    try
                    {
                        using (var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 4096, true))
                        using (var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, true) { AutoFlush = true })
                        {
                            string line;
                            while ((line = PluginProtocol.Read(reader)) != null)
                            {
                                var command = JObject.Parse(line);
                                JObject response = null;
                                app.Dispatcher.Invoke(() => {
                                    try
                                    {
                                        switch ((string)command["op"])
                                        {
                                            case "inspect": Radiofrog.Core.L.Configure((string)command["language"] ?? "de"); response = new JObject { ["classes"] = plugin.Inspect((string)command["path"]) }; break;
                                            case "load":
                                                if (loaded) throw new InvalidOperationException("Plugin already loaded");
                                                plugin.Load((string)command["classId"], (string)command["name"], (int)command["rate"], (string)command["componentState"], (string)command["controllerState"]); loaded = true;
                                                response = new JObject { ["parameters"] = JArray.FromObject(plugin.Parameters), ["values"] = plugin.Values(), ["latency"] = plugin.Latency }; break;
                                            case "values": response = new JObject { ["values"] = plugin.Values(), ["parameters"] = JArray.FromObject(plugin.Parameters) }; break;
                                            case "set": plugin.Set((uint)command["id"], (string)command["text"], (double?)command["value"]); response = new JObject { ["values"] = plugin.Values(), ["parameters"] = JArray.FromObject(plugin.Parameters) }; break;
                                            case "state": response = plugin.State(); break;
                                            case "editor":
                                                if (editor == null) { editor = new PluginEditor(plugin, new IntPtr(command.Value<long?>("owner") ?? 0)); editor.Closed += (_, __) => editor = null; editor.Show(); editor.Activate(); } else { if (editor.WindowState == WindowState.Minimized) editor.WindowState = WindowState.Normal; editor.Activate(); }
                                                response = new JObject(); break;
                                            case "quit": response = new JObject(); app.Dispatcher.BeginInvoke((Action)(() => app.Shutdown())); break;
                                            default: throw new InvalidDataException("Unknown VST3 operation");
                                        }
                                        response["ok"] = true;
                                    }
                                    catch (Exception ex) { response = new JObject { ["ok"] = false, ["error"] = ex.Message }; }
                                });
                                writer.WriteLine(response.ToString(Formatting.None));
                            }
                        }
                    }
                    catch { }
                    finally { app.Dispatcher.BeginInvoke((Action)(() => app.Shutdown())); }
                }) { IsBackground = true, Name = "Radiofrog VST3 control" };
                commands.Start(); app.Run(); run.Value = false; request.Set();
                // A stuck plug-in must not keep its worker alive after the parent closes it.
                if (!audio.Join(500)) Environment.Exit(0);
                editor?.Close();
            }
        }
        sealed class volatileFlag { internal volatile bool Value = true; }
    }
}
