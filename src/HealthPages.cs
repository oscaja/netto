// Secciones Revisión, Seguridad y Fallos.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Netto
{
    public class ReviewRow : INotifyPropertyChanged
    {
        public readonly ReviewCheck Check;
        InfoRow result;
        string state;
        public ReviewRow(ReviewCheck check) { Check = check; }
        public event PropertyChangedEventHandler PropertyChanged;

        public string Name { get { return Check.Name; } }
        public string Section { get { return "Abrir " + Check.Section; } }
        public string Spoken { get { return Name + ": " + Value; } }
        public string Value { get { return result == null ? "" : result.Value; } }
        public string Detail { get { return result == null ? state : result.Detail; } }
        public bool Warning { get { return result != null && result.Warning; } }
        public bool Failed { get; private set; }
        public string Weight { get { return Warning ? "SemiBold" : "Normal"; } }

        public void Set(InfoRow row, string text, bool failed)
        {
            result = row;
            state = text;
            Failed = failed;
            if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(null)); // todas las propiedades
        }
    }

    public class ReviewPage
    {
        readonly ItemsControl list;
        readonly TextBlock status;
        readonly Button start;
        readonly List<ReviewRow> rows = ReviewCheck.List().Select(c => new ReviewRow(c)).ToList();
        readonly CancellationTokenSource closing = new CancellationTokenSource();

        /// <summary>Avisa de cada resultado. Lo usa la pantalla de inicio, que muestra lo mismo.</summary>
        public event Action Changed;
        public IList<ReviewRow> Rows { get { return rows; } }
        public bool Running { get; private set; }

        public ReviewPage(Window window, HomePage home)
        {
            list = (ItemsControl)window.FindName("RevList");
            status = (TextBlock)window.FindName("RevStatus");
            start = (Button)window.FindName("RevStart");
            foreach (var row in rows) row.Set(null, "Sin revisar.", false);
            list.ItemsSource = rows;
            start.Click += async (s, e) => await RunAsync();
            window.Closing += (s, e) => closing.Cancel();

            list.AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var button = e.OriginalSource as Button;
                var row = button == null ? null : button.Tag as ReviewRow;
                if (row != null) home.Open(row.Check);
            }));
        }

        public async Task RunAsync()
        {
            if (Running) return;
            Running = true;
            start.IsEnabled = false;
            status.Text = "Revisando el equipo. Las actualizaciones pueden tardar un minuto…";
            foreach (var row in rows) row.Set(null, "Comprobando…", false);
            Notify();
            await Task.WhenAll(rows.Select(RunAsync));
            Running = false;
            Conclude();
            start.Content = "Volver a revisar";
            start.IsEnabled = true;
        }

        /// <summary>Repite un apartado, por ejemplo al volver de la sección donde se arregla.</summary>
        public async Task RepeatAsync(ReviewRow row)
        {
            if (Running) return;
            await RunAsync(row);
            if (!Running) Conclude();
        }

        void Notify() { if (Changed != null) Changed(); }

        void Conclude()
        {
            list.ItemsSource = rows.OrderByDescending(r => r.Warning).ThenByDescending(r => r.Failed).ToList();
            int warnings = rows.Count(r => r.Warning), failed = rows.Count(r => r.Failed);
            status.Text = ReviewCheck.Headline(warnings, failed) + "." + (failed == 0 ? "" : " Sin comprobar: " + failed + ".");
            Notify();
        }

        async Task RunAsync(ReviewRow row)
        {
            try { row.Set(await Task.Run(() => row.Check.Run(closing.Token)), null, false); }
            catch (Exception ex) { row.Set(null, "No se ha podido comprobar: " + ex.Message, true); }
            if (Running) Notify();
        }
    }

    /// <summary>Sección que muestra una lista de comprobaciones de solo lectura.</summary>
    public class ChecksPage
    {
        readonly ItemsControl list;
        readonly TextBlock status;
        readonly Button refresh;
        readonly Func<List<InfoRow>> read;
        readonly string good;
        bool started;

        /// <summary>Avisa de cada cambio: las filas, o null y el texto mientras comprueba o si falla.</summary>
        public event Action<List<InfoRow>, string> Changed;

        public ChecksPage(Window window, string prefix, Func<List<InfoRow>> read, string good, ProcessStartInfo open)
        {
            this.read = read;
            this.good = good;
            list = (ItemsControl)window.FindName(prefix + "List");
            status = (TextBlock)window.FindName(prefix + "Status");
            refresh = (Button)window.FindName(prefix + "Refresh");
            refresh.Click += async (s, e) => await LoadAsync();
            ((Button)window.FindName(prefix + "Open")).Click += (s, e) =>
            {
                try { using (Process.Start(open)) { } }
                catch (Win32Exception ex) { status.Text = "No se ha podido abrir: " + ex.Message; }
            };
            Lazy.OnFirstOpen(window, prefix + "Tab", async () => { if (!started) await LoadAsync(); });
        }

        void Notify(List<InfoRow> rows)
        {
            if (Changed != null) Changed(rows, status.Text);
        }

        public async Task LoadAsync()
        {
            if (!refresh.IsEnabled) return; // ya se está comprobando o midiendo
            started = true;
            refresh.IsEnabled = false;
            status.Text = "Comprobando…";
            Notify(null);
            try
            {
                var rows = await Task.Run(read);
                int warnings = rows.Count(r => r.Warning);
                list.ItemsSource = rows;
                status.Text = warnings == 0 ? good : warnings == 1 ? "1 punto que conviene revisar." : warnings + " puntos que conviene revisar.";
                Notify(rows);
            }
            catch (Exception ex) { list.ItemsSource = null; status.Text = "No se ha podido comprobar: " + ex.Message; Notify(null); }
            refresh.IsEnabled = true;
        }
    }
}
