// Secciones Acelerar, Herramientas y Equipo.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Netto
{
    public class TweakRow : INotifyPropertyChanged
    {
        readonly Tweak tweak;
        readonly Action<string> report;
        bool enabled;
        public TweakRow(Tweak tweak, Action<string> report) { this.tweak = tweak; this.report = report; enabled = tweak.Read(); }
        public event PropertyChangedEventHandler PropertyChanged;
        public string Name { get { return tweak.Name; } }
        public string Detail { get { return tweak.Detail; } }
        public bool Enabled
        {
            get { return enabled; }
            set
            {
                try
                {
                    tweak.Write(value);
                    string text = tweak.Name + (value ? ": activado." : ": desactivado.");
                    report(text);
                    History.Add("Acelerar", text);
                }
                catch (Exception ex) { report("No se ha podido cambiar: " + ex.Message); }
                enabled = tweak.Read();
                if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("Enabled"));
            }
        }
    }

    static class Lazy
    {
        /// <summary>Ejecuta la acción la primera vez que se abre la sección.</summary>
        public static void OnFirstOpen(Window window, string tabName, Action action)
        {
            var tabs = (TabControl)window.FindName("Tabs");
            var tab = (TabItem)window.FindName(tabName);
            bool opened = false;
            tabs.SelectionChanged += (s, e) =>
            {
                if (opened || e.OriginalSource != tabs || !tab.IsSelected) return;
                opened = true;
                action();
            };
        }
    }

    public class SpeedPage
    {
        readonly ItemsControl checks;
        readonly TextBlock status;
        readonly Button refresh;

        public SpeedPage(Window window)
        {
            checks = (ItemsControl)window.FindName("SpdChecks");
            status = (TextBlock)window.FindName("SpdStatus");
            refresh = (Button)window.FindName("SpdRefresh");
            var tweaks = (ItemsControl)window.FindName("SpdTweaks");
            refresh.Click += async (s, e) => await DiagnoseAsync();
            Lazy.OnFirstOpen(window, "SpdTab", async () =>
            {
                try { tweaks.ItemsSource = Tweak.List().Select(t => new TweakRow(t, m => status.Text = m)).ToList(); }
                catch (Exception ex) { status.Text = "No se han podido leer los ajustes: " + ex.Message; return; }
                await DiagnoseAsync();
            });
        }

        async Task DiagnoseAsync()
        {
            refresh.IsEnabled = false;
            status.Text = "Analizando el equipo…";
            try
            {
                var rows = await Task.Run(() => Computer.Diagnose());
                checks.ItemsSource = rows;
                int warnings = rows.Count(r => r.Warning);
                status.Text = warnings == 0 ? "No se ve nada que esté frenando el equipo." : warnings + (warnings == 1 ? " punto que conviene revisar." : " puntos que conviene revisar.");
            }
            catch (Exception ex) { status.Text = "El análisis ha fallado: " + ex.Message; }
            refresh.IsEnabled = true;
        }
    }

    public class ToolsPage
    {
        readonly Window window;
        readonly TextBlock status;

        public ToolsPage(Window window)
        {
            this.window = window;
            status = (TextBlock)window.FindName("TooStatus");
            var maintenance = (ItemsControl)window.FindName("TooMaintenance");
            var shortcuts = (ItemsControl)window.FindName("TooShortcuts");
            maintenance.ItemsSource = SystemTool.Maintenance();
            shortcuts.ItemsSource = SystemTool.Shortcuts();
            foreach (var list in new[] { maintenance, shortcuts })
                list.AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) =>
                {
                    var button = e.OriginalSource as Button;
                    var tool = button == null ? null : button.Tag as SystemTool;
                    if (tool != null) Run(tool);
                }));
        }

        void Run(SystemTool tool)
        {
            if (tool.Refresh != null) tool = tool.Refresh();
            if (tool.Blocked != null) { status.Text = tool.Blocked; return; }
            if (tool.Command != null)
            {
                if (tool.Admin && Winget.Busy) { status.Text = "Espera a que termine la instalación en marcha."; return; }
                if (MessageBox.Show(window, tool.Name + "\n\n" + (tool.Warning != null ? tool.Warning + "\n\n" : "") + "Se ejecutará en una ventana aparte:\n" + tool.Command
                    + "\n\n¿Continuar?", "Netto", MessageBoxButton.YesNo, tool.Warning != null ? MessageBoxImage.Warning : MessageBoxImage.Question,
                    tool.Warning != null ? MessageBoxResult.No : MessageBoxResult.Yes) != MessageBoxResult.Yes) return;
            }
            try
            {
                using (Process.Start(tool.StartInfo())) { }
                if (tool.Command != null) History.Add("Herramientas", tool.Name + ": ejecutado.");
                status.Text = tool.Command != null ? tool.Name + ": sigue el resultado en la otra ventana." : tool.Name + " abierto.";
            }
            catch (Win32Exception ex)
            {
                status.Text = ex.NativeErrorCode == 1223 ? "No se ha concedido el permiso de administrador." : "No se ha podido abrir: " + ex.Message;
            }
        }
    }

    public class ComputerPage
    {
        readonly ListView list;
        readonly TextBlock status;
        readonly Button refresh, copy;
        List<InfoRow> rows = new List<InfoRow>();

        public ComputerPage(Window window)
        {
            list = (ListView)window.FindName("PcList");
            status = (TextBlock)window.FindName("PcStatus");
            refresh = (Button)window.FindName("PcRefresh");
            copy = (Button)window.FindName("PcCopy");
            refresh.Click += async (s, e) => await LoadAsync();
            copy.Click += (s, e) =>
            {
                try { Clipboard.SetText(Computer.Report(rows)); status.Text = "Informe copiado."; }
                catch (COMException) { status.Text = "El portapapeles está ocupado. Inténtalo otra vez."; }
            };
            Lazy.OnFirstOpen(window, "PcTab", async () => await LoadAsync());
        }

        async Task LoadAsync()
        {
            refresh.IsEnabled = copy.IsEnabled = false;
            status.Text = "Leyendo los datos del equipo…";
            try
            {
                rows = await Task.Run(() => Computer.Describe());
                var view = new ListCollectionView(rows);
                view.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
                list.ItemsSource = view;
                status.Text = rows.Any(r => r.Warning) ? "Hay algo que revisar: mira lo que está en negrita." : "El informe no incluye tu nombre ni números de serie.";
            }
            catch (Exception ex) { status.Text = "No se han podido leer los datos: " + ex.Message; }
            refresh.IsEnabled = true;
            copy.IsEnabled = rows.Count > 0;
        }
    }
}
