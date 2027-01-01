using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Radiofrog.Core;
namespace Radiofrog.Ui
{
    // Windows-key gestures need OS registration; active main window only, never in other programs/dialogs.
    public sealed class WindowsHotkeys
    {
        [DllImport("user32.dll",SetLastError=true)]static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
        [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr window,int id);
        readonly Window _window;readonly Action<string> _execute,_warn;readonly Func<IDictionary<string,string>> _keys;
        readonly Dictionary<int,string> _registered=new Dictionary<int,string>();readonly HashSet<string> _warned=new HashSet<string>();
        HwndSource _source;IntPtr _handle;
        public WindowsHotkeys(Window window,Action<string> execute,Func<IDictionary<string,string>> keys,Action<string> warn){_window=window;_execute=execute;_keys=keys;_warn=warn;window.Activated+=(_,__)=>Refresh();window.Deactivated+=(_,__)=>Clear();window.Closed+=(_,__)=>{Clear();_source?.RemoveHook(Hook);};}
        void Clear(){foreach(var id in _registered.Keys)try{UnregisterHotKey(_handle,id);}catch{} _registered.Clear();}
        public void Refresh(){Clear();if(!_window.IsActive)return;_handle=new WindowInteropHelper(_window).Handle;if(_handle==IntPtr.Zero)return;if(_source==null){_source=HwndSource.FromHwnd(_handle);_source?.AddHook(Hook);}var keys=_keys();if(keys==null)return;int id=0x5200;
            foreach(var pair in keys){var combo=Hotkeys.Normalize(pair.Key);if(combo==null||!combo.Contains("Win+")||string.IsNullOrWhiteSpace(pair.Value))continue;
                try{string name=combo.Substring(combo.LastIndexOf('+')+1);if(name.StartsWith("Arrow"))name=name.Substring(5);Key key=(Key)new KeyConverter().ConvertFromInvariantString(name);uint mods=8|0x4000u;if(combo.Contains("Ctrl+"))mods|=2;if(combo.Contains("Alt+"))mods|=1;if(combo.Contains("Shift+"))mods|=4;int current=id++;
                    if(RegisterHotKey(_handle,current,mods,(uint)KeyInterop.VirtualKeyFromKey(key)))_registered[current]=pair.Value;else if(_warned.Add(combo))_warn(combo+global::Radiofrog.Core.L.T(" ist von Windows oder einem anderen Programm belegt und konnte nicht aktiviert werden. Bitte eine andere Kombination wählen."));
                }catch{if(_warned.Add(combo))_warn(global::Radiofrog.Core.L.T("Windows-Tastenkombination nicht verfügbar: ")+combo);}
            }
        }
        IntPtr Hook(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled){if(message==0x0312&&_window.IsActive&&_window.IsEnabled&&_registered.TryGetValue(wParam.ToInt32(),out var command)){handled=true;_execute(command);}return IntPtr.Zero;}
    }
}
