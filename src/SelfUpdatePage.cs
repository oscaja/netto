// Sección Actualizar Netto y aviso de versión nueva en la cabecera.
using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Netto
{
    public class SelfUpdatePage
    {
        readonly Window window;
        readonly Button notice, check, install;
        readonly TextBlock status, title, notes;
        readonly Func<bool> busy;
        readonly string exe = Assembly.GetExecutingAssembly().Location;
        readonly Version current = Assembly.GetExecutingAssembly().GetName().Version;
        readonly CancellationTokenSource closing = new CancellationTokenSource();
        NettoRelease release;
        bool working, installing, closeAfter, restart;

        public SelfUpdatePage(Window window, HomePage home, Func<bool> busy)
        {
            this.window = window;
            this.busy = busy;
            notice = (Button)window.FindName("NewVersion");
            check = (Button)window.FindName("ActCheck");
            install = (Button)window.FindName("ActInstall");
            status = (TextBlock)window.FindName("ActStatus");
            title = (TextBlock)window.FindName("ActTitle");
            notes = (TextBlock)window.FindName("ActNotes");
            title.Text = "Tienes Netto " + current.ToString(3);
            notice.Click += (s, e) => home.Open("Actualizar Netto");
            check.Click += async (s, e) => await CheckAsync(false);
            install.Click += async (s, e) => await InstallAsync();
            ((Button)window.FindName("ActPage")).Click += (s, e) =>
            {
                try { using (Process.Start(new ProcessStartInfo(SelfUpdate.Page) { UseShellExecute = true })) { } }
                catch (Exception ex) { status.Text = "No se ha podido abrir el navegador: " + ex.Message; }
            };
            window.Closing += (s, e) =>
            {
                if (e.Cancel) return; // otra sección impide cerrar
                closing.Cancel();
                // Cerrar mientras se cambia el archivo podría dejar la carpeta sin Netto: se espera a que acabe.
                if (installing) e.Cancel = closeAfter = true;
            };
            window.Closed += (s, e) =>
            {
                if (!restart) return;
                try { using (Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true })) { } }
                catch (Exception ex) { MessageBox.Show("Netto se ha actualizado, pero no se ha podido abrir: " + ex.Message, "Netto", MessageBoxButton.OK, MessageBoxImage.Warning); }
            };
            window.ContentRendered += async (s, e) =>
            {
                var cleaning = Task.Run(() => SelfUpdate.RemoveOld(exe));
                await CheckAsync(true);
                await cleaning;
            };
        }

        void SetWorking(bool value)
        {
            working = value;
            check.IsEnabled = !value;
            install.IsEnabled = !value;
        }

        /// <summary>Al abrir Netto se consulta sin molestar: si no hay conexión, solo se dice en esta sección.</summary>
        async Task CheckAsync(bool atStart)
        {
            if (working) return;
            SetWorking(true);
            status.Text = "Buscando una versión nueva…";
            string message;
            try
            {
                var found = await Task.Run(() => SelfUpdate.Latest(closing.Token));
                release = found != null && SelfUpdate.IsNewer(found.Version, current) ? found : null;
                message = found == null ? "Todavía no hay ninguna versión publicada."
                    : release == null ? "Ya tienes la última versión." : "Hay una versión nueva.";
                title.Text = release == null ? "Tienes Netto " + current.ToString(3) : "Netto " + release.Version + " disponible. Tienes la " + current.ToString(3);
                notes.Text = release == null ? "" : release.Notes;
                notice.Content = release == null ? "" : "Netto " + release.Version + " disponible";
                notice.Visibility = install.Visibility = release == null ? Visibility.Collapsed : Visibility.Visible;
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { message = (atStart ? "No se ha podido comprobar al abrir: " : "No se ha podido comprobar: ") + ex.Message; }
            SetWorking(false);
            status.Text = message;
        }

        async Task InstallAsync()
        {
            if (working || release == null) return;
            if (Winget.Busy || busy()) { status.Text = "Espera a que termine lo que Netto tiene en marcha."; return; }
            if (MessageBox.Show(window, "¿Actualizar a Netto " + release.Version + "?\n\nSe descargará de GitHub, se comprobará y sustituirá a este archivo:\n" + exe + "\n\nDespués, Netto se cerrará y se volverá a abrir.",
                "Netto", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes) return;
            SetWorking(true);
            installing = true;
            status.Text = "Descargando…";
            try
            {
                var chosen = release;
                var progress = (IProgress<double>)new Progress<double>(v => { if (installing) status.Text = "Descargando… " + v.ToString("P0"); });
                await Task.Run(() => SelfUpdate.Install(chosen, exe, closing.Token, progress.Report));
            }
            catch (OperationCanceledException) { installing = false; window.Close(); return; }
            catch (UnauthorizedAccessException)
            {
                installing = false;
                SetWorking(false);
                status.Text = "Netto no puede escribir en su carpeta. Muévelo a otra, como Descargas, o pulsa Ver en GitHub y descárgalo a mano.";
                return;
            }
            catch (Exception ex)
            {
                installing = false;
                SetWorking(false);
                status.Text = "No se ha podido actualizar, sigues con la " + current.ToString(3) + ": " + ex.Message;
                return;
            }
            installing = false; // los botones siguen apagados: el archivo ya es el nuevo
            History.Add("Actualizar Netto", "De la " + current.ToString(3) + " a la " + release.Version + ".");
            notice.Visibility = install.Visibility = Visibility.Collapsed;
            status.Text = "Actualizado. La versión nueva se usará cuando cierres y vuelvas a abrir Netto.";
            if (Winget.Busy || busy()) return; // ha empezado otra tarea durante la descarga
            restart = !closeAfter;
            window.Close();
            restart = false; // si otra sección ha impedido cerrar, no se abre dos veces
        }
    }
}
