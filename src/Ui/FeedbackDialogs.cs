using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Radiofrog.Win;

namespace Radiofrog.Ui
{
    public sealed class RotationDialog : Dlg
    {
        RotationDialog(NativeView v) : base(Window.GetWindow(v),global::Radiofrog.Core.L.T("Automatische laut.fm-Warnungen"),760)
        {
            Hint(global::Radiofrog.Core.L.T("Prüft bekannte gesendete Songs und die geplante Playlist ab jetzt: 3-Stunden-Fenster, Wiederholungen sowie Künstler- und Albumfolgen. Die Prüfung ist ein Hinweis und verhindert keinen Titelstart. Bei Assist, Pausen und manuellen Änderungen verschieben sich die angenommenen Zeiten. Fehlende API-Daten oder Tags machen die Prüfung unvollständig."));
            var text=new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=300,MaxHeight=500,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Text=global::Radiofrog.Core.L.T("Automatische Warnungen werden geladen …")};Field(global::Radiofrog.Core.L.T("Prüfergebnis"),text);
            var rows=v.Full?.Playlist??new System.Collections.Generic.List<PlItemDto>();
            text.Text=(v.Tick?.RotationStatus??global::Radiofrog.Core.L.T("Verlauf wird automatisch geladen."))+"\n\n"+string.Join("\n\n",rows.Where(x=>!string.IsNullOrEmpty(x.RotationWarning)||!string.IsNullOrEmpty(x.RotationNote)).Select(x=>(x.T?.Title??global::Radiofrog.Core.L.T("Titel"))+"\n"+x.RotationWarning+"\n"+x.RotationNote));
            FootBtn(global::Radiofrog.Core.L.T("Schließen"),Close,cancel:true);Loaded+=(_,__)=>text.Focus();
        }
        public static void Show(NativeView v)=>new RotationDialog(v).ShowDialog();
    }
}
