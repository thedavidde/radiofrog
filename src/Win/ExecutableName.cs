using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.Text.RegularExpressions;

namespace Radiofrog.Win
{
    /// <summary>Old updaters replace the running file in place, retaining Radiolist.exe.</summary>
    public static class ExecutableName
    {
        public static bool IsLegacy(string path)
        {
            var name=Path.GetFileName(path);
            return name.Equals("Radiolist.exe",StringComparison.OrdinalIgnoreCase) || name.Equals("Radiolist-ARM64.exe",StringComparison.OrdinalIgnoreCase) || name.Equals("Radioist.exe",StringComparison.OrdinalIgnoreCase) || name.Equals("Sendewerk.exe",StringComparison.OrdinalIgnoreCase) || name.Equals("Sendewerk-ARM64.exe",StringComparison.OrdinalIgnoreCase);
        }
        /// <returns>True when a renamed instance was launched and this instance should exit.</returns>
        public static bool Migrate()
        {
            string original=null,target=null,sourceDirectory=null,targetDirectory=null,movedFile=null;
            bool directoryMoved=false,fileMoved=false;
            string previousWorkingDirectory=Environment.CurrentDirectory;
            try
            {
                original=Process.GetCurrentProcess().MainModule.FileName;
                sourceDirectory=Path.GetDirectoryName(original);
                string registered=null;
                using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Radiolist"))registered=key?.GetValue("InstallLocation") as string;
                string folder=Path.GetFileName(sourceDirectory.TrimEnd('\\','/'));
                bool legacyFolder=folder.Equals("Radiolist",StringComparison.OrdinalIgnoreCase)||folder.Equals("Radioist",StringComparison.OrdinalIgnoreCase)||folder.Equals("Sendewerk",StringComparison.OrdinalIgnoreCase);
                string defaultOld=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs",folder);
                bool moveDirectory=legacyFolder && (SamePath(sourceDirectory,registered)||SamePath(sourceDirectory,defaultOld));
                if(!IsLegacy(original)&&!moveDirectory)return false;
                targetDirectory=moveDirectory?Path.Combine(Path.GetDirectoryName(sourceDirectory),"Radiofrog"):sourceDirectory;
                target=Path.Combine(targetDirectory,IsLegacy(original)?"Radiofrog.exe":Path.GetFileName(original));
                if((moveDirectory&&Directory.Exists(targetDirectory)) || (IsLegacy(original)&&File.Exists(Path.Combine(sourceDirectory,"Radiofrog.exe")))) {
                    System.Windows.MessageBox.Show(global::Radiofrog.Core.L.T("Im Zielordner liegt bereits eine Radiofrog-Installation. Es wurde nichts überschrieben. Bitte den aktuellen Radiofrog-Installer verwenden, damit Programmordner und Verknüpfungen aktualisiert werden."),"Radiofrog – Programmordner",System.Windows.MessageBoxButton.OK,System.Windows.MessageBoxImage.Information);
                    return true;
                }
                if(moveDirectory){Environment.CurrentDirectory=Path.GetDirectoryName(sourceDirectory);Directory.Move(sourceDirectory,targetDirectory);directoryMoved=true;}
                movedFile=Path.Combine(targetDirectory,Path.GetFileName(original));
                if(IsLegacy(original)){File.Move(movedFile,target);fileMoved=true;}
                try { Process.Start(new ProcessStartInfo(target){UseShellExecute=true,WorkingDirectory=targetDirectory}); }
                catch {
                    if(fileMoved)File.Move(target,movedFile);
                    if(directoryMoved)Directory.Move(targetDirectory,sourceDirectory);
                    throw;
                }
                if(directoryMoved)RepairInstallation(sourceDirectory,targetDirectory,target);
                RepairShortcuts(original,target);
                StartupTrace.Mark(global::Radiofrog.Core.L.T("Programmdatei und Installationspfad nach Radiofrog migriert und neu gestartet"));
                return true;
            }
            catch(Exception ex)
            {
                // If an intermediate rename failed, restore the original folder when possible.
                if(directoryMoved && !Directory.Exists(sourceDirectory))try{Directory.Move(targetDirectory,sourceDirectory);}catch{}
                if(Directory.Exists(previousWorkingDirectory))try{Environment.CurrentDirectory=previousWorkingDirectory;}catch{}
                System.Windows.MessageBox.Show(global::Radiofrog.Core.L.T("Programmdatei oder Installationsordner konnten nicht nach Radiofrog umbenannt werden: ")+ex.Message+global::Radiofrog.Core.L.T("\nBitte den aktuellen Radiofrog-Installer verwenden. Vorhandene Einstellungen und Lizenzen werden dabei erhalten."),"Radiofrog – Programmordner",System.Windows.MessageBoxButton.OK,System.Windows.MessageBoxImage.Warning);
                return true;
            }
        }
        static bool SamePath(string a,string b)=>!string.IsNullOrEmpty(a)&&!string.IsNullOrEmpty(b)&&string.Equals(a.TrimEnd('\\','/'),b.TrimEnd('\\','/'),StringComparison.OrdinalIgnoreCase);
        static void RepairInstallation(string source,string target,string executable)
        {
            try {
                using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Radiolist",true)) {
                    if(key==null||!SamePath(key.GetValue("InstallLocation") as string,source))return;
                    foreach(var field in new[]{"UninstallString","QuietUninstallString"}) {
                        var value=key.GetValue(field) as string;
                        if(value!=null)key.SetValue(field,Regex.Replace(value,Regex.Escape(source),m=>target,RegexOptions.IgnoreCase));
                    }
                    key.SetValue("InstallLocation",target);key.SetValue("DisplayName",Core.ReleaseInfo.DisplayName);key.SetValue("DisplayIcon",executable);
                    key.SetValue("DisplayVersion",typeof(ExecutableName).Assembly.GetName().Version.ToString(3));
                }
            }catch(Exception ex){StartupTrace.Mark(global::Radiofrog.Core.L.T("Installationsdaten bitte über Installer erneuern: ")+ex.GetType().Name);}
        }
        static void RepairShortcuts(string original,string target)
        {
            object shell=null;
            try
            {
                var type=Type.GetTypeFromProgID("WScript.Shell");if(type==null)return;
                shell=Activator.CreateInstance(type);
                foreach(var directory in new[]{Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),Environment.GetFolderPath(Environment.SpecialFolder.Programs)})
                foreach(var name in new[]{"Radiolist.lnk","Radioist.lnk","Sendewerk.lnk","Radiofrog.lnk"})
                {
                    var path=Path.Combine(directory,name);if(!File.Exists(path))continue;
                    object link=null;
                    try
                    {
                        link=type.InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,shell,new object[]{path});
                        var lt=link.GetType();var old=lt.InvokeMember("TargetPath",BindingFlags.GetProperty,null,link,null) as string;
                        if(!string.Equals(old,original,StringComparison.OrdinalIgnoreCase))continue;
                        lt.InvokeMember("TargetPath",BindingFlags.SetProperty,null,link,new object[]{target});
                        lt.InvokeMember("IconLocation",BindingFlags.SetProperty,null,link,new object[]{target+",0"});
                        lt.InvokeMember("Save",BindingFlags.InvokeMethod,null,link,null);
                        var renamed=Path.Combine(directory,"Radiofrog.lnk");
                        if(!File.Exists(renamed))File.Move(path,renamed);
                    }
                    catch(Exception ex){StartupTrace.Mark(global::Radiofrog.Core.L.T("Verknüpfung bitte über Installer erneuern: ")+ex.GetType().Name);}
                    finally{if(link!=null&&Marshal.IsComObject(link))Marshal.ReleaseComObject(link);}
                }
            }
            catch(Exception ex){StartupTrace.Mark(global::Radiofrog.Core.L.T("Verknüpfungen bitte über Installer erneuern: ")+ex.GetType().Name);}
            finally{if(shell!=null&&Marshal.IsComObject(shell))Marshal.ReleaseComObject(shell);}
        }
    }
}
