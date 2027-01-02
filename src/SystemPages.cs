// Secciones Registro y Windows y drivers.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Netto
{
    public class CheckRow : INotifyPropertyChanged
    {
        public readonly object Item;
        bool selected, canSelect;
        string state;
        public CheckRow(object item, string group, string name, string detail, bool canSelect, string state)
        {
            Item = item;
            Group = group;
            Name = name;
            Detail = detail;
            this.canSelect = canSelect;
            this.state = state;
        }
        public event PropertyChangedEventHandler PropertyChanged;
        void Changed(string name) { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(name)); }
        public string Group { get; private set; }
        public string Name { get; private set; }
        public string Detail { get; private set; }
        public bool CanSelect { get { return canSelect; } set { canSelect = value; if (!value) Selected = false; Changed("CanSelect"); } }
        public bool Selected { get { return selected; } set { selected = value && canSelect; Changed("Selected"); } }
        public string State { get { return state; } set { state = value; Changed("State"); } }
    }

    static class CheckList
    {
        public static void Show(ListView list, List<CheckRow> rows, Action refresh)
        {
            foreach (var row in rows) row.PropertyChanged += (s, e) => { if (e.PropertyName == "Selected") refresh(); };
            var view = new ListCollectionView(rows);
            view.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
            list.ItemsSource = view;
            refresh();
        }
    }

    public class RegistryPage
    {
        readonly Window window;
        readonly bool admin;
        readonly ListView list;
        readonly TextBlock status;
        readonly Button scan, mark, restore, clean;
        List<CheckRow> rows = new List<CheckRow>();
        bool busy;

        public RegistryPage(Window window, bool admin)
        {
            this.window = window;
            this.admin = admin;
            list = (ListView)window.FindName("RegList");
            status = (TextBlock)window.FindName("RegStatus");
            scan = (Button)window.FindName("RegScan");
            mark = (Button)window.FindName("RegMark");
            restore = (Button)window.FindName("RegRestore");
            clean = (Button)window.FindName("RegClean");
            scan.Click += async (s, e) => await ScanAsync();
            mark.Click += (s, e) => { foreach (var row in rows) row.Selected = true; };
            clean.Click += async (s, e) => await CleanAsync();
            restore.Click += async (s, e) => await RestoreAsync();
            Refresh();
        }

        void Refresh()
        {
            int count = rows.Count(r => r.Selected);
            clean.IsEnabled = !busy && count > 0;
            clean.Content = count > 0 ? "Copiar y borrar " + count : "Copiar y borrar";
            mark.IsEnabled = !busy && rows.Any(r => r.CanSelect);
            scan.IsEnabled = restore.IsEnabled = list.IsEnabled = !busy;
        }

        async Task<List<RegistryItem>> LoadAsync()
        {
            var items = await Task.Run(() => RegistryCleaner.Scan());
            rows = items.Select(i => new CheckRow(i, i.Group, i.Name, "Falta " + i.Target, admin || !i.NeedsAdmin,
                admin || !i.NeedsAdmin ? "" : "Requiere administrador")).ToList();
            CheckList.Show(list, rows, Refresh);
            return items;
        }

        async Task ScanAsync()
        {
            busy = true;
            Refresh();
            status.Text = "Analizando el registro…";
            string message;
            try
            {
                var items = await LoadAsync();
                message = items.Count == 0 ? "No hay entradas huérfanas." : items.Count + " entradas apuntan a archivos que ya no existen.";
            }
            catch (Exception ex) { message = "El análisis ha fallado: " + ex.Message; }
            busy = false;
            Refresh();
            status.Text = message;
        }

        async Task CleanAsync()
        {
            var chosen = rows.Where(r => r.Selected).Select(r => (RegistryItem)r.Item).ToList();
            if (chosen.Count == 0) return;
            string folder = RegistryCleaner.BackupFolder;
            if (MessageBox.Show(window, "Se van a borrar " + chosen.Count + " entradas del registro.\n\nAntes se guardará una copia en:\n" + folder
                + "\n\nSi la copia falla, no se borrará nada. ¿Continuar?", "Netto", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) != MessageBoxResult.Yes) return;
            busy = true;
            Refresh();
            status.Text = "Guardando la copia y limpiando…";
            string message;
            try
            {
                var result = await Task.Run(() => RegistryCleaner.Clean(chosen, folder));
                message = result.Deleted.Count + " entradas borradas." + (result.Skipped > 0 ? " " + result.Skipped + " omitidas." : "")
                    + (result.BackupFile != null ? " Copia: " + Path.GetFileName(result.BackupFile) : "");
                History.Add("Registro", message);
                await LoadAsync();
            }
            catch (Exception ex) { message = "La limpieza se ha detenido: " + ex.Message; }
            busy = false;
            Refresh();
            status.Text = message;
        }

        async Task RestoreAsync()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Elige una copia de Netto", Filter = "Copias del registro (registro-*.reg)|registro-*.reg" };
            if (Directory.Exists(RegistryCleaner.BackupFolder)) dialog.InitialDirectory = RegistryCleaner.BackupFolder;
            if (dialog.ShowDialog(window) != true) return;
            string file = dialog.FileName;
            string message;
            busy = true;
            Refresh();
            try
            {
                if (!admin && RegistryCleaner.TouchesMachine(file)) message = "Esta copia incluye entradas del sistema. Reinicia Netto como administrador para restaurarla.";
                else if (MessageBox.Show(window, "¿Restaurar en el registro el contenido de " + Path.GetFileName(file) + "?\n\nUsa solo copias creadas por ti.", "Netto",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) message = "Restauración cancelada.";
                else
                {
                    bool ok = await Task.Run(() => RegistryCleaner.Restore(file));
                    message = ok ? "Copia restaurada." : "Windows no ha podido restaurar la copia completa.";
                    History.Add("Registro", Path.GetFileName(file) + ": " + message);
                }
            }
            catch (Exception ex) { message = "No se ha podido restaurar: " + ex.Message; }
            busy = false;
            Refresh();
            status.Text = message;
        }
    }

    public class WindowsPage
    {
        readonly Window window;
        readonly bool admin;
        readonly ListView list;
        readonly TextBlock status;
        readonly Button search, mark, install;
        List<CheckRow> rows = new List<CheckRow>();
        bool searching, installing, stop;

        public WindowsPage(Window window, bool admin, Action restartAsAdmin)
        {
            this.window = window;
            this.admin = admin;
            list = (ListView)window.FindName("WinList");
            status = (TextBlock)window.FindName("WinStatus");
            search = (Button)window.FindName("WinSearch");
            mark = (Button)window.FindName("WinMark");
            install = (Button)window.FindName("WinInstall");
            search.Click += async (s, e) =>
            {
                if (installing) { stop = true; search.IsEnabled = false; status.Text = "Se detendrá al acabar la actualización actual…"; }
                else await SearchAsync();
            };
            mark.Click += (s, e) => { foreach (var row in rows.Where(r => !((WindowsUpdateItem)r.Item).IsDriver)) row.Selected = true; };
            install.Click += async (s, e) => { if (admin) await InstallAsync(); else restartAsAdmin(); };
            window.Closing += (s, e) =>
            {
                if (!installing) return;
                e.Cancel = true;
                stop = true;
                status.Text = "Hay una actualización en marcha. Podrás cerrar Netto cuando termine.";
            };
            if (!admin) status.Text = "Pulsa Buscar para ver qué actualizaciones faltan. Para instalarlas hace falta ser administrador.";
            Refresh();
        }

        void Refresh()
        {
            bool idle = !searching && !installing;
            int count = rows.Count(r => r.Selected);
            install.IsEnabled = idle && (!admin || count > 0);
            install.Content = !admin ? "Reiniciar como administrador" : count > 0 ? "Instalar " + count : "Instalar";
            mark.IsEnabled = idle && rows.Any(r => r.CanSelect && !((WindowsUpdateItem)r.Item).IsDriver);
            list.IsEnabled = !installing;
            search.IsEnabled = !searching && !stop;
            search.Content = installing ? "Detener" : "Buscar";
        }

        async Task SearchAsync()
        {
            searching = true;
            rows = new List<CheckRow>();
            CheckList.Show(list, rows, Refresh);
            status.Text = "Consultando Windows Update. Puede tardar varios minutos…";
            string message;
            try
            {
                var found = await Task.Run(() => WindowsUpdates.Search());
                rows = found.OrderBy(u => u.IsDriver).Select(u => new CheckRow(u, u.IsDriver ? "Controladores" : "Windows", u.Title, u.Detail,
                    admin, admin ? "" : "Requiere administrador")).ToList();
                CheckList.Show(list, rows, Refresh);
                int drivers = found.Count(u => u.IsDriver);
                message = found.Count == 0 ? "Windows y los controladores están al día." : (found.Count - drivers) + " de Windows y " + drivers + " de controladores.";
                if (await Task.Run(() => WindowsUpdates.RestartPending())) message += " Hay un reinicio pendiente.";
            }
            catch (COMException ex) { message = "No se ha podido consultar Windows Update: " + WindowsUpdates.Explain(ex.ErrorCode) + "."; }
            catch (Exception ex) { message = "No se ha podido consultar Windows Update: " + ex.Message; }
            searching = false;
            Refresh();
            status.Text = message;
        }

        async Task InstallAsync()
        {
            var chosen = rows.Where(r => r.Selected).ToList();
            if (chosen.Count == 0) return;
            if (Winget.Busy) { status.Text = "Espera a que termine la otra instalación en marcha."; return; }
            bool drivers = chosen.Any(r => ((WindowsUpdateItem)r.Item).IsDriver);
            if (MessageBox.Show(window, "Se van a descargar e instalar:\n\n" + string.Join("\n", chosen.Take(12).Select(r => "•  " + r.Name))
                + (chosen.Count > 12 ? "\n…y " + (chosen.Count - 12) + " más" : "")
                + (drivers ? "\n\nHay controladores: si tu equipo funciona bien, no hace falta cambiarlos. Con uno de pantalla o de red puede haber un corte breve." : "")
                + "\n\nNetto no reiniciará el equipo. Al continuar aceptas las licencias. ¿Continuar?",
                "Netto", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;

            installing = true;
            stop = false;
            Winget.Busy = true;
            Refresh();
            int done = 0, failed = 0;
            bool reboot = false;
            foreach (var row in chosen)
            {
                if (stop) break;
                status.Text = "Instalando " + (done + failed + 1) + " de " + chosen.Count + ". Puede tardar bastante…";
                row.State = "Instalando…";
                try
                {
                    var item = (WindowsUpdateItem)row.Item;
                    var result = await Task.Run(() => WindowsUpdates.Install(item));
                    row.State = result.Message;
                    if (result.Ok) { done++; row.CanSelect = false; } else failed++;
                    reboot |= result.Reboot;
                }
                catch (Exception ex) { row.State = "Error: " + ex.Message; failed++; }
                History.Add("Windows y drivers", row.Name + ": " + row.State + ".");
            }
            bool stopped = stop;
            installing = false;
            stop = false;
            Winget.Busy = false;
            Refresh();
            status.Text = (stopped ? "Detenido. " : "") + done + (done == 1 ? " instalada." : " instaladas.")
                + (failed > 0 ? " " + failed + " con errores: mira la columna Estado." : "")
                + (reboot ? " Reinicia el equipo cuando puedas para terminar." : "");
        }
    }
}
