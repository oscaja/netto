// Pantalla de inicio y test de velocidad.
using System;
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

    public class NetworkSpeedPage
    {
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
            start.Click += async (s, e) => { if (cancel != null) cancel.Cancel(); else await RunAsync(); };
            window.Closing += (s, e) => { if (cancel != null) cancel.Cancel(); };
        }

        async Task RunAsync()
        {
            // Medir a la vez que se comprueba la red falsearía los dos resultados.
            if (!refresh.IsEnabled) { status.Text = "Espera a que termine la comprobación."; return; }
            cancel = new CancellationTokenSource();
            var token = cancel.Token;
            start.Content = "Detener";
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
