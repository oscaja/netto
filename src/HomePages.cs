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
        readonly TabControl tabs;
        readonly FrameworkElement home;
        readonly Button back;

        public HomePage(Window window)
        {
            tabs = (TabControl)window.FindName("Tabs");
            home = (FrameworkElement)window.FindName("Home");
            back = (Button)window.FindName("HomeButton");
            home.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var button = e.OriginalSource as Button;
                if (button != null) Open(button.Tag as string);
            }));
            back.Click += (s, e) =>
            {
                Show(true);
                tabs.SelectedIndex = -1; // así la sección se pone al día si se vuelve a abrir
                ((UIElement)window.FindName("HomeFirst")).Focus();
            };
            Show(true);
        }

        void Show(bool atHome)
        {
            home.Visibility = atHome ? Visibility.Visible : Visibility.Collapsed;
            tabs.Visibility = back.Visibility = atHome ? Visibility.Collapsed : Visibility.Visible;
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
