using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Radiofrog.Core;

namespace Radiofrog.Win
{
    /// <summary>
    /// Was die Bridge vom Betriebssystem braucht – unter Windows erfüllt das MainWindow (WPF), unter Linux die GTK-Hülle.
    /// Dadurch läuft dieselbe Bridge (alle Befehle und Zustandsnachrichten) auf beiden Systemen.
    /// </summary>
    public interface IBridgeHost
    {
        void PostJson(string json);
        void SaveSettings();
        void ApplyThemePref(string mode);
        void Close();
        void ForceClose();
        /// <summary>Datei-Dialoge. Unter Linux null: dort wählt die Oberfläche selbst und schickt den Pfad mit.</summary>
        string[] OpenFiles(string title, string[] filters, bool multi);
        string SaveFile(string title, string filter, string name);
        string PickFolder(string title);
        void OpenFolder(string path);
        void OpenUrl(string url);
        /// <summary>Statusmeldung über den Screenreader/Braille ausgeben.</summary>
        void SayStatus(string text, bool urgent);
        List<string> ExpandFiles(IEnumerable<string> paths);
        IDecoderFactory Decoders { get; }
    }

    public interface IAudioHostInfo
    {
        string OutputStatus { get; }
        string CueStatus { get; }
        string MonitorStatus { get; }
        bool UsingClock { get; }
        void Start();
        object Outputs();
        object Captures();
    }

    public interface IMidiHostInfo
    {
        bool Connected { get; }
        string Status { get; }
        void Connect();
        Action<int, int, int> Learn { get; set; }
        List<string> InputDevices();
        List<string> OutputDevices();
    }

    public interface IUpdaterHost
    {
        Task<object> CheckAsync();
        Task<string> InstallAsync(Action<long, long> progress);
    }
}
