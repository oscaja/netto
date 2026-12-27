// Sección Publicidad y extras.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Netto
{
    public class ExtraRow : INotifyPropertyChanged
    {
        public readonly WindowsExtra Extra;
        readonly Action<ExtraRow, bool> change;
        bool enabled;
        public ExtraRow(WindowsExtra extra, Action<ExtraRow, bool> change) { Extra = extra; this.change = change; enabled = extra.Read(); }
        public event PropertyChangedEventHandler PropertyChanged;
        public string Name { get { return Extra.Name; } }
        public string Group { get { return Extra.Group; } }
        public string Detail { get { return Extra.Detail + (Extra.NeedsAdmin ? " Pide permiso de administrador." : ""); } }
        public bool Enabled { get { return enabled; } set { if (value != enabled) change(this, value); } }

        /// <summary>Enseña lo que de verdad hay en Windows, se haya podido cambiar o no.</summary>
        public void Refresh()
        {
            enabled = Extra.Read();
            if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("Enabled"));
        }
    }

    public class StoreAppRow : INotifyPropertyChanged
    {
        public readonly StoreApp App;
        readonly Action changed;
        bool selected;
        public StoreAppRow(StoreApp app, Action changed) { App = app; this.changed = changed; }
        public event PropertyChangedEventHandler PropertyChanged;
        public string Name { get { return App.Name; } }
        public string Detail { get { return App.Detail; } }
        public bool Selected
        {
            get { return selected; }
            set
            {
                selected = value;
                changed();
                if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("Selected"));
            }
        }
    }

    public class ExtrasPage
    {
        readonly Window window;
        readonly ItemsControl list, apps, removed;
        readonly TextBlock status;
        readonly FrameworkElement body, removedPanel, none;
        readonly Button ads, undo, mark, remove;
        List<ExtraRow> rows = new List<ExtraRow>();
        List<StoreAppRow> installed = new List<StoreAppRow>();
        List<ExtraRow> last = new List<ExtraRow>();

        public ExtrasPage(Window window)
        {
            this.window = window;
            list = (ItemsControl)window.FindName("ExtList");
            apps = (ItemsControl)window.FindName("ExtApps");
            removed = (ItemsControl)window.FindName("ExtRemoved");
            removedPanel = (FrameworkElement)window.FindName("ExtRemovedPanel");
            none = (FrameworkElement)window.FindName("ExtNone");
            body = (FrameworkElement)window.FindName("ExtBody");
            status = (TextBlock)window.FindName("ExtStatus");
            ads = (Button)window.FindName("ExtAds");
            undo = (Button)window.FindName("ExtUndo");
            mark = (Button)window.FindName("ExtMark");
            remove = (Button)window.FindName("ExtRemove");
            ads.Click += async (s, e) => await TurnOffAdsAsync();
            undo.Click += async (s, e) =>
            {
                var back = last;
                if (await ApplyAsync(back, true, "Deshecho: " + Count(back.Count) + " de nuevo.")) SetLast(new List<ExtraRow>());
            };
            mark.Click += (s, e) => { foreach (var row in installed) row.Selected = row.App.Dispensable; };
            remove.Click += async (s, e) => await RemoveAsync();
            removed.AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var button = e.OriginalSource as Button;
                var app = button == null ? null : button.Tag as StoreApp;
                if (app == null) return;
                try { using (Process.Start(new ProcessStartInfo(app.StoreAddress) { UseShellExecute = true })) { } status.Text = "Instala " + app.Name + " desde Microsoft Store."; }
                catch (Win32Exception ex) { status.Text = "No se ha podido abrir Microsoft Store: " + ex.Message; }
            }));
            // Se vuelve a leer en cada visita: las aplicaciones pueden haber cambiado en Programas o en la tienda.
            var tabs = (TabControl)window.FindName("Tabs");
            var tab = (TabItem)window.FindName("ExtTab");
            tabs.SelectionChanged += async (s, e) => { if (e.OriginalSource == tabs && tab.IsSelected && body.IsEnabled) await LoadAsync(); };
        }

        static string Count(int n) { return n == 1 ? "1 función activada" : n + " funciones activadas"; }

        void SetLast(List<ExtraRow> changed)
        {
            last = changed;
            undo.Visibility = changed.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        async Task LoadAsync()
        {
            try
            {
                if (rows.Count == 0)
                {
                    rows = WindowsExtra.List().Select(x => new ExtraRow(x, Change)).ToList();
                    var view = new ListCollectionView(rows);
                    view.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
                    list.ItemsSource = view;
                }
                else foreach (var row in rows) row.Refresh();
                Count();
                await LoadAppsAsync();
            }
            catch (Exception ex) { status.Text = "No se han podido leer los ajustes: " + ex.Message; }
        }

        void Count()
        {
            int on = rows.Count(r => r.Extra.Ads && r.Enabled);
            ads.IsEnabled = on > 0;
            status.Text = on == 0 ? "La publicidad de Windows está apagada." : on == 1 ? "Queda 1 tipo de publicidad activo." : "Quedan " + on + " tipos de publicidad activos.";
        }

        async Task LoadAppsAsync()
        {
            var found = await Task.Run(() => StoreApps.Installed());
            var gone = await Task.Run(() => StoreApps.Removed());
            installed = found.Select(a => new StoreAppRow(a, () => remove.IsEnabled = installed.Any(r => r.Selected))).ToList();
            apps.ItemsSource = installed;
            none.Visibility = installed.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            mark.IsEnabled = installed.Any(r => r.App.Dispensable);
            remove.IsEnabled = false;
            removed.ItemsSource = gone;
            removedPanel.Visibility = gone.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        async void Change(ExtraRow row, bool on)
        {
            if (!on && row.Extra.Warning != null && MessageBox.Show(window, row.Extra.Warning + "\n\n¿Continuar?", "Netto", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                // El cambio de la casilla todavía está en marcha: se corrige cuando termine.
                await System.Windows.Threading.Dispatcher.Yield();
                row.Refresh();
                return;
            }
            await System.Windows.Threading.Dispatcher.Yield();
            await ApplyAsync(new List<ExtraRow> { row }, on, row.Name + (on ? ": activado." : ": desactivado."));
        }

        async Task TurnOffAdsAsync()
        {
            var chosen = rows.Where(r => r.Extra.Ads && r.Enabled).ToList();
            if (chosen.Count == 0) return;
            if (MessageBox.Show(window, "Se apagará:\n\n" + string.Join("\n", chosen.Select(r => "• " + r.Name)) + "\n\nPuedes volver a activar cada una cuando quieras. ¿Continuar?", "Netto",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes) return;
            if (await ApplyAsync(chosen, false, "Publicidad apagada: " + string.Join(", ", chosen.Select(r => r.Name)) + ".")) SetLast(chosen);
        }

        async Task<bool> ApplyAsync(List<ExtraRow> changed, bool on, string done)
        {
            body.IsEnabled = ads.IsEnabled = undo.IsEnabled = false;
            string message = done;
            bool ok = false;
            try
            {
                var extras = changed.Select(r => r.Extra).ToList();
                await Task.Run(() => WindowsExtra.Apply(extras, on));
                History.Add("Publicidad y extras", done);
                ok = true;
            }
            catch (Win32Exception ex) { message = ex.NativeErrorCode == 1223 ? "No se ha cambiado nada: falta el permiso de administrador." : "No se ha podido cambiar: " + ex.Message; }
            catch (Exception ex) { message = "No se ha podido cambiar: " + ex.Message; }
            foreach (var row in rows) row.Refresh();
            body.IsEnabled = undo.IsEnabled = true;
            Count();
            status.Text = changed.Count > 1 && ok && !on ? "Publicidad apagada. Algunos cambios se notan al reiniciar." : message;
            return ok;
        }

        async Task RemoveAsync()
        {
            var chosen = installed.Where(r => r.Selected).Select(r => r.App).ToList();
            if (chosen.Count == 0) return;
            if (Winget.Busy) { status.Text = "Espera a que termine la instalación en marcha."; return; }
            if (MessageBox.Show(window, "Se quitarán de tu usuario:\n\n" + string.Join("\n", chosen.Select(a => "• " + a.Name))
                + "\n\nSe borrarán también los datos que guardan en este equipo. Podrás volver a instalar desde Microsoft Store las que Microsoft siga ofreciendo. ¿Continuar?", "Netto",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            Winget.Busy = true;
            body.IsEnabled = ads.IsEnabled = undo.IsEnabled = false;
            var failed = new List<string>();
            int count = 0;
            foreach (var app in chosen)
            {
                status.Text = "Quitando " + app.Name + " (" + ++count + " de " + chosen.Count + ")…";
                try
                {
                    if (await Task.Run(() => StoreApps.Remove(app.Family))) History.Add("Publicidad y extras", app.Name + " quitada.");
                    else failed.Add(app.Name);
                }
                catch (Exception) { failed.Add(app.Name); }
            }
            Winget.Busy = false;
            body.IsEnabled = undo.IsEnabled = true;
            Count();
            int done = chosen.Count - failed.Count;
            string text = (done == 1 ? "1 aplicación quitada." : done + " aplicaciones quitadas.") + (failed.Count == 0 ? "" : " Windows no ha dejado quitar: " + string.Join(", ", failed) + ".");
            try { await LoadAppsAsync(); }
            catch (Exception ex) { text += " No se ha podido releer la lista: " + ex.Message; }
            status.Text = text;
        }
    }
}
