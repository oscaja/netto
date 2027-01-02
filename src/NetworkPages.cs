// Sección Dispositivos y medida de estabilidad de la sección Red.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Netto
{
    public class DeviceRow
    {
        readonly DeviceEntry entry;
        public DeviceRow(DeviceEntry entry) { this.entry = entry; }
        public string Name
        {
            get
            {
                string name = entry.Device.Name.Length == 0 ? "Sin nombre" : entry.Device.Name;
                return entry.Device.Self ? name + " (este equipo)" : entry.Device.Router ? name + " (router)" : name;
            }
        }
        public string Weight { get { return entry.State == DeviceState.New ? "SemiBold" : "Normal"; } }
        public string Address { get { return entry.Device.Address; } }
        public string Maker { get { return entry.State == DeviceState.Away ? Devices.MakerOf(entry.Device.Mac) : entry.Device.Maker; } }
        public string Mac { get { return entry.Device.Mac; } }
        public string State { get { return entry.State == DeviceState.New ? "Nuevo" : entry.State == DeviceState.Present ? "Conectado" : "No está ahora"; } }
        public string Color { get { return Theme.Color(entry.State == DeviceState.New ? "#A33A00" : entry.State == DeviceState.Present ? "#1D7A4F" : "#55626F"); } }
        public string Seen
        {
            get
            {
                DateTime day;
                return DateTime.TryParse(entry.Seen, out day) ? "Visto por última vez el " + day.ToShortDateString() : null;
            }
        }
    }

    public class DevicePage
    {
        readonly Button start, accept, forget;
        readonly TextBlock status, title, text;
        readonly FrameworkElement notice;
        readonly ListView list;
        readonly ProgressBar bar;
        CancellationTokenSource cancel;
        List<DeviceEntry> entries;
        string network;

        public DevicePage(Window window)
        {
            start = (Button)window.FindName("DisStart");
            accept = (Button)window.FindName("DisAccept");
            forget = (Button)window.FindName("DisForget");
            status = (TextBlock)window.FindName("DisStatus");
            title = (TextBlock)window.FindName("DisTitle");
            text = (TextBlock)window.FindName("DisText");
            notice = (FrameworkElement)window.FindName("DisNotice");
            list = (ListView)window.FindName("DisList");
            bar = (ProgressBar)window.FindName("DisBar");
            start.Click += async (s, e) => { if (cancel != null) cancel.Cancel(); else await RunAsync(); };
            accept.Click += (s, e) =>
            {
                if (!Try(() => Devices.AcceptAll(network))) return;
                foreach (var entry in entries.Where(x => x.State == DeviceState.New)) entry.State = DeviceState.Present;
                Show("Todos los equipos son conocidos", "Netto te avisará si en otra búsqueda aparece uno distinto.");
            };
            forget.Click += (s, e) =>
            {
                if (MessageBox.Show(window, "Se borrarán los equipos guardados de todas tus redes. La próxima búsqueda empezará de cero. ¿Continuar?", "Netto", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                if (!Try(Devices.Forget)) return;
                entries = null;
                list.ItemsSource = null;
                notice.Visibility = Visibility.Collapsed;
                status.Text = "Lista borrada.";
            };
            window.Closing += (s, e) => { if (cancel != null) cancel.Cancel(); };
        }

        bool Try(Action action)
        {
            try { action(); return true; }
            catch (Exception ex) { status.Text = "No se ha podido guardar: " + ex.Message; return false; }
        }

        async Task RunAsync()
        {
            cancel = new CancellationTokenSource();
            var token = cancel.Token;
            start.Content = "Detener";
            accept.IsEnabled = forget.IsEnabled = false;
            bar.Value = 0;
            bar.Visibility = Visibility.Visible;
            object hint = list.Tag; // lo que dice la lista vacía
            list.Tag = "Buscando…";
            status.Text = "Buscando equipos. Puede tardar medio minuto…";
            var progress = (IProgress<int>)new Progress<int>(v => bar.Value = v);
            try
            {
                bool first = false;
                List<DeviceEntry> found = null;
                var scan = await Task.Run(() =>
                {
                    var result = Devices.Scan(token, progress.Report);
                    if (result.Problem == null) found = Devices.Remember(result, DateTime.Today, out first);
                    return result;
                });
                if (scan.Problem != null) status.Text = scan.Problem;
                else
                {
                    entries = found;
                    network = scan.NetworkId;
                    int fresh = entries.Where(x => x.State == DeviceState.New).Select(x => x.Device.Mac).Distinct().Count();
                    if (first) Show("Primera búsqueda en esta red", "Estos equipos quedan como conocidos. Repásalos: si no reconoces alguno, cambia la contraseña del wifi. En las próximas búsquedas, Netto te avisará si hay uno nuevo.");
                    else if (fresh > 0) Show(fresh == 1 ? "1 equipo nuevo" : fresh + " equipos nuevos", "Si no lo reconoces, cambia la contraseña del wifi. Un móvil puede salir como nuevo si ha cambiado su dirección privada.");
                    else Show("Ningún equipo nuevo", "Todos los equipos conectados son conocidos.");
                    int here = entries.Count(x => x.State != DeviceState.Away);
                    status.Text = (here == 1 ? "1 equipo conectado" : here + " equipos conectados") + ", a las " + DateTime.Now.ToString("HH:mm") + "."
                        + (scan.Partial ? " La red es muy grande: solo se han mirado las 254 direcciones cercanas a la tuya." : " Los que están en reposo pueden no salir.");
                }
            }
            catch (OperationCanceledException) { status.Text = "Detenido."; }
            catch (Exception ex) { status.Text = "No se ha podido buscar: " + (ex is AggregateException ? ex.GetBaseException() : ex).Message; }
            cancel.Dispose();
            cancel = null;
            bar.Visibility = Visibility.Collapsed;
            list.Tag = hint;
            start.Content = "Buscar dispositivos";
            accept.IsEnabled = forget.IsEnabled = true;
        }

        void Show(string heading, string detail)
        {
            title.Text = heading;
            text.Text = detail;
            accept.Visibility = entries.Any(x => x.State == DeviceState.New) ? Visibility.Visible : Visibility.Collapsed;
            notice.Visibility = Visibility.Visible;
            list.ItemsSource = entries.Select(x => new DeviceRow(x)).ToList();
        }
    }

    /// <summary>Latencia del router y de internet a lo largo de la medida. Las líneas rojas son segundos sin respuesta de internet.</summary>
    public class LatencyChart : WifiChart
    {
        static readonly Brush Fail = Make("#D9A08A"), Inside = Make("#9A5B00");
        List<StabilitySample> samples = new List<StabilitySample>();
        int total = 1;

        public void Show(List<StabilitySample> all, int seconds)
        {
            samples = all;
            total = Math.Max(1, seconds);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            const double Top = 24;
            if (ActualWidth < 100 || ActualHeight < 60) return;
            int highest = samples.Count == 0 ? 0 : samples.Max(s => Math.Max(s.Router, s.Internet));
            int max = new[] { 40, 100, 200, 500 }.FirstOrDefault(m => m >= highest);
            if (max == 0) max = 1000;
            double floor = ActualHeight - Bottom;
            Func<int, double> x = i => Left + (ActualWidth - Left - 2) * i / total, y = ms => floor - (floor - Top) * ms / max;
            for (int part = 0; part <= 4; part += 2)
            {
                int ms = max * part / 4;
                dc.DrawLine(new Pen(Line, 1), new Point(Left, Math.Round(y(ms)) + 0.5), new Point(ActualWidth, Math.Round(y(ms)) + 0.5));
                var label = Text(ms.ToString(), Muted, Left);
                dc.DrawText(label, new Point(Left - 8 - label.Width, y(ms) - label.Height / 2));
            }
            for (int minute = 0; minute * 60 <= total; minute += total > 300 ? 3 : 1)
            {
                var label = Text(minute + " min", Muted, 60);
                dc.DrawText(label, new Point(Math.Max(Left, Math.Min(ActualWidth - label.Width, x(minute * 60) - label.Width / 2)), floor + 4));
            }
            double width = Math.Max(1, x(1) - x(0));
            for (int i = 0; i < samples.Count; i++) if (samples[i].Internet < 0) dc.DrawRectangle(Fail, null, new Rect(x(i), Top, width, floor - Top));
            Draw(dc, s => s.Router, Inside, x, y);
            Draw(dc, s => s.Internet, Mine, x, y);
            double at = Left;
            foreach (var item in new[] { new { Name = "Internet (ms)", Color = Mine }, new { Name = "Router (ms)", Color = Inside }, new { Name = "Sin respuesta de internet", Color = Fail } })
            {
                var label = Text(item.Name, Muted, 200);
                dc.DrawRectangle(item.Color, null, new Rect(at, 4, 9, 9));
                dc.DrawText(label, new Point(at + 13, 0));
                at += 13 + label.Width + 16;
            }
        }

        void Draw(DrawingContext dc, Func<StabilitySample, int> read, Brush brush, Func<int, double> x, Func<int, double> y)
        {
            var pen = new Pen(brush, 1.5) { LineJoin = PenLineJoin.Round };
            Point? last = null;
            for (int i = 0; i < samples.Count; i++)
            {
                int ms = read(samples[i]);
                if (ms < 0) { last = null; continue; }
                var point = new Point(x(i), y(ms));
                if (last != null) dc.DrawLine(pen, last.Value, point);
                last = point;
            }
        }
    }

    public class StabilityRow
    {
        public string Name { get; set; }
        public string Level { get; set; }
        public string Color { get; set; }
        public string Latency { get; set; }
        public string Jitter { get; set; }
        public string Lost { get; set; }
        public string Cuts { get; set; }

        public StabilityRow(string name, ProbeStats stats, bool router)
        {
            Name = name;
            bool silent = stats.Silent;
            Level = silent ? "No responde" : Stability.LevelName(stats.Level(router));
            Color = Theme.Color(silent && router ? "#55626F" : Stability.LevelColor(stats.Level(router))); // hay routers que no contestan nunca
            Latency = silent ? "–" : stats.Latency + " ms";
            Jitter = silent ? "–" : stats.Jitter + " ms";
            Lost = stats.LostPercent.ToString("0.#") + " %";
            Cuts = stats.Cuts == 0 ? "Ninguno" : stats.Cuts + (stats.Cuts == 1 ? ", de " : ", hasta ") + stats.LongestCut + " s";
        }
    }

    public class StabilityPage
    {
        readonly Button start, refresh;
        readonly RadioButton longer;
        readonly TextBlock status, title, text;
        readonly FrameworkElement results;
        readonly ItemsControl rows;
        readonly LatencyChart chart = new LatencyChart { Height = 170 };
        CancellationTokenSource cancel;

        public StabilityPage(Window window)
        {
            start = (Button)window.FindName("EstStart");
            refresh = (Button)window.FindName("RedRefresh");
            longer = (RadioButton)window.FindName("EstLong");
            status = (TextBlock)window.FindName("EstStatus");
            title = (TextBlock)window.FindName("EstTitle");
            text = (TextBlock)window.FindName("EstText");
            results = (FrameworkElement)window.FindName("EstResults");
            rows = (ItemsControl)window.FindName("EstRows");
            ((Decorator)window.FindName("EstChart")).Child = chart;
            start.Click += async (s, e) => { if (cancel != null) cancel.Cancel(); else await RunAsync(); };
            window.Closing += (s, e) => { if (cancel != null) cancel.Cancel(); };
        }

        async Task RunAsync()
        {
            // El test de velocidad llena la conexión y falsearía la medida. RedRefresh está apagado mientras algo mide.
            if (!refresh.IsEnabled) { status.Text = "Espera a que termine la otra medición."; return; }
            cancel = new CancellationTokenSource();
            var token = cancel.Token;
            int seconds = longer.IsChecked == true ? 900 : 180;
            var samples = new List<StabilitySample>();
            start.Content = "Detener";
            refresh.IsEnabled = false;
            results.Visibility = Visibility.Visible;
            title.Text = "Midiendo…";
            title.Foreground = Paints.Make("#17212B");
            text.Text = "Puedes seguir usando el equipo, pero evita descargas y vídeos.";
            rows.ItemsSource = null;
            chart.Show(samples, seconds);
            bool wifi = false, vpn = false;
            try
            {
                var network = await Task.Run(() => LocalNetwork.Find());
                wifi = network.Wifi;
                vpn = network.Vpn;
                var progress = (IProgress<StabilitySample>)new Progress<StabilitySample>(sample =>
                {
                    if (cancel == null || cancel.Token != token) return;
                    samples.Add(sample);
                    chart.Show(samples, seconds);
                    var now = Stability.Analyze(samples, wifi);
                    if (now != null) ShowRows(now);
                    int left = seconds - samples.Count;
                    status.Text = "Quedan " + left / 60 + ":" + (left % 60).ToString("00") + ". Si lo detienes, verás el resultado de lo medido.";
                });
                await Task.Run(() => Stability.RunAsync(network.Gateway, seconds, token, progress.Report));
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background); // que lleguen los últimos avisos
                var result = Stability.Analyze(samples, wifi);
                if (result == null)
                {
                    title.Text = "Faltan medidas";
                    text.Text = "Hacen falta al menos " + Stability.Minimum + " segundos para dar una conclusión.";
                }
                else
                {
                    ShowRows(result);
                    title.Text = result.Title;
                    title.Foreground = Paints.Make(Stability.LevelColor(result.Level));
                    text.Text = result.Text + (vpn ? " Tienes una VPN activa: internet se mide a través de ella." : "");
                }
                status.Text = "Medido por " + (wifi ? "wifi" : "cable") + " durante " + (samples.Count >= 60 ? samples.Count / 60 + " min " + samples.Count % 60 + " s." : samples.Count + " s.");
            }
            catch (Exception ex) { title.Text = "No se ha podido medir"; text.Text = ex.Message; status.Text = ""; }
            cancel.Dispose();
            cancel = null;
            start.Content = "Medir estabilidad";
            refresh.IsEnabled = true;
        }

        void ShowRows(StabilityResult result)
        {
            rows.ItemsSource = new[] { new StabilityRow("Router", result.Router, true), new StabilityRow("Internet", result.Internet, false) };
        }
    }
}
