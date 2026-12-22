// Sección Historial.
using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Netto
{
    public class HistoryPage
    {
        public HistoryPage(Window window)
        {
            var list = (ListView)window.FindName("HisList");
            var status = (TextBlock)window.FindName("HisStatus");
            var open = (Button)window.FindName("HisOpen");
            var clear = (Button)window.FindName("HisClear");
            var tabs = (TabControl)window.FindName("Tabs");
            var tab = (TabItem)window.FindName("HisTab");
            Action load = () =>
            {
                try
                {
                    var entries = History.Read();
                    list.ItemsSource = entries;
                    open.IsEnabled = clear.IsEnabled = entries.Count > 0;
                    status.Text = entries.Count == 0 ? "Aún no hay nada anotado." : entries.Count == 1 ? "1 anotación." : entries.Count + " anotaciones.";
                }
                catch (Exception ex) { status.Text = "No se ha podido leer el historial: " + ex.Message; }
            };
            tabs.SelectionChanged += (s, e) => { if (e.OriginalSource == tabs && tab.IsSelected) load(); };
            open.Click += (s, e) =>
            {
                if (!File.Exists(History.FilePath)) { load(); return; }
                using (Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "/select,\"" + History.FilePath + "\"")) { }
            };
            clear.Click += (s, e) =>
            {
                if (MessageBox.Show(window, "¿Borrar el historial de Netto?\n\nNo deshace los cambios anotados, solo borra la lista.", "Netto",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                try { History.Clear(); load(); }
                catch (Exception ex) { status.Text = "No se ha podido borrar: " + ex.Message; }
            };
        }
    }
}
