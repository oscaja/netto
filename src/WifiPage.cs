// Sección Analizador wifi: conexión actual, canales, evolución de la señal y redes cercanas.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Netto
{
    public class WifiRow
    {
        public readonly WifiNetwork Network;
        public WifiRow(WifiNetwork network) { Network = network; }
        public string Name { get { return Network.DisplayName; } }
        public string Weight { get { return Network.Connected ? "SemiBold" : "Normal"; } }
        public string Signal { get { return Network.Signal + " dBm · " + Wifi.LevelName(Network.Signal); } }
        public string Color { get { return Wifi.LevelColor(Network.Signal); } }
        public string Channel { get { return Network.Channel.ToString(); } }
        public string Width { get { return Network.Width + " MHz"; } }
        public string Band { get { return Wifi.BandName(Network.Band); } }
        public string Standard { get { return Network.Standard; } }
        public string Security { get { return Network.Security; } }
        public string Bssid { get { return Network.Bssid; } }
    }

    /// <summary>Base de los dos gráficos: colores fijos por red y texto.</summary>
    public abstract class WifiChart : FrameworkElement
    {
        protected const double Left = 38, Bottom = 22, Low = -95, High = -30;
        static readonly string[] Palette = { "#2A5DB0", "#9A5B00", "#7A3E9D", "#1D7A4F", "#A33A00", "#23A0AE", "#8A5A44", "#5B6B7A" };
        static readonly Dictionary<string, Brush> Used = new Dictionary<string, Brush>();
        protected static readonly Brush Muted = Make("#55626F"), Line = Make("#E3E7EB"), Mine = Make("#0F5C73");
        static readonly Typeface Face = new Typeface("Segoe UI");

        protected static Brush Make(string color)
        {
            var brush = (Brush)new BrushConverter().ConvertFromString(color);
            brush.Freeze();
            return brush;
        }

        /// <summary>El color de una red no cambia mientras Netto está abierto. La conectada usa siempre el de Netto.</summary>
        protected static Brush ColorOf(WifiNetwork network)
        {
            if (network.Connected) return Mine;
            Brush brush;
            if (!Used.TryGetValue(network.Bssid, out brush)) Used[network.Bssid] = brush = Make(Palette[Used.Count % Palette.Length]);
            return brush;
        }

        protected FormattedText Text(string text, Brush brush, double max)
        {
            var result = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 11, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            result.MaxTextWidth = Math.Max(1, max);
            result.MaxLineCount = 1;
            result.Trimming = TextTrimming.CharacterEllipsis;
            return result;
        }

        protected double Y(double dbm, double top)
        {
            return top + (High - Math.Max(Low, Math.Min(High, dbm))) / (High - Low) * (ActualHeight - Bottom - top);
        }

        protected void DrawScale(DrawingContext dc, double top)
        {
            foreach (int dbm in new[] { -40, -60, -75, -90 })
            {
                double y = Math.Round(Y(dbm, top)) + 0.5;
                dc.DrawLine(new Pen(Line, 1), new Point(Left, y), new Point(ActualWidth, y));
                var label = Text(dbm.ToString(), Muted, Left);
                dc.DrawText(label, new Point(Left - 8 - label.Width, y - label.Height / 2));
            }
        }
    }

    /// <summary>Qué canales ocupa cada red y con cuánta señal.</summary>
    public class ChannelChart : WifiChart
    {
        List<WifiNetwork> networks = new List<WifiNetwork>();
        WifiBand band;

        public void Show(IEnumerable<WifiNetwork> all, WifiBand shown)
        {
            band = shown;
            networks = all.Where(n => n.Band == shown).OrderByDescending(n => n.Signal).ToList();
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            const double Top = 18;
            if (ActualWidth < 100 || ActualHeight < 60) return;
            double from = band == WifiBand.Ghz24 ? 2397 : band == WifiBand.Ghz5 ? 5160 : 5940, to = band == WifiBand.Ghz24 ? 2487 : band == WifiBand.Ghz5 ? 5845 : 6435;
            Func<double, double> x = mhz => Left + (Math.Max(from, Math.Min(to, mhz)) - from) / (to - from) * (ActualWidth - Left);
            double floor = ActualHeight - Bottom;
            DrawScale(dc, Top);
            var ticks = band == WifiBand.Ghz24 ? Enumerable.Range(1, 13) : band == WifiBand.Ghz5 ? new[] { 36, 44, 52, 60, 100, 108, 116, 124, 132, 140, 149, 157, 165 } : new[] { 5, 21, 37, 53, 69, 85 };
            foreach (int channel in ticks)
            {
                var label = Text(channel.ToString(), Muted, 40);
                dc.DrawText(label, new Point(x(Wifi.Frequency(band, channel)) - label.Width / 2, floor + 4));
            }
            // Las más débiles primero, para que las fuertes queden delante.
            foreach (var n in Enumerable.Reverse(networks))
            {
                double a = x(n.Center - n.Width / 2.0), b = x(n.Center + n.Width / 2.0), slope = (b - a) * 0.08, y = Y(n.Signal, Top);
                var shape = new StreamGeometry();
                using (var g = shape.Open())
                {
                    g.BeginFigure(new Point(a, floor), true, false);
                    g.PolyLineTo(new[] { new Point(a + slope, y), new Point(b - slope, y), new Point(b, floor) }, true, true);
                }
                var fill = ColorOf(n).Clone();
                fill.Opacity = 0.16;
                dc.DrawGeometry(fill, new Pen(ColorOf(n), n.Connected ? 2.5 : 1.3), shape);
            }
            var taken = new List<Rect>();
            foreach (var n in networks)
            {
                var label = Text(n.DisplayName, ColorOf(n), 130);
                double left = Math.Max(Left, Math.Min(ActualWidth - label.Width, x(n.Center) - label.Width / 2));
                var place = new Rect(left, Y(n.Signal, Top) - label.Height - 1, label.Width, label.Height);
                if (taken.Any(r => r.IntersectsWith(place))) continue; // está también en la lista
                taken.Add(place);
                dc.DrawText(label, place.TopLeft);
            }
        }
    }

    /// <summary>Señal de unas pocas redes durante los últimos cinco minutos.</summary>
    public class SignalChart : WifiChart
    {
        SignalHistory history;
        List<WifiNetwork> networks = new List<WifiNetwork>();

        public void Show(SignalHistory source, List<WifiNetwork> shown)
        {
            history = source;
            networks = shown;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            const double Top = 24;
            if (ActualWidth < 100 || ActualHeight < 60) return;
            DrawScale(dc, Top);
            for (int minute = 0; minute <= 5; minute++)
            {
                var label = Text(minute == 0 ? "ahora" : "-" + minute + " min", Muted, 60);
                double at = ActualWidth - (ActualWidth - Left) * minute / 5;
                dc.DrawText(label, new Point(Math.Max(Left, Math.Min(ActualWidth - label.Width, at - label.Width / 2)), ActualHeight - Bottom + 4));
            }
            if (history == null || history.Samples.Count == 0) return;
            var now = history.Samples[history.Samples.Count - 1].Time;
            double legend = Left;
            foreach (var n in networks)
            {
                var brush = ColorOf(n);
                var pen = new Pen(brush, n.Connected ? 2.5 : 1.6) { LineJoin = PenLineJoin.Round };
                Point? last = null;
                foreach (var sample in history.Samples)
                {
                    int signal;
                    if (!sample.Signals.TryGetValue(n.Bssid, out signal)) { last = null; continue; } // no se ha visto: hueco
                    var point = new Point(ActualWidth - 3 - (now - sample.Time).TotalSeconds / SignalHistory.Length.TotalSeconds * (ActualWidth - 3 - Left), Y(signal, Top));
                    if (last != null) dc.DrawLine(pen, last.Value, point);
                    dc.DrawEllipse(brush, null, point, 2, 2);
                    last = point;
                }
                var label = Text(n.DisplayName + " (" + Wifi.BandName(n.Band) + ")", brush, 170);
                if (legend + 14 + label.Width > ActualWidth) continue;
                dc.DrawRectangle(brush, null, new Rect(legend, 4, 9, 9));
                dc.DrawText(label, new Point(legend + 13, 0));
                legend += 13 + label.Width + 16;
            }
        }
    }

    public class WifiPage
    {
        readonly TabControl tabs;
        readonly TabItem tab;
        readonly FrameworkElement data, problem;
        readonly TextBlock status, connection, problemTitle, problemText, advice;
        readonly ItemsControl facts;
        readonly ListView list;
        readonly Button pause, open;
        readonly RadioButton[] bands;
        readonly ChannelChart channels = new ChannelChart { Height = 210 };
        readonly SignalChart signal = new SignalChart { Height = 170 };
        readonly SignalHistory history = new SignalHistory();
        readonly CancellationTokenSource closing = new CancellationTokenSource();
        WifiReading reading;
        string settings;
        bool looping, paused, filling, bandChosen;

        public WifiPage(Window window)
        {
            tabs = (TabControl)window.FindName("Tabs");
            tab = (TabItem)window.FindName("WifTab");
            data = (FrameworkElement)window.FindName("WifData");
            problem = (FrameworkElement)window.FindName("WifProblem");
            problemTitle = (TextBlock)window.FindName("WifProblemTitle");
            problemText = (TextBlock)window.FindName("WifProblemText");
            status = (TextBlock)window.FindName("WifStatus");
            connection = (TextBlock)window.FindName("WifConnection");
            advice = (TextBlock)window.FindName("WifAdvice");
            facts = (ItemsControl)window.FindName("WifFacts");
            list = (ListView)window.FindName("WifList");
            pause = (Button)window.FindName("WifPause");
            open = (Button)window.FindName("WifOpen");
            bands = new[] { "WifBand24", "WifBand5", "WifBand6" }.Select(n => (RadioButton)window.FindName(n)).ToArray();
            ((Decorator)window.FindName("WifChannels")).Child = channels;
            ((Decorator)window.FindName("WifSignal")).Child = signal;

            foreach (var band in bands) band.Click += (s, e) => { bandChosen = true; ShowBand(); };
            list.SelectionChanged += (s, e) => { if (!filling) ShowSignal(); };
            // La lista no se desplaza por dentro: la rueda mueve toda la sección.
            list.PreviewMouseWheel += (s, e) =>
            {
                e.Handled = true;
                ((UIElement)list.Parent).RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
            };
            pause.Click += async (s, e) =>
            {
                paused = !paused;
                pause.Content = paused ? "Continuar" : "Pausar";
                if (paused) status.Text = "En pausa.";
                else await LoopAsync();
            };
            open.Click += (s, e) =>
            {
                try { using (Process.Start(new ProcessStartInfo(settings) { UseShellExecute = true })) { } }
                catch (Win32Exception ex) { status.Text = "No se ha podido abrir: " + ex.Message; }
            };
            tabs.SelectionChanged += async (s, e) => { if (e.OriginalSource == tabs && tab.IsSelected) await LoopAsync(); };
            window.Closed += (s, e) => closing.Cancel();
        }

        /// <summary>Busca redes cada diez segundos mientras la sección está a la vista.</summary>
        async Task LoopAsync()
        {
            if (looping) return;
            looping = true;
            try
            {
                bool scan = false; // primero, lo que Windows ya sabe
                while (tab.IsSelected && !paused)
                {
                    if (scan || reading == null) status.Text = "Buscando redes…";
                    bool now = scan;
                    var found = await Task.Run(() => Wifi.Read(now, closing.Token));
                    if (!paused) Show(found, scan);
                    if (scan || found.Problem != WifiProblem.None) await Task.Delay(6000, closing.Token);
                    scan = true;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { status.Text = "No se han podido leer las redes: " + ex.Message; }
            looping = false;
        }

        void Show(WifiReading found, bool scanned)
        {
            reading = found;
            bool ok = found.Problem == WifiProblem.None;
            data.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
            problem.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
            if (!ok) { ShowProblem(found); return; }
            if (scanned || history.Samples.Count == 0) history.Add(DateTime.Now, found.Networks);
            ShowConnection();
            foreach (var band in bands)
            {
                int count = found.Networks.Count(n => n.Band == BandOf(band));
                band.Content = Wifi.BandName(BandOf(band)) + " (" + count + ")";
            }
            if (!bandChosen)
            {
                var first = found.Current != null && found.Current.Primary > 0 ? found.Current.Band : found.Networks.Count > 0 ? found.Networks[0].Band : WifiBand.Ghz24;
                bands[(int)first].IsChecked = true;
            }
            var chosen = list.SelectedItem as WifiRow;
            var rows = found.Networks.Select(n => new WifiRow(n)).ToList();
            filling = true;
            list.ItemsSource = rows;
            if (chosen != null) list.SelectedItem = rows.FirstOrDefault(r => r.Bssid == chosen.Bssid);
            filling = false;
            ShowBand();
            ShowSignal();
            status.Text = (found.Networks.Count == 1 ? "1 red" : found.Networks.Count + " redes") + ", a las " + DateTime.Now.ToString("HH:mm:ss") + ". Se busca cada 10 segundos."
                + (found.Networks.Count == 0 && scanned ? " Si esperabas ver alguna, comprueba que el wifi está encendido." : "");
        }

        WifiBand BandOf(RadioButton button) { return (WifiBand)Array.IndexOf(bands, button); }

        void ShowConnection()
        {
            var c = reading.Current;
            connection.Text = c == null ? "No estás conectado por wifi. Puedes ver igualmente las redes cercanas." : c.DisplayName;
            var items = new List<InfoRow>();
            if (c != null)
            {
                items.Add(new InfoRow { Name = "Señal", Value = c.Signal + " dBm · " + Wifi.LevelName(c.Signal) });
                if (c.Primary > 0)
                {
                    items.Add(new InfoRow { Name = "Canal", Value = c.Channel + " · " + c.Width + " MHz" });
                    items.Add(new InfoRow { Name = "Banda", Value = Wifi.BandName(c.Band) });
                    items.Add(new InfoRow { Name = "Estándar", Value = c.Standard });
                    items.Add(new InfoRow { Name = "Seguridad", Value = c.Security });
                }
                items.Add(new InfoRow { Name = "Bajada / subida", Value = reading.Receive + " / " + reading.Send + " Mbps", Detail = "Velocidad máxima entre este equipo y el router, no la de internet." });
                items.Add(new InfoRow { Name = "BSSID", Value = c.Bssid });
            }
            items.Add(new InfoRow { Name = "Adaptador", Value = reading.Adapter, Detail = reading.Adapter });
            facts.ItemsSource = items;
        }

        void ShowBand()
        {
            if (reading == null) return;
            var chosen = bands.FirstOrDefault(b => b.IsChecked == true);
            if (chosen == null) return;
            channels.Show(reading.Networks, BandOf(chosen));
            advice.Text = reading.Networks.Any(n => n.Band == BandOf(chosen)) ? Wifi.Advise(reading.Networks, reading.Current, BandOf(chosen)).Text
                : "No se ve ninguna red en esta banda." + (BandOf(chosen) == WifiBand.Ghz24 ? "" : " Puede que tu adaptador no la admita.");
        }

        /// <summary>La conectada, la elegida en la lista y las más fuertes, hasta cinco.</summary>
        void ShowSignal()
        {
            if (reading == null) return;
            var chosen = list.SelectedItem as WifiRow;
            signal.Show(history, reading.Networks.OrderByDescending(n => n.Connected).ThenByDescending(n => chosen != null && n.Bssid == chosen.Bssid).ThenByDescending(n => n.Signal).Take(5).ToList());
        }

        void ShowProblem(WifiReading found)
        {
            settings = null;
            switch (found.Problem)
            {
                case WifiProblem.NoPermission:
                    problemTitle.Text = "Falta el permiso de ubicación";
                    problemText.Text = "Windows 11 pide la ubicación para ver las redes cercanas, porque con ellas se puede saber dónde estás. Netto no la guarda ni la envía.\n\n"
                        + "En Privacidad y seguridad > Ubicación, activa los servicios de ubicación, el acceso de las aplicaciones y el de las aplicaciones de escritorio.";
                    settings = "ms-settings:privacy-location";
                    open.Content = "Abrir ajustes de ubicación";
                    break;
                case WifiProblem.RadioOff:
                    problemTitle.Text = "El wifi está apagado";
                    problemText.Text = "Enciéndelo o quita el modo avión. Puedes tener el wifi encendido y seguir usando el cable.";
                    settings = "ms-settings:network-wifi";
                    open.Content = "Abrir ajustes de wifi";
                    break;
                case WifiProblem.NoAdapter:
                    problemTitle.Text = "Este equipo no tiene wifi activo";
                    problemText.Text = "Windows no encuentra ningún adaptador wifi. Si el equipo tiene uno, puede estar desactivado o necesitar su controlador: mira Windows y drivers.";
                    break;
                case WifiProblem.NoService:
                    problemTitle.Text = "El servicio wifi de Windows no está en marcha";
                    problemText.Text = "Es normal en equipos sin wifi. Si el tuyo lo tiene, reinícialo y comprueba que el servicio «Configuración automática de WLAN» no está deshabilitado.";
                    break;
                default:
                    problemTitle.Text = "No se han podido leer las redes";
                    problemText.Text = "Windows ha respondido: " + new Win32Exception(found.ErrorCode).Message;
                    break;
            }
            open.Visibility = settings == null ? Visibility.Collapsed : Visibility.Visible;
            status.Text = "Se vuelve a comprobar solo.";
        }
    }
}
