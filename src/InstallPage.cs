// Sección Instalar: aplicaciones propuestas y búsqueda en todo el catálogo de winget.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Netto
{
    public class InstallPage
    {
        readonly Window window;
        readonly ListView list;
        readonly TextBlock status;
        readonly TextBox query;
        readonly ComboBox group;
        readonly Button search, back, install;
        List<InstallRow> rows = new List<InstallRow>();
        HashSet<string> installed;
        CancellationTokenSource working;
        const string AllGroups = "Todas las categorías";
        bool installing, stop, showingCatalog;

        public InstallPage(Window window)
        {
            this.window = window;
            list = (ListView)window.FindName("InsList");
            status = (TextBlock)window.FindName("InsStatus");
            query = (TextBox)window.FindName("InsQuery");
            group = (ComboBox)window.FindName("InsGroup");
            group.ItemsSource = new[] { AllGroups }.Concat(AppCatalog.Create().Select(a => a.Group).Distinct()).ToList();
            group.SelectedIndex = 0;
            search = (Button)window.FindName("InsSearch");
            back = (Button)window.FindName("InsBack");
            install = (Button)window.FindName("InsInstall");

            search.Click += async (s, e) =>
            {
                if (working != null) working.Cancel();
                else if (installing) { stop = true; search.IsEnabled = false; status.Text = "Se detendrá al acabar la aplicación actual…"; }
                else await SearchAsync();
            };
            query.TextChanged += (s, e) => Filter();
            group.SelectionChanged += (s, e) => Filter();
            query.KeyDown += async (s, e) =>
            {
                if (e.Key == Key.Enter && working == null && !installing && search.IsEnabled) await SearchAsync();
            };
            back.Click += (s, e) => ShowCatalog();
            install.Click += async (s, e) => await InstallAsync();
            list.SelectionChanged += (s, e) =>
            {
                var row = list.SelectedItem as InstallRow;
                if (row != null && working == null && !installing) status.Text = "winget " + Winget.InstallArguments(row.Entry.Id);
            };
            window.Closing += (s, e) =>
            {
                if (working != null) working.Cancel();
                if (!installing) return;
                e.Cancel = true;
                stop = true;
                status.Text = "Hay una instalación en marcha. Podrás cerrar Netto cuando termine.";
            };

            ShowCatalog();
            if (Winget.FindExe() == null)
            {
                search.IsEnabled = false;
                list.IsEnabled = false;
                status.Text = "Hace falta winget. Instala «Instalador de aplicación» desde Microsoft Store.";
                return;
            }
            // Saber qué está instalado tarda unos segundos: se consulta al abrir la sección, no al arrancar.
            var tabs = (TabControl)window.FindName("Tabs");
            var tab = (TabItem)window.FindName("InsTab");
            tabs.SelectionChanged += async (s, e) =>
            {
                if (e.OriginalSource == tabs && tab.IsSelected && installed == null && working == null) await LoadInstalledAsync();
            };
        }

        void Refresh()
        {
            bool idle = working == null && !installing;
            int count = rows.Count(r => r.Selected);
            install.IsEnabled = idle && count > 0;
            install.Content = count > 0 ? "Instalar " + count : "Instalar";
            list.IsEnabled = !installing;
            query.IsEnabled = idle;
            group.IsEnabled = idle;
            back.IsEnabled = idle;
            search.Content = installing ? "Detener" : working != null ? "Cancelar" : "Buscar en winget";
        }

        void Show(IEnumerable<AppEntry> entries)
        {
            showingCatalog = false;
            group.Visibility = Visibility.Collapsed;
            rows = entries.Select(a => new InstallRow(a) { Installed = installed != null && installed.Contains(a.Id) }).ToList();
            foreach (var row in rows) row.PropertyChanged += (s, e) => { if (e.PropertyName == "Selected") Refresh(); };
            var view = new ListCollectionView(rows);
            view.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
            list.ItemsSource = view;
            Refresh();
        }

        void ShowCatalog()
        {
            var apps = AppCatalog.Create();
            back.Visibility = Visibility.Collapsed;
            query.Text = "";
            Show(apps);
            group.SelectedIndex = 0;
            group.Visibility = Visibility.Visible;
            showingCatalog = true;
            status.Text = apps.Count + " aplicaciones propuestas. Escribe para filtrarlas o busca en winget para ver más.";
        }

        /// <summary>Filtra las propuestas mientras se escribe. Lo marcado sigue marcado aunque no se vea.</summary>
        void Filter()
        {
            if (!showingCatalog) return;
            var view = (ListCollectionView)list.ItemsSource;
            string text = query.Text, only = group.SelectedIndex > 0 ? (string)group.SelectedItem : null;
            view.Filter = item =>
            {
                var app = ((InstallRow)item).Entry;
                return (only == null || app.Group == only) && AppCatalog.Matches(app, text);
            };
            status.Text = view.Count == 0 ? "Ninguna propuesta coincide. Pulsa Buscar en winget para mirar en todo el catálogo."
                : view.Count + " de " + rows.Count + " propuestas.";
        }

        /// <summary>Muestra las aplicaciones de una copia y marca las que faltan. Devuelve false si la sección está ocupada.</summary>
        public async Task<bool> ShowCopyAsync(List<AppEntry> apps, int skipped)
        {
            if (working != null || installing || !search.IsEnabled) return false;
            query.Text = "";
            Show(apps);
            back.Visibility = Visibility.Visible;
            var loading = installed == null ? LoadInstalledAsync() : null; // antes de abrir la sección, que también lo pide
            ((TabControl)window.FindName("Tabs")).SelectedItem = window.FindName("InsTab");
            if (loading != null) await loading;
            if (installed == null) return true; // el motivo ya está en pantalla
            foreach (var row in rows) row.Selected = true; // las instaladas no se dejan marcar
            int missing = rows.Count(r => r.Selected);
            status.Text = (missing == 0 ? "Ya tienes todas las de la copia." : "Faltan " + missing + " de " + apps.Count + ". Desmarca las que no quieras.")
                + (skipped > 0 ? " Se han descartado " + skipped + " que no son de winget." : "");
            return true;
        }

        async Task LoadInstalledAsync()
        {
            working = new CancellationTokenSource();
            var token = working.Token;
            Refresh();
            status.Text = "Comprobando qué tienes instalado…";
            string message = "Marca lo que quieras instalar.";
            try
            {
                installed = await Task.Run(() =>
                {
                    var ids = Winget.InstalledIds(token);
                    var names = InstalledProgram.List().Select(p => p.Name).ToList();
                    foreach (var app in AppCatalog.Create())
                        if (names.Any(n => Winget.MatchesInstalledName(app.Name, n))) ids.Add(app.Id);
                    return ids;
                }, token);
                foreach (var row in rows) row.Installed = installed.Contains(row.Entry.Id);
            }
            catch (OperationCanceledException) { message = "Comprobación cancelada."; }
            catch (Exception ex) { message = "No se ha podido saber qué está instalado: " + ex.Message; }
            working = null;
            Refresh();
            status.Text = message;
        }

        async Task SearchAsync()
        {
            string text = Winget.CleanQuery(query.Text);
            if (text.Length < 2) { status.Text = "Escribe al menos dos letras."; return; }
            working = new CancellationTokenSource();
            var token = working.Token;
            Show(new AppEntry[0]);
            back.Visibility = Visibility.Visible;
            status.Text = "Buscando «" + text + "»…";
            string message;
            try
            {
                var found = await Task.Run(() => Winget.Search(text, token), token);
                Show(found);
                message = found.Count == 0 ? "No hay resultados para «" + text + "»."
                    : found.Count + " resultados. Comprueba el identificador: indica quién publica cada aplicación.";
            }
            catch (OperationCanceledException) { message = "Búsqueda cancelada."; }
            catch (Exception ex) { message = "No se ha podido consultar winget: " + ex.Message; }
            working = null;
            Refresh();
            status.Text = message;
        }

        async Task InstallAsync()
        {
            var chosen = rows.Where(r => r.Selected).ToList();
            if (chosen.Count == 0) return;
            if (Winget.Busy) { status.Text = "Espera a que terminen las actualizaciones en marcha."; return; }
            if (MessageBox.Show(window, "Se van a descargar e instalar:\n\n"
                + string.Join("\n", chosen.Take(15).Select(r => "•  " + r.Name + "  (" + r.Entry.Id + ")"))
                + (chosen.Count > 15 ? "\n…y " + (chosen.Count - 15) + " más" : "")
                + "\n\nAlgunas pedirán permiso de administrador. Al continuar aceptas sus licencias. ¿Continuar?",
                "Netto", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;

            installing = true;
            stop = false;
            Winget.Busy = true;
            Refresh();
            int done = 0, failed = 0;
            foreach (var row in chosen)
            {
                if (stop) break;
                status.Text = "Instalando " + (done + failed + 1) + " de " + chosen.Count + ": " + row.Name + "…";
                row.State = "Instalando…";
                try
                {
                    string id = row.Entry.Id;
                    int code = await Task.Run(() => Winget.Install(id));
                    string text = await Task.Run(() => Winget.DescribeInstall(code));
                    if (Winget.IsInstalledAfter(code))
                    {
                        row.Installed = true;
                        if (installed != null) installed.Add(id);
                        done++;
                    }
                    else failed++;
                    row.State = text;
                }
                catch (Exception ex) { row.State = "Error: " + ex.Message; failed++; }
                History.Add("Instalar", row.Name + ": " + row.State + ".");
            }
            installing = false;
            Winget.Busy = false;
            search.IsEnabled = true;
            Refresh();
            status.Text = (stop ? "Detenido. " : "") + done + (done == 1 ? " instalada." : " instaladas.")
                + (failed > 0 ? " " + failed + " con errores: mira la columna Estado." : "");
        }
    }
}
