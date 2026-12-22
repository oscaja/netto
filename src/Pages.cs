// Secciones de la ventana: archivos grandes, duplicados, inicio y programas.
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
using System.Windows.Data;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace Netto
{
    public class FileRow : INotifyPropertyChanged
    {
        public readonly FileInfo Info;
        bool selected;
        public FileRow(FileInfo info, string group) { Info = info; Group = group; }
        public event PropertyChangedEventHandler PropertyChanged;
        public string Group { get; private set; }
        public string Path { get { return Info.FullName; } }
        public string Name { get { return Info.Name; } }
        public string Folder { get { return Info.DirectoryName; } }
        public string SizeText { get { return Format.Bytes(Info.Length); } }
        public string Modified { get { return Info.LastWriteTime.ToShortDateString(); } }
        public bool Selected
        {
            get { return selected; }
            set
            {
                selected = value;
                if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("Selected"));
            }
        }
    }

    public class FilePage
    {
        const int MaxShown = 500;
        readonly Window window;
        readonly bool duplicates;
        readonly Action changed;
        readonly TextBlock pathText, status;
        readonly Button search, folder, delete;
        readonly ListView list;
        string root = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        List<FileRow> rows = new List<FileRow>();
        List<List<FileRow>> groups = new List<List<FileRow>>();
        CancellationTokenSource cancel;

        public FilePage(Window window, string prefix, bool duplicates, Action changed)
        {
            this.window = window;
            this.duplicates = duplicates;
            this.changed = changed;
            pathText = (TextBlock)window.FindName(prefix + "Path");
            status = (TextBlock)window.FindName(prefix + "Status");
            search = (Button)window.FindName(prefix + "Search");
            folder = (Button)window.FindName(prefix + "Folder");
            delete = (Button)window.FindName(prefix + "Delete");
            list = (ListView)window.FindName(prefix + "List");
            pathText.Text = root;

            search.Click += async (s, e) => { if (cancel != null) cancel.Cancel(); else await SearchAsync(); };
            folder.Click += (s, e) => ChooseFolder();
            delete.Click += async (s, e) => await DeleteAsync();
            ((Button)window.FindName(prefix + "Show")).Click += (s, e) => ShowInExplorer();
            if (duplicates) ((Button)window.FindName(prefix + "Mark")).Click += (s, e) =>
            {
                foreach (var g in groups) for (int i = 0; i < g.Count; i++) g[i].Selected = i > 0;
            };
            window.Closing += (s, e) => { if (cancel != null) cancel.Cancel(); };
        }

        void ChooseFolder()
        {
            using (var dialog = new Forms.FolderBrowserDialog { SelectedPath = root, ShowNewFolderButton = false })
            {
                if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
                if (UserFiles.BelongsToPrograms(dialog.SelectedPath))
                {
                    status.Text = "Esa carpeta es de Windows o de los programas. Elige otra.";
                    return;
                }
                root = dialog.SelectedPath;
                pathText.Text = root;
            }
        }

        async Task SearchAsync()
        {
            cancel = new CancellationTokenSource();
            var token = cancel.Token;
            Show(new List<List<FileRow>>());
            search.Content = "Cancelar";
            folder.IsEnabled = false;
            status.Text = duplicates ? "Buscando y comparando. Puede tardar varios minutos…" : "Buscando…";
            string message;
            try
            {
                string from = root;
                if (duplicates)
                {
                    var found = await Task.Run(() => UserFiles.FindDuplicates(UserFiles.Find(from, 1 << 20, token), token), token);
                    long wasted = found.Sum(g => g[0].Length * (g.Count - 1));
                    Show(found.Take(MaxShown).Select((g, i) =>
                    {
                        string title = (i + 1) + ".  " + g.Count + " copias de " + Format.Bytes(g[0].Length);
                        return g.Select(f => new FileRow(f, title)).ToList();
                    }).ToList());
                    message = found.Count == 0 ? "No hay duplicados." : found.Count + " grupos. Sobran " + Format.Bytes(wasted) + "."
                        + (found.Count > MaxShown ? " Se muestran los " + MaxShown + " mayores." : "");
                }
                else
                {
                    var found = await Task.Run(() => UserFiles.Find(from, 100L << 20, token).OrderByDescending(f => f.Length).ToList(), token);
                    Show(found.Take(MaxShown).Select(f => new List<FileRow> { new FileRow(f, "") }).ToList());
                    message = found.Count == 0 ? "No hay archivos de más de 100 MB." : found.Count + " archivos, " + Format.Bytes(found.Sum(f => f.Length)) + "."
                        + (found.Count > MaxShown ? " Se muestran los " + MaxShown + " mayores." : "");
                }
            }
            catch (OperationCanceledException) { message = "Búsqueda cancelada."; }
            catch (Exception ex) { message = "La búsqueda ha fallado: " + ex.Message; }
            cancel = null;
            search.Content = "Buscar";
            folder.IsEnabled = true;
            status.Text = message;
        }

        void Show(List<List<FileRow>> newGroups)
        {
            groups = newGroups;
            rows = groups.SelectMany(g => g).ToList();
            foreach (var row in rows) row.PropertyChanged += (s, e) => UpdateDelete();
            var view = new ListCollectionView(rows);
            if (duplicates) view.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
            list.ItemsSource = view;
            UpdateDelete();
        }

        void UpdateDelete()
        {
            long bytes = 0;
            int count = 0;
            foreach (var row in rows) if (row.Selected) { count++; bytes += row.Info.Length; }
            delete.IsEnabled = count > 0;
            delete.Content = count > 0 ? "Enviar " + Format.Bytes(bytes) + " a la papelera" : "Enviar a la papelera";
        }

        void ShowInExplorer()
        {
            var row = list.SelectedItem as FileRow ?? rows.FirstOrDefault(r => r.Selected);
            if (row == null) { status.Text = "Selecciona antes un archivo de la lista."; return; }
            if (!File.Exists(row.Path)) { status.Text = "Ese archivo ya no existe."; return; }
            string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            Process.Start(explorer, "/select,\"" + row.Path + "\"");
        }

        async Task DeleteAsync()
        {
            var chosen = rows.Where(r => r.Selected).ToList();
            if (chosen.Count == 0) return;
            if (duplicates && groups.Any(g => g.All(r => r.Selected)))
            {
                MessageBox.Show(window, "En algún grupo están marcadas todas las copias. Deja al menos una sin marcar.", "Netto",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show(window, "¿Enviar " + chosen.Count + " archivos a la papelera?\n\nEl espacio se libera al vaciarla.", "Netto",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;

            search.IsEnabled = false;
            list.IsEnabled = false;
            delete.IsEnabled = false;
            status.Text = "Enviando a la papelera…";
            IntPtr owner = new WindowInteropHelper(window).Handle;
            var current = groups;
            string message;
            try
            {
                var gone = await Task.Run(() =>
                {
                    var paths = new List<string>();
                    foreach (var g in current)
                    {
                        var marked = g.Where(r => r.Selected).Select(r => r.Info).ToList();
                        if (marked.Count == 0) continue;
                        var ok = duplicates ? UserFiles.SafeToRemove(g.Select(r => r.Info).ToList(), marked)
                            : marked.Where(UserFiles.Unchanged).ToList();
                        paths.AddRange(ok.Select(f => f.FullName));
                    }
                    return new HashSet<string>(UserFiles.SendToRecycleBin(paths, owner));
                });
                var left = current.Select(g => g.Where(r => !gone.Contains(r.Path)).ToList())
                    .Where(g => g.Count > (duplicates ? 1 : 0)).ToList();
                Show(left);
                int skipped = chosen.Count - gone.Count;
                if (gone.Count > 0) History.Add(duplicates ? "Duplicados" : "Archivos grandes", gone.Count + " archivos enviados a la papelera, "
                    + Format.Bytes(chosen.Where(r => gone.Contains(r.Path)).Sum(r => r.Info.Length)) + ".");
                message = gone.Count + " archivos en la papelera." + (skipped > 0 ? " " + skipped + " omitidos: en uso o modificados." : "");
            }
            catch (Exception ex) { message = "No se ha podido completar: " + ex.Message; }
            search.IsEnabled = true;
            list.IsEnabled = true;
            UpdateDelete();
            status.Text = message;
            changed();
        }
    }

    public class StartupRow : INotifyPropertyChanged
    {
        readonly StartupItem item;
        readonly Action<string> report;
        readonly Func<string, bool> confirm;
        public StartupRow(StartupItem item, bool admin, Action<string> report, Func<string, bool> confirm)
        {
            this.item = item;
            this.confirm = confirm;
            this.report = report;
            CanChange = admin || !item.AllUsers;
        }
        public event PropertyChangedEventHandler PropertyChanged;
        public string Name { get { return item.Name; } }
        public string Command { get { return item.Command; } }
        public string Group { get { return item.Group; } }
        public string Scope { get { return item.Scope ?? (item.AllUsers ? "Todos los usuarios" : "Tu usuario"); } }
        public bool CanChange { get; private set; }
        public bool Enabled
        {
            get { return item.Enabled; }
            set
            {
                try
                {
                    if (value || !item.IsService || confirm(item.Name))
                    {
                        StartupItems.SetEnabled(item, value);
                        string text = item.Name + (value ? " arrancará con Windows." : " ya no arrancará con Windows.");
                        report(text);
                        History.Add("Inicio", text);
                    }
                }
                catch (UnauthorizedAccessException) { report("Cambiar " + item.Name + " requiere reiniciar Netto como administrador, desde Limpieza."); }
                catch (Exception ex) { report("No se ha podido cambiar " + item.Name + ": " + ex.Message); }
                if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("Enabled"));
            }
        }
    }

    public class StartupPage
    {
        public StartupPage(Window window, bool admin)
        {
            var status = (TextBlock)window.FindName("StartStatus");
            Func<string, bool> confirm = name => MessageBox.Show(window, "¿Quitar " + name + " del arranque?\n\nPuede ser parte de un controlador, una VPN o un programa que lo necesita. "
                + "Pasará a inicio manual al reiniciar, y aquí podrás volver a activarlo.", "Netto", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
            Lazy.OnFirstOpen(window, "StaTab", async () =>
            {
                status.Text = "Leyendo qué arranca con Windows…";
                var failed = new List<string>();
                var items = await Task.Run(() =>
                {
                    var all = new List<StartupItem>();
                    Action<string, Func<List<StartupItem>>> add = (what, read) =>
                    {
                        try { all.AddRange(read()); }
                        catch (Exception) { failed.Add(what); } // una lista que falla no oculta las demás
                    };
                    add("programas", StartupItems.List);
                    add("tareas", StartupExtras.Tasks);
                    add("servicios", StartupExtras.ServiceList);
                    return all;
                });
                var view = new ListCollectionView(items.Select(i => new StartupRow(i, admin, m => status.Text = m, confirm)).ToList());
                view.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
                ((ListView)window.FindName("StartList")).ItemsSource = view;
                status.Text = items.Count(i => i.Enabled) + " activos de " + items.Count + "."
                    + (failed.Count > 0 ? " No se han podido leer: " + string.Join(", ", failed) + "." : "")
                    + (admin ? "" : " Para cambiar servicios y lo de todos los usuarios, reinicia Netto como administrador desde Limpieza.");
            });
        }
    }

    public class ProgramsPage
    {
        readonly Window window;
        readonly ListView list;
        readonly TextBlock status;
        readonly TextBox filter;
        readonly CheckBox onlyStore;
        List<InstalledProgram> programs = new List<InstalledProgram>();

        public ProgramsPage(Window window)
        {
            this.window = window;
            list = (ListView)window.FindName("AppList");
            status = (TextBlock)window.FindName("AppStatus");
            filter = (TextBox)window.FindName("AppFilter");
            var remove = (Button)window.FindName("AppRemove");
            list.SelectionChanged += (s, e) => remove.IsEnabled = list.SelectedItem != null;
            filter.TextChanged += (s, e) => ApplyFilter();
            remove.Click += async (s, e) =>
            {
                var program = list.SelectedItem as InstalledProgram;
                if (program != null && program.Family != null) await RemoveStoreAppAsync(program); else Uninstall();
            };
            onlyStore = (CheckBox)window.FindName("AppStore");
            onlyStore.Click += (s, e) => ApplyFilter();
            ((Button)window.FindName("AppReload")).Click += (s, e) => Reload();
            Reload();
        }

        void Reload()
        {
            try { programs = InstalledProgram.List().Concat(StoreApps.List()).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList(); ApplyFilter(); }
            catch (Exception ex) { status.Text = "No se ha podido leer la lista: " + ex.Message; }
        }

        void ApplyFilter()
        {
            var shown = programs.Where(p => (onlyStore.IsChecked != true || p.Family != null) && (p.Name + " " + p.Publisher).IndexOf(filter.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
            list.ItemsSource = shown;
            status.Text = shown.Count + " programas.";
        }

        async Task RemoveStoreAppAsync(InstalledProgram app)
        {
            if (Winget.Busy) { status.Text = "Espera a que termine la instalación en marcha."; return; }
            if (MessageBox.Show(window, "¿Quitar " + app.Name + "?\n\nSe borrarán también sus datos guardados en este equipo. Podrás volver a instalarla desde Microsoft Store.", "Netto",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            status.Text = "Quitando " + app.Name + "…";
            Winget.Busy = true;
            list.IsEnabled = false;
            string message;
            try
            {
                bool gone = await Task.Run(() => StoreApps.Remove(app.Family));
                message = gone ? app.Name + " quitada." : "Windows no ha dejado quitar " + app.Name + ". Ciérrala e inténtalo otra vez.";
                if (gone) History.Add("Programas", message);
            }
            catch (Exception ex) { message = "No se ha podido quitar: " + ex.Message; }
            Winget.Busy = false;
            list.IsEnabled = true;
            Reload();
            status.Text = message;
        }

        void Uninstall()
        {
            var program = list.SelectedItem as InstalledProgram;
            if (program == null) return;
            var command = Command.Parse(program.UninstallString);
            if (command == null) { status.Text = "Este programa no indica cómo desinstalarse."; return; }
            if (MessageBox.Show(window, "¿Desinstalar " + program.Name + "?\n\nSe ejecutará:\n" + command.File + " " + command.Arguments, "Netto",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            try
            {
                Process.Start(new ProcessStartInfo(command.File, command.Arguments) { UseShellExecute = true });
                History.Add("Programas", "Abierto el desinstalador de " + program.Name + ".");
                status.Text = "Desinstalador abierto. Al terminar, pulsa Actualizar lista.";
            }
            catch (Exception ex) { status.Text = "No se ha podido abrir el desinstalador: " + ex.Message; }
        }
    }
}

namespace Netto
{
    public class UpdatesPage
    {
        readonly Window window;
        readonly ListView list;
        readonly TextBlock status;
        readonly Button search, mark, install;
        List<UpdateRow> rows = new List<UpdateRow>();
        CancellationTokenSource searching;
        bool installing, stop;

        public UpdatesPage(Window window)
        {
            this.window = window;
            list = (ListView)window.FindName("UpdList");
            status = (TextBlock)window.FindName("UpdStatus");
            search = (Button)window.FindName("UpdSearch");
            mark = (Button)window.FindName("UpdMark");
            install = (Button)window.FindName("UpdInstall");
            search.Click += async (s, e) =>
            {
                if (searching != null) searching.Cancel();
                else if (installing) { stop = true; search.IsEnabled = false; status.Text = "Se detendrá al acabar el programa actual…"; }
                else await SearchAsync();
            };
            mark.Click += (s, e) => { foreach (var row in rows.Where(r => !r.Update.OnlyByHand)) row.Selected = true; };
            install.Click += async (s, e) => await InstallAsync();
            window.Closing += (s, e) =>
            {
                if (searching != null) searching.Cancel();
                if (!installing) return;
                e.Cancel = true;
                stop = true;
                status.Text = "Hay una actualización en marcha. Podrás cerrar Netto cuando termine.";
            };
            if (Winget.FindExe() == null)
            {
                search.IsEnabled = false;
                status.Text = "Hace falta winget. Instala «Instalador de aplicación» desde Microsoft Store.";
            }
            Refresh();
        }

        void Refresh()
        {
            int count = rows.Count(r => r.Selected);
            install.IsEnabled = count > 0 && !installing;
            install.Content = count > 0 ? "Actualizar " + count : "Actualizar";
            mark.IsEnabled = !installing && rows.Any(r => !r.Update.OnlyByHand && !r.Done && !r.RetryIsUseless);
            list.IsEnabled = !installing;
        }

        void Show(List<AvailableUpdate> updates)
        {
            rows = updates.Select(u => new UpdateRow(u)).ToList();
            foreach (var row in rows) row.PropertyChanged += (s, e) => { if (e.PropertyName == "Selected") Refresh(); };
            list.ItemsSource = rows;
            Refresh();
        }

        async Task SearchAsync()
        {
            searching = new CancellationTokenSource();
            var token = searching.Token;
            Show(new List<AvailableUpdate>());
            search.Content = "Cancelar";
            status.Text = "Consultando winget…";
            string message;
            try
            {
                int unreadable = 0;
                var found = await Task.Run(() => Winget.List(token, out unreadable), token);
                Show(found);
                message = (found.Count == 0 ? "No hay actualizaciones." : found.Count + " actualizaciones disponibles.")
                    + (unreadable > 0 ? " " + unreadable + " no se han podido leer." : "");
            }
            catch (OperationCanceledException) { message = "Búsqueda cancelada."; }
            catch (Exception ex) { message = "No se ha podido consultar winget: " + ex.Message; }
            searching = null;
            search.Content = "Buscar";
            status.Text = message;
        }

        async Task InstallAsync()
        {
            var chosen = rows.Where(r => r.Selected).ToList();
            if (chosen.Count == 0 || searching != null) return;
            if (Winget.Busy) { status.Text = "Espera a que terminen las instalaciones en marcha."; return; }
            if (MessageBox.Show(window, "Se van a descargar e instalar " + chosen.Count + " actualizaciones:\n\n"
                + string.Join("\n", chosen.Take(15).Select(r => "•  " + r.Name + "  " + r.Available))
                + (chosen.Count > 15 ? "\n…y " + (chosen.Count - 15) + " más" : "")
                + "\n\nGuarda tu trabajo: algunos programas pueden cerrarse. Al continuar aceptas las licencias de estos programas. ¿Continuar?",
                "Netto", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;

            installing = true;
            stop = false;
            Winget.Busy = true;
            search.Content = "Detener";
            Refresh();
            int done = 0, manual = 0, failed = 0;
            foreach (var row in chosen)
            {
                if (stop) break;
                status.Text = "Actualizando " + (done + manual + failed + 1) + " de " + chosen.Count + ": " + row.Name + "…";
                row.State = "Actualizando…";
                try
                {
                    string id = row.Update.Id;
                    int code = await Task.Run(() => Winget.Upgrade(id));
                    row.State = await Task.Run(() => Winget.Describe(code));
                    row.Done = Winget.Succeeded(code);
                    if (Winget.RetryIsUseless(code)) { row.RetryIsUseless = true; row.Selected = false; }
                }
                catch (Exception ex) { row.State = "Error: " + ex.Message; }
                History.Add("Aplicaciones", row.Name + ": " + row.State + ".");
                if (row.Done) { done++; row.Selected = false; } else if (row.RetryIsUseless) manual++; else failed++;
            }
            installing = false;
            Winget.Busy = false;
            search.Content = "Buscar";
            search.IsEnabled = true;
            Refresh();
            status.Text = (stop ? "Detenido. " : "") + Winget.Summary(done, manual, failed);
        }
    }
}
