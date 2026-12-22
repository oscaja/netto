// Secciones Cambio de PC y Mapa del disco.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Forms = System.Windows.Forms;

namespace Netto
{
    public class StepRow
    {
        public string Name { get; set; }
        public string Detail { get; set; }
        public string Action { get; set; }
        public Func<Task> Run;
    }

    public class TransferPage
    {
        readonly Window window;
        readonly InstallPage install;
        readonly TextBlock status;
        readonly Button cancelButton;
        readonly ItemsControl[] lists;
        CancellationTokenSource saving;
        bool busy;
        string lastFolder;

        public TransferPage(Window window, InstallPage install)
        {
            this.window = window;
            this.install = install;
            status = (TextBlock)window.FindName("TraStatus");
            cancelButton = (Button)window.FindName("TraCancel");
            lists = new[] { (ItemsControl)window.FindName("TraSave"), (ItemsControl)window.FindName("TraRestore") };
            lists[0].ItemsSource = new[]
            {
                new StepRow { Name = "Guardar copia", Action = "Guardar…", Run = SaveAsync,
                    Detail = "Lista de aplicaciones que winget puede reinstalar, controladores del equipo y lista de todos tus programas." }
            };
            lists[1].ItemsSource = new[]
            {
                new StepRow { Name = "Recuperar aplicaciones", Action = "Abrir…", Run = OpenAppsAsync,
                    Detail = "Elige aplicaciones.json. Verás la lista en Instalar y decidirás cuáles poner." },
                new StepRow { Name = "Recuperar controladores", Action = "Abrir…", Run = RestoreDriversAsync,
                    Detail = "Solo para el mismo modelo de equipo. En uno distinto, usa Windows y drivers." }
            };
            foreach (var list in lists)
                list.AddHandler(Button.ClickEvent, new RoutedEventHandler(async (s, e) =>
                {
                    var button = e.OriginalSource as Button;
                    var step = button == null ? null : button.Tag as StepRow;
                    if (step == null || busy) return;
                    SetBusy(true);
                    try { await step.Run(); }
                    catch (Exception ex) { status.Text = "No se ha podido completar: " + ex.Message; }
                    SetBusy(false);
                }));
            cancelButton.Click += (s, e) => { if (saving != null) saving.Cancel(); };
            window.Closing += (s, e) => { if (saving != null) saving.Cancel(); };
        }

        void SetBusy(bool value)
        {
            busy = value;
            foreach (var list in lists) list.IsEnabled = !value;
        }

        string ChooseFolder(string text, bool create)
        {
            using (var dialog = new Forms.FolderBrowserDialog { Description = text, ShowNewFolderButton = create, SelectedPath = lastFolder ?? "" })
            {
                if (dialog.ShowDialog() != Forms.DialogResult.OK) return null;
                return lastFolder = dialog.SelectedPath;
            }
        }

        async Task SaveAsync()
        {
            string parent = ChooseFolder("Dónde guardar la copia. Mejor un USB o un disco externo.", true);
            if (parent == null) return;
            string root = Path.GetPathRoot(parent);
            if (root.Length == 3 && new DriveInfo(root).AvailableFreeSpace < Transfer.SpaceNeeded)
            {
                status.Text = "Hacen falta " + Format.Bytes(Transfer.SpaceNeeded) + " libres en " + root.TrimEnd('\\') + " para guardar los controladores con margen.";
                return;
            }
            saving = new CancellationTokenSource();
            var token = saving.Token;
            cancelButton.Visibility = Visibility.Visible;
            try
            {
                var result = await Task.Run(() => Transfer.Save(parent, m => window.Dispatcher.BeginInvoke(new Action(() => status.Text = m)), token));
                History.Add("Cambio de PC", "Copia guardada: " + result.Apps + " aplicaciones y " + result.Drivers + " controladores.");
                bool system = root.Equals(Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase);
                status.Text = "Guardado en " + Path.GetFileName(result.Folder) + ": " + result.Apps + " aplicaciones y " + result.Drivers + " controladores."
                    + (result.Problems.Count > 0 ? " No se ha podido guardar: " + string.Join(", ", result.Problems) + "." : "")
                    + (system ? " Está en el disco de Windows: cópiala a otro disco antes de formatear." : "");
            }
            catch (OperationCanceledException) { status.Text = "Cancelado. La copia ha quedado incompleta: puedes borrar su carpeta."; }
            finally
            {
                saving = null;
                cancelButton.Visibility = Visibility.Collapsed;
            }
        }

