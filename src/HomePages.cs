// Pantalla de inicio y test de velocidad.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Netto
{
    /// <summary>Botones grandes por paso. Cada uno indica en Tag la sección que abre.</summary>
    public class HomePage
    {
        readonly Window window;
        readonly TabControl tabs;
        readonly FrameworkElement home, disk;
        readonly Button back;

        /// <summary>Se ha vuelto al inicio. Lleva las secciones abiertas desde la última vez.</summary>
        public event Action<ICollection<string>> Returned;
        HashSet<string> visited = new HashSet<string>();

        public HomePage(Window window)
        {
            this.window = window;
            disk = (FrameworkElement)window.FindName("HeadDisk");
            tabs = (TabControl)window.FindName("Tabs");
            home = (FrameworkElement)window.FindName("Home");
            back = (Button)window.FindName("HomeButton");
            home.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var button = e.OriginalSource as Button;
                var row = button == null ? null : button.Tag as ReviewRow;
                if (row != null) Open(row.Check);
                else if (button != null) Open(button.Tag as string);
            }));
            tabs.SelectionChanged += (s, e) =>
            {
                var tab = e.OriginalSource == tabs ? tabs.SelectedItem as TabItem : null;
                if (tab != null) visited.Add((string)tab.Header);
            };
            back.Click += (s, e) =>
            {
                Show(true);
                tabs.SelectedIndex = -1; // así la sección se pone al día si se vuelve a abrir
                ((UIElement)window.FindName("HomeFirst")).Focus();
                ((ScrollViewer)home).ScrollToTop();
                var seen = visited;
                visited = new HashSet<string>();
                if (Returned != null) Returned(seen);
            };
            Show(true);
        }

        void Show(bool atHome)
        {
            home.Visibility = atHome ? Visibility.Visible : Visibility.Collapsed;
            tabs.Visibility = back.Visibility = disk.Visibility = atHome ? Visibility.Collapsed : Visibility.Visible;
        }

        public void Open(string section)
        {
            var tab = tabs.Items.Cast<TabItem>().FirstOrDefault(t => (string)t.Header == section);
            if (tab == null) return;
            Show(false);
            tabs.UpdateLayout();
            tabs.SelectedItem = tab;
            tab.Focus();
        }

        /// <summary>Abre la sección de un aviso y, si allí hay que buscar o analizar, empieza sin otro clic.</summary>
        public void Open(ReviewCheck check)
        {
            Open(check.Section);
            var start = check.Start == null ? null : (Button)window.FindName(check.Start);
            // Mientras trabajan, algunos de estos botones pasan a ser Detener.
            if (start != null && start.IsEnabled && start.Visibility == Visibility.Visible && ((string)start.Content == "Buscar" || (string)start.Content == "Analizar"))
                start.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
    }

    /// <summary>Estado del equipo en la pantalla de inicio. Es el resultado de Revisión, que empieza al abrir Netto.</summary>
    public class HomeStatus
    {
        readonly ReviewPage review;
        readonly Border icon;
        readonly TextBlock glyph, title, text;
        readonly Button again;
        readonly ItemsControl list;

        public HomeStatus(Window window, HomePage home, ReviewPage review)
        {
            this.review = review;
            icon = (Border)window.FindName("HomeStateIcon");
            glyph = (TextBlock)window.FindName("HomeStateGlyph");
            title = (TextBlock)window.FindName("HomeStateTitle");
            text = (TextBlock)window.FindName("HomeStateText");
            again = (Button)window.FindName("HomeStateAgain");
            list = (ItemsControl)window.FindName("HomeStateRows");
            review.Changed += Show;
            again.Click += async (s, e) => await review.RunAsync();
            // Lo que se ha abierto puede estar ya resuelto: se vuelve a mirar solo eso.
            home.Returned += async sections => await Task.WhenAll(review.Rows.Where(r => r.Warning && sections.Contains(r.Check.Section)).ToList().Select(review.RepeatAsync));
            window.ContentRendered += async (s, e) => await review.RunAsync();
        }

        void Show()
        {
            var bad = review.Rows.Where(r => r.Warning).ToList();
            var failed = review.Rows.Where(r => r.Failed).Select(r => r.Name).ToList();
            // Si no cambia, no se rehace: se perdería un clic a medias.
            if (list.ItemsSource == null || !bad.SequenceEqual(list.ItemsSource.Cast<ReviewRow>())) list.ItemsSource = bad;
            list.Visibility = bad.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            again.Visibility = review.Running ? Visibility.Collapsed : Visibility.Visible;
            if (review.Running)
            {
                int done = review.Rows.Count(r => r.Failed || r.Value != "");
                title.Text = "Comprobando…";
                text.Text = "Solo mira, no cambia nada. " + done + " de " + review.Rows.Count + ".";
                Paint("\uE895", "#DCEBF0", "#0F5C73", "#17212B");
                return;
            }
            title.Text = ReviewCheck.Headline(bad.Count, failed.Count);
            text.Text = "Revisado a las " + DateTime.Now.ToString("HH:mm") + "." + (failed.Count == 0 ? "" : " Sin comprobar: " + string.Join(", ", failed) + ".");
            if (bad.Count > 0) Paint("\uE7BA", "#FAECD6", "#A33A00", "#A33A00");
            else if (failed.Count > 0) Paint("\uE73E", "#DCEBF0", "#0F5C73", "#17212B");
            else Paint("\uE73E", "#DDF1E7", "#1D7A4F", "#1D7A4F");
        }

        void Paint(string symbol, string fill, string ink, string heading)
        {
            glyph.Text = symbol;
            icon.Background = Paints.Make(fill);
            glyph.Foreground = Paints.Make(ink);
            title.Foreground = Paints.Make(heading);
        }
    }

    /// <summary>Estado de la red en la pantalla de inicio. Los números del test son los de la sección Red, enlazados en el XAML.</summary>
    public class HomeNetwork
    {
        public HomeNetwork(Window window, ChecksPage checks, NetworkSpeedPage speed)
        {
            var title = (TextBlock)window.FindName("HomeNetTitle");
            var detail = (TextBlock)window.FindName("HomeNetDetail");
            var steps = (ItemsControl)window.FindName("HomeNetSteps");
            checks.Changed += (rows, text) =>
            {
                title.Text = rows == null ? text : rows[0].Value; // la primera fila es la conclusión
                detail.Text = rows == null ? "" : rows[0].Detail;
                steps.ItemsSource = rows == null ? null : new List<InfoRow>(rows.Skip(1));
            };
            ((Button)window.FindName("HomeNetRefresh")).Click += async (s, e) => await checks.LoadAsync();
            ((Button)window.FindName("HomeNetStart")).Click += async (s, e) => await speed.ToggleAsync();
            window.ContentRendered += async (s, e) => await checks.LoadAsync();
        }
    }

    public class NetworkSpeedPage
    {
        readonly FrameworkElement homeResults;
        readonly Button start, refresh;
        readonly TextBlock status, down, up, latency;
        CancellationTokenSource cancel;

        public NetworkSpeedPage(Window window)
        {
            start = (Button)window.FindName("NetStart");
            refresh = (Button)window.FindName("RedRefresh");
            status = (TextBlock)window.FindName("NetStatus");
            down = (TextBlock)window.FindName("NetDown");
            up = (TextBlock)window.FindName("NetUp");
            latency = (TextBlock)window.FindName("NetLatency");
            homeResults = (FrameworkElement)window.FindName("HomeNetResults");
            start.Click += async (s, e) => await ToggleAsync();
            window.Closing += (s, e) => { if (cancel != null) cancel.Cancel(); };
        }

        /// <summary>Empieza a medir o, si ya está midiendo, se detiene.</summary>
        public async Task ToggleAsync()
        {
            if (cancel != null) cancel.Cancel(); else await RunAsync();
        }

        async Task RunAsync()
        {
            // Medir a la vez que se comprueba la red falsearía los dos resultados.
            if (!refresh.IsEnabled) { status.Text = "Espera a que termine la comprobación."; return; }
            cancel = new CancellationTokenSource();
            var token = cancel.Token;
            start.Content = "Detener";
            homeResults.Visibility = Visibility.Visible;
            refresh.IsEnabled = false;
            down.Text = up.Text = latency.Text = "–";
            try
            {
                status.Text = "Buscando los servidores más cercanos…";
                var servers = await Task.Run(() => NetworkSpeed.Choose(NetworkSpeed.Servers(token), token));
                latency.Text = servers[0].Latency.ToString();
                status.Text = "Midiendo la bajada…";
                double downSpeed = await MeasureAsync(servers, false, down, token);
                status.Text = "Midiendo la subida…";
                double upSpeed = await MeasureAsync(servers, true, up, token);
                status.Text = NetworkSpeed.Describe(downSpeed, upSpeed) + " Medido con " + (servers.Count == 1 ? "1 servidor." : servers.Count + " servidores a la vez.");
            }
            catch (OperationCanceledException) { down.Text = up.Text = latency.Text = "–"; status.Text = "Detenido."; }
            catch (Exception ex) { down.Text = up.Text = latency.Text = "–"; status.Text = "No se ha podido medir: " + ex.Message; }
            cancel.Dispose();
            cancel = null;
            start.Content = "Medir velocidad";
            refresh.IsEnabled = true;
        }

        static async Task<double> MeasureAsync(System.Collections.Generic.List<SpeedServer> servers, bool upload, TextBlock target, CancellationToken token)
        {
            var progress = (IProgress<double>)new Progress<double>(v => { if (!token.IsCancellationRequested && target.Tag == null) target.Text = NetworkSpeed.Text(v); });
            target.Tag = null;
            double speed = await Task.Run(() => NetworkSpeed.Measure(servers, upload, token, progress.Report));
            target.Tag = "final"; // un aviso atrasado no debe cambiar el resultado
            target.Text = NetworkSpeed.Text(speed);
            return speed;
        }
    }
}