        async Task OpenAppsAsync()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Elige la lista de aplicaciones", Filter = "Lista de aplicaciones (*.json)|*.json" };
            if (dialog.ShowDialog(window) != true) return;
            int skipped = 0;
            string file = dialog.FileName;
            var apps = await Task.Run(() => Transfer.ReadApps(File.ReadAllText(file), out skipped));
            if (apps.Count == 0) { status.Text = "Esa lista no tiene aplicaciones de winget."; return; }
            status.Text = await install.ShowCopyAsync(apps, skipped) ? "" : "La sección Instalar está ocupada. Inténtalo cuando termine.";
        }

        async Task RestoreDriversAsync()
        {
            if (Winget.Busy) { status.Text = "Espera a que termine la instalación en marcha."; return; }
            string chosen = ChooseFolder("Carpeta de la copia de Netto", false);
            if (chosen == null) return;
            string drivers = Transfer.FindDrivers(chosen);
            if (drivers == null) { status.Text = "En esa carpeta no hay controladores."; return; }
            string saved = Transfer.SavedModel(drivers), here = await Task.Run(() => Transfer.Model());
            bool other = saved != null && saved != here;
            if (MessageBox.Show(window, (other ? "Esta copia es de otro modelo: " + saved + ". Este equipo es " + here + ".\n\n"
                    : saved == null ? "No consta de qué equipo es esta copia.\n\n" : "")
                + "Windows instalará los controladores de esta carpeta que correspondan a tus dispositivos. Usa solo copias hechas por ti.\n\n" + drivers + "\n\n¿Continuar?", "Netto",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            status.Text = "Instalando los controladores en otra ventana…";
            Winget.Busy = true;
            try
            {
                int code = await Task.Run(() =>
                {
                    using (var process = Process.Start(Transfer.RestoreDrivers(drivers)))
                    {
                        process.WaitForExit();
                        return process.ExitCode;
                    }
                });
                status.Text = Transfer.DescribeRestore(code);
                History.Add("Cambio de PC", status.Text);
            }
            catch (Win32Exception ex)
            {
                status.Text = ex.NativeErrorCode == 1223 ? "No se ha concedido el permiso de administrador." : "No se ha podido abrir: " + ex.Message;
            }
            finally { Winget.Busy = false; }
        }
    }

    public class MapRow
    {
        /// <summary>Null en la fila de archivos sueltos.</summary>
        public FolderSize Folder;
        public string Name { get; set; }
        public string SizeText { get; set; }
        public string FilesText { get; set; }
        public double Percent { get; set; }
        public string PercentText { get { return Percent == 0 ? "" : Percent < 1 ? "<1 %" : Percent.ToString("N0") + " %"; } }

        public static List<MapRow> List(FolderSize folder)
        {
            Func<long, double> percent = b => folder.Bytes == 0 ? 0 : 100.0 * b / folder.Bytes;
            var rows = folder.Folders.Select(f => new { f.Bytes, Row = new MapRow { Folder = f, Name = f.Name, SizeText = f.Unreadable ? "Sin permiso" : Format.Bytes(f.Bytes),
                FilesText = f.Unreadable ? "" : f.Files.ToString("N0"), Percent = percent(f.Bytes) } }).ToList();
            if (folder.OwnFiles > 0) rows.Add(new { Bytes = folder.OwnBytes, Row = new MapRow { Name = "Archivos de esta carpeta", SizeText = Format.Bytes(folder.OwnBytes),
                FilesText = folder.OwnFiles.ToString("N0"), Percent = percent(folder.OwnBytes) } });
            return rows.OrderByDescending(r => r.Bytes).Select(r => r.Row).ToList();
        }
    }

    public class MapPage
    {
        readonly TextBlock path, status;
        readonly Button folder, start, up, show;
        readonly ListView list;
        string root = Path.GetPathRoot(Environment.SystemDirectory);
        FolderSize current;
        CancellationTokenSource cancel;

        public MapPage(Window window)
        {
            path = (TextBlock)window.FindName("MapPath");
            status = (TextBlock)window.FindName("MapStatus");
            folder = (Button)window.FindName("MapFolder");
            start = (Button)window.FindName("MapStart");
            up = (Button)window.FindName("MapUp");
            show = (Button)window.FindName("MapShow");
            list = (ListView)window.FindName("MapList");
            path.Text = root;
            folder.Click += (s, e) => ChooseFolder();
            start.Click += async (s, e) => { if (cancel != null) cancel.Cancel(); else await ScanAsync(); };
            up.Click += (s, e) => { if (current != null && current.Parent != null) Open(current.Parent, current); };
            show.Click += (s, e) => ShowInExplorer();
            list.MouseDoubleClick += (s, e) => { if (ItemsControl.ContainerFromElement(list, e.OriginalSource as DependencyObject) is ListViewItem) Enter(); };
            list.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { Enter(); e.Handled = true; }
                else if (e.Key == Key.Back && up.IsEnabled) { Open(current.Parent, current); e.Handled = true; }
            };
            window.Closing += (s, e) => { if (cancel != null) cancel.Cancel(); };
        }

        void ChooseFolder()
        {
            using (var dialog = new Forms.FolderBrowserDialog { SelectedPath = root, ShowNewFolderButton = false })
            {
                if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
                root = path.Text = dialog.SelectedPath;
                current = null;
                list.ItemsSource = null;
                up.IsEnabled = show.IsEnabled = false;
                status.Text = "Pulsa Medir para ver qué ocupa más.";
            }
        }

        void Enter()
        {
            var row = list.SelectedItem as MapRow;
            if (row != null && row.Folder != null && !row.Folder.Unreadable && cancel == null) Open(row.Folder, null);
        }

        void Open(FolderSize target, FolderSize select)
        {
            current = target;
            path.Text = target.Path;
            var rows = MapRow.List(target);
            list.ItemsSource = rows;
            up.IsEnabled = target.Parent != null;
            show.IsEnabled = true;
            var chosen = rows.FirstOrDefault(r => select != null && r.Folder == select) ?? rows.FirstOrDefault();
            if (chosen == null) return;
            list.SelectedItem = chosen;
            list.ScrollIntoView(chosen);
            list.UpdateLayout();
            var item = list.ItemContainerGenerator.ContainerFromItem(chosen) as ListViewItem;
            if (item != null) item.Focus();
        }

        void ShowInExplorer()
        {
            var row = list.SelectedItem as MapRow;
            string target = row != null && row.Folder != null ? row.Folder.Path : current.Path;
            if (!Directory.Exists(target)) { status.Text = "Esa carpeta ya no existe."; return; }
            using (Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + target + "\"")) { }
        }

        async Task ScanAsync()
        {
            cancel = new CancellationTokenSource();
            var token = cancel.Token;
            start.Content = "Cancelar";
            folder.IsEnabled = up.IsEnabled = show.IsEnabled = list.IsEnabled = false;
            var map = new DiskMap();
            string from = root, message;
            FolderSize found = null;
            try
            {
                var scan = Task.Run(() => map.Scan(from, token));
                while (await Task.WhenAny(scan, Task.Delay(400)) != scan) status.Text = "Midiendo… " + map.Read.ToString("N0") + " carpetas.";
                found = await scan;
                message = Format.Bytes(found.Bytes) + " en " + found.Files.ToString("N0") + " archivos. Doble clic para entrar en una carpeta."
                    + (map.Unreadable > 0 ? " " + map.Unreadable.ToString("N0") + " carpetas protegidas sin medir." : "");
            }
            catch (OperationCanceledException) { message = "Medición cancelada."; }
            catch (Exception ex) { message = "No se ha podido medir: " + ex.Message; }
            cancel = null;
            start.Content = "Medir";
            folder.IsEnabled = list.IsEnabled = true;
            if (found != null) Open(found, null);
            else if (current != null) { up.IsEnabled = current.Parent != null; show.IsEnabled = true; }
            status.Text = message;
        }
    }
}
