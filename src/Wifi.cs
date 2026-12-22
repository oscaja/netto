// Analizador wifi: lee las redes cercanas con la API de Windows (wlanapi) y recomienda canal. Solo consulta.
// Los nombres, los niveles y el criterio son los mismos que en Netto para Android.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Netto
{
    public enum WifiBand { Ghz24, Ghz5, Ghz6 }

    public class WifiNetwork
    {
        public string Name = "", Bssid = "", Standard = "", Security = "";
        /// <summary>Señal en dBm, y frecuencias y ancho en MHz. Primary es el canal principal; Center, el centro de todo lo que ocupa.</summary>
        public int Signal, Primary, Center, Width = 20;
        public bool Connected;
        public WifiBand Band { get { return Wifi.BandOf(Primary); } }
        public int Channel { get { return Wifi.ChannelOf(Primary); } }
        public string DisplayName { get { return Name.Trim('\0', ' ').Length == 0 ? "Red oculta" : Name; } }
    }

    public enum WifiProblem { None, NoAdapter, NoService, RadioOff, NoPermission, Error }

    public class WifiReading
    {
        public WifiProblem Problem;
        public int ErrorCode;
        public string Adapter = "";
        public List<WifiNetwork> Networks = new List<WifiNetwork>();
        /// <summary>Null si no hay conexión por wifi. Puede no estar en Networks.</summary>
        public WifiNetwork Current;
        /// <summary>Velocidad de la conexión en Mbps.</summary>
        public int Receive, Send;
    }

    public class ChannelAdvice
    {
        /// <summary>Canal propuesto y canal actual, o 0 si tu red no usa esta banda.</summary>
        public int Best, Current;
        public bool Change;
        public string Text;
    }

    public static class Wifi
    {
        public static WifiBand BandOf(int mhz) { return mhz < 3000 ? WifiBand.Ghz24 : mhz < 5925 ? WifiBand.Ghz5 : WifiBand.Ghz6; }
        public static string BandName(WifiBand band) { return band == WifiBand.Ghz24 ? "2,4 GHz" : band == WifiBand.Ghz5 ? "5 GHz" : "6 GHz"; }

        public static int ChannelOf(int mhz)
        {
            if (mhz == 2484) return 14;
            return mhz < 3000 ? (mhz - 2407) / 5 : mhz < 5925 ? (mhz - 5000) / 5 : mhz == 5935 ? 2 : (mhz - 5950) / 5;
        }

        public static int Frequency(WifiBand band, int channel)
        {
            if (band == WifiBand.Ghz24) return channel == 14 ? 2484 : 2407 + 5 * channel;
            return (band == WifiBand.Ghz5 ? 5000 : 5950) + 5 * channel;
        }

        public static string LevelName(int dbm) { return dbm >= -60 ? "Buena" : dbm >= -75 ? "Normal" : "Débil"; }
        public static string LevelColor(int dbm) { return dbm >= -60 ? "#1D7A4F" : dbm >= -75 ? "#9A5B00" : "#A33A00"; }

        // ---------- Canal recomendado ----------

        /// <summary>Los que no se solapan en 2,4 GHz, los de 5 GHz que no comparten uso con radares y los principales de 6 GHz en Europa.</summary>
        public static int[] Candidates(WifiBand band)
        {
            return band == WifiBand.Ghz24 ? new[] { 1, 6, 11 }
                : band == WifiBand.Ghz5 ? new[] { 36, 40, 44, 48, 149, 153, 157, 161 }
                : new[] { 5, 21, 37, 53, 69, 85 };
        }

        /// <summary>Parte de un canal de 20 MHz que pisa la red, de 0 a 1.</summary>
        public static double Overlap(WifiNetwork network, int channelMhz)
        {
            double low = Math.Max(channelMhz - 10, network.Center - network.Width / 2.0), high = Math.Min(channelMhz + 10, network.Center + network.Width / 2.0);
            return Math.Max(0, high - low) / 20;
        }

        public static double Load(IEnumerable<WifiNetwork> networks, int channelMhz)
        {
            return networks.Sum(n => Math.Pow(10, (n.Signal + 95) / 20.0) * Overlap(n, channelMhz));
        }

        static string Count(int networks) { return networks == 0 ? "no lo pisa ninguna red" : networks == 1 ? "lo pisa 1 red" : "lo pisan " + networks + " redes"; }

        public static ChannelAdvice Advise(IEnumerable<WifiNetwork> networks, WifiNetwork connected, WifiBand band)
        {
            var all = networks.Where(n => n.Band == band).ToList();
            // La red propia no se cuenta: cambiaría de canal con el router.
            Func<WifiNetwork, bool> mine = n => connected != null && (n.Bssid == connected.Bssid || connected.Name.Length > 0 && n.Name == connected.Name);
            var others = all.Where(n => !mine(n)).ToList();
            var own = all.Where(mine).OrderByDescending(n => n.Connected).ThenByDescending(n => n.Signal).FirstOrDefault();
            Func<int, double> load = channel => Load(others, Frequency(band, channel));
            Func<int, int> over = channel => others.Count(n => Overlap(n, Frequency(band, channel)) > 0);

            var advice = new ChannelAdvice { Current = own == null ? 0 : own.Channel };
            advice.Best = Candidates(band).OrderBy(load).ThenBy(c => c).First(); // OrderBy es estable
            double best = load(advice.Best), now = own == null ? 0 : load(advice.Current);
            if (own == null)
                advice.Text = "El canal más libre es el " + advice.Best + ": " + Count(over(advice.Best)) + ".";
            else if (advice.Current == advice.Best || now < best * 1.3 || now == 0)
            {
                advice.Best = advice.Current;
                advice.Text = "Tu canal, el " + advice.Current + ", ya es bueno: " + Count(over(advice.Current)) + ".";
            }
            else
            {
                advice.Change = true;
                int a = over(advice.Best), b = over(advice.Current);
                advice.Text = "Cambia al canal " + advice.Best + ": " + Count(a) + (a == b ? ", con menos señal que en el tuyo, el " : ". En el tuyo, el ") + advice.Current + (a == b ? "." : ", " + Count(b) + ".")
                    + " Se cambia en la configuración del router.";
            }
            if (advice.Best >= 149 && advice.Best != advice.Current)
            {
                int low = Candidates(band).Where(c => c < 52).OrderBy(load).ThenBy(c => c).First();
                advice.Text += " Muchos routers europeos no ofrecen del 149 al 161. Si el tuyo tampoco, " + (own != null && now < load(low) * 1.3 ? "sigue en el " + advice.Current : "usa el " + low) + ".";
            }
            if (band == WifiBand.Ghz5 && !advice.Change && advice.Current >= 52 && advice.Current <= 144)
                advice.Text += " Comparte uso con radares: si la conexión se corta a veces, prueba uno del 36 al 48.";
            else if (band == WifiBand.Ghz5) advice.Text += " Los canales del 52 al 144 no se recomiendan: comparten uso con radares y el router puede tener que dejarlos.";
            return advice;
        }

        // ---------- Datos que anuncia cada red ----------

        /// <summary>Completa la red con sus elementos de información: ancho, estándar y seguridad. Ignora los que estén cortados.</summary>
        public static void ReadElements(WifiNetwork network, byte[] data, bool privacy)
        {
            var band = network.Band;
            int generation = 0, center = 0, width = 20;
            string security = null, oldWpa = null;
            network.Center = network.Primary;
            for (int i = 0; i + 2 <= data.Length; )
            {
                int id = data[i], length = data[i + 1], start = i + 2;
                i = start + length;
                if (i > data.Length) break;
                var e = new byte[length];
                Array.Copy(data, start, e, 0, length);
                if (id == 45) generation = Math.Max(generation, 4);
                else if (id == 191 && band == WifiBand.Ghz5) generation = Math.Max(generation, 5);
                else if (id == 61 && length >= 2 && width == 20 && (e[1] & 4) != 0 && ((e[1] & 3) == 1 || (e[1] & 3) == 3))
                {
                    width = 40;
                    center = network.Primary + ((e[1] & 3) == 1 ? 10 : -10);
                }
                else if (id == 192 && length >= 3 && e[0] >= 1 && e[0] <= 3 && band == WifiBand.Ghz5) Wide(band, e[0] == 2 ? 160 : 80, e[1], e[2], ref width, ref center);
                else if (id == 48) security = Rsn(e);
                else if (id == 221 && length >= 4 && e[0] == 0 && e[1] == 0x50 && e[2] == 0xF2 && e[3] == 1) oldWpa = "WPA";
                else if (id == 255 && length >= 1)
                {
                    if (e[0] == 35) generation = Math.Max(generation, 6);
                    else if (e[0] == 108) generation = Math.Max(generation, 7);
                    else if (e[0] == 36 && length >= 7 && band == WifiBand.Ghz6 && (e[3] & 2) != 0)
                    {
                        int at = 7 + ((e[2] & 0x40) != 0 ? 3 : 0) + ((e[2] & 0x80) != 0 ? 1 : 0);
                        if (length >= at + 5) Wide(band, 20 << (e[at + 1] & 3), e[at + 2], e[at + 3], ref width, ref center);
                    }
                    else if (e[0] == 106 && length >= 9 && (e[1] & 1) != 0 && (e[6] & 7) <= 4)
                    {
                        int wide = 20 << (e[6] & 7), channel = wide >= 160 ? e[8] : e[7];
                        if (channel > 0) { width = wide; center = Frequency(band, channel); }
                    }
                }
            }
            // Un centro que no contiene el canal principal es un dato mal anunciado.
            if (center != 0 && Math.Abs(center - network.Primary) <= width / 2) { network.Center = center; network.Width = width; }
            network.Standard = generation == 7 ? "Wi-Fi 7 (be)" : generation == 6 ? "Wi-Fi 6 (ax)" : generation == 5 ? "Wi-Fi 5 (ac)" : generation == 4 ? "Wi-Fi 4 (n)"
                : band == WifiBand.Ghz24 ? "Antiguo (b/g)" : "Antiguo (a)";
            network.Security = security != null && oldWpa != null && security.StartsWith("WPA2") ? "WPA/" + security : security ?? oldWpa ?? (privacy ? "WEP" : "Abierta");
        }

        /// <summary>El segundo centro, si está a 40 MHz del primero, indica un canal contiguo de 160 MHz.</summary>
        static void Wide(WifiBand band, int wide, int first, int second, ref int width, ref int center)
        {
            if (second > 0 && Math.Abs(second - first) == 8) { width = 160; center = Frequency(band, second); }
            else if (first > 0) { width = band == WifiBand.Ghz6 && wide == 160 ? 80 : wide; center = Frequency(band, first); }
        }

        static string Rsn(byte[] e)
        {
            int at = 6; // versión y cifrado de grupo
            if (e.Length < at + 2) return "WPA2";
            at += 2 + 4 * (e[at] | e[at + 1] << 8);
            if (e.Length < at + 2) return "WPA2";
            int count = e[at] | e[at + 1] << 8;
            bool psk = false, sae = false, owe = false, company = false, strong = false;
            for (int k = 0; k < count && at + 6 + 4 * k <= e.Length; k++)
            {
                int o = at + 2 + 4 * k;
                if (e[o] != 0 || e[o + 1] != 0x0F || e[o + 2] != 0xAC) continue;
                int type = e[o + 3];
                if (type == 2 || type == 4 || type == 6) psk = true;
                else if (type == 8 || type == 9 || type == 24 || type == 25) sae = true;
                else if (type == 18) owe = true;
                else if (type == 1 || type == 3 || type == 5) company = true;
                else if (type == 11 || type == 12 || type == 13) company = strong = true;
            }
            if (owe) return "Abierta con cifrado";
            if (company) return strong ? "WPA3 empresa" : "WPA2 empresa";
            return psk && sae ? "WPA2/WPA3" : sae ? "WPA3" : "WPA2";
        }

        // ---------- Windows ----------

        [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(int version, IntPtr reserved, out int negotiated, out IntPtr handle);
        [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern int WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern int WlanScan(IntPtr handle, ref Guid adapter, IntPtr ssid, IntPtr elements, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern int WlanGetNetworkBssList(IntPtr handle, ref Guid adapter, IntPtr ssid, int type, bool security, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern int WlanQueryInterface(IntPtr handle, ref Guid adapter, int code, IntPtr reserved, out int size, out IntPtr data, IntPtr type);
        [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr memory);

        const int AccessDenied = 5, ServiceNotActive = 1062, RadioInvalid = unchecked((int)0x80342002);
        const int RadioState = 4, CurrentConnection = 7;

        /// <summary>Lee las redes. Con scan pide antes a Windows que las busque, lo que tarda unos cuatro segundos.</summary>
        public static WifiReading Read(bool scan, CancellationToken token)
        {
            if (Environment.GetEnvironmentVariable("NETTO_WIFI_EJEMPLO") == "1") return Sample();
            var reading = new WifiReading();
            IntPtr handle;
            int version;
            try
            {
                int code = WlanOpenHandle(2, IntPtr.Zero, out version, out handle);
                if (code != 0) return Fail(reading, code);
            }
            catch (DllNotFoundException) { reading.Problem = WifiProblem.NoService; return reading; } // Windows Server sin wifi
            catch (EntryPointNotFoundException) { reading.Problem = WifiProblem.NoService; return reading; }
            try
            {
                Guid adapter;
                int code = Adapter(handle, reading, out adapter);
                if (code != 0) return Fail(reading, code);
                if (reading.Problem != WifiProblem.None) return reading;
                if (RadioIsOff(handle, adapter)) { reading.Problem = WifiProblem.RadioOff; return reading; }
                if (scan)
                {
                    code = WlanScan(handle, ref adapter, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                    if (code == AccessDenied || code == RadioInvalid) return Fail(reading, code);
                    // Otro error suele indicar que ya hay una búsqueda en marcha: se lee lo que haya.
                    if (token.WaitHandle.WaitOne(4000)) token.ThrowIfCancellationRequested();
                }
                IntPtr list;
                code = WlanGetNetworkBssList(handle, ref adapter, IntPtr.Zero, 3, false, IntPtr.Zero, out list);
                if (code != 0) return Fail(reading, code);
                try { ReadList(list, reading); }
                finally { WlanFreeMemory(list); }
                ReadConnection(handle, adapter, reading);
                return reading;
            }
            finally { WlanCloseHandle(handle, IntPtr.Zero); }
        }

        static WifiReading Fail(WifiReading reading, int code)
        {
            reading.ErrorCode = code;
            reading.Problem = code == AccessDenied ? WifiProblem.NoPermission : code == ServiceNotActive ? WifiProblem.NoService : code == RadioInvalid ? WifiProblem.RadioOff : WifiProblem.Error;
            return reading;
        }

        /// <summary>El adaptador conectado o, si no hay, el primero.</summary>
        static int Adapter(IntPtr handle, WifiReading reading, out Guid adapter)
        {
            const int Size = 532;
            adapter = Guid.Empty;
            IntPtr list;
            int code = WlanEnumInterfaces(handle, IntPtr.Zero, out list);
            if (code != 0) return code;
            try
            {
                int count = Marshal.ReadInt32(list), chosen = 0;
                if (count == 0) { reading.Problem = WifiProblem.NoAdapter; return 0; }
                for (int i = count - 1; i >= 0; i--) if (Marshal.ReadInt32(list, 8 + i * Size + 528) == 1) chosen = i;
                var id = new byte[16];
                Marshal.Copy(IntPtr.Add(list, 8 + chosen * Size), id, 0, 16);
                adapter = new Guid(id);
                reading.Adapter = Marshal.PtrToStringUni(IntPtr.Add(list, 8 + chosen * Size + 16));
                return 0;
            }
            finally { WlanFreeMemory(list); }
        }

        static bool RadioIsOff(IntPtr handle, Guid adapter)
        {
            int size;
            IntPtr data;
            if (WlanQueryInterface(handle, ref adapter, RadioState, IntPtr.Zero, out size, out data, IntPtr.Zero) != 0) return false;
            try
            {
                int count = Math.Min(Marshal.ReadInt32(data), (size - 4) / 12);
                for (int i = 0; i < count; i++) // 2 es apagado, por programa o con un interruptor
                    if (Marshal.ReadInt32(data, 4 + i * 12 + 4) != 2 && Marshal.ReadInt32(data, 4 + i * 12 + 8) != 2) return false;
                return count > 0;
            }
            finally { WlanFreeMemory(data); }
        }

        static string Ssid(IntPtr at)
        {
            var bytes = new byte[Math.Max(0, Math.Min(32, Marshal.ReadInt32(at)))];
            Marshal.Copy(IntPtr.Add(at, 4), bytes, 0, bytes.Length);
            return Encoding.UTF8.GetString(bytes);
        }

        static string Mac(IntPtr at)
        {
            var bytes = new byte[6];
            Marshal.Copy(at, bytes, 0, 6);
            return BitConverter.ToString(bytes).Replace('-', ':');
        }

        // Posiciones dentro de WLAN_BSS_ENTRY, que mide 360 bytes en 32 y 64 bits.
        static void ReadList(IntPtr list, WifiReading reading)
        {
            const int Size = 360;
            long total = (uint)Marshal.ReadInt32(list);
            int count = Marshal.ReadInt32(list, 4);
            for (int i = 0; i < count && 8 + (i + 1L) * Size <= total; i++)
            {
                IntPtr entry = IntPtr.Add(list, 8 + i * Size);
                var network = new WifiNetwork
                {
                    Name = Ssid(entry), Bssid = Mac(IntPtr.Add(entry, 40)), Signal = Marshal.ReadInt32(entry, 56),
                    Primary = Marshal.ReadInt32(entry, 92) / 1000
                };
                if (network.Primary < 2400 || network.Primary > 7200) continue;
                long offset = (uint)Marshal.ReadInt32(entry, 352), length = (uint)Marshal.ReadInt32(entry, 356);
                var elements = new byte[8 + i * (long)Size + offset + length <= total ? length : 0];
                Marshal.Copy(new IntPtr(entry.ToInt64() + offset), elements, 0, elements.Length);
                ReadElements(network, elements, (Marshal.ReadInt16(entry, 88) & 0x10) != 0);
                reading.Networks.Add(network);
            }
            reading.Networks = reading.Networks.GroupBy(n => n.Bssid + n.Primary).Select(g => g.First()).OrderByDescending(n => n.Signal).ToList();
        }

        static void ReadConnection(IntPtr handle, Guid adapter, WifiReading reading)
        {
            int size;
            IntPtr data;
            if (WlanQueryInterface(handle, ref adapter, CurrentConnection, IntPtr.Zero, out size, out data, IntPtr.Zero) != 0) return; // sin conexión
            try
            {
                if (size < 588 || Marshal.ReadInt32(data) != 1) return;
                string bssid = Mac(IntPtr.Add(data, 560));
                reading.Receive = Marshal.ReadInt32(data, 580) / 1000;
                reading.Send = Marshal.ReadInt32(data, 584) / 1000;
                reading.Current = reading.Networks.FirstOrDefault(n => n.Bssid == bssid)
                    ?? new WifiNetwork { Name = Ssid(IntPtr.Add(data, 520)), Bssid = bssid, Signal = Marshal.ReadInt32(data, 576) / 2 - 100 };
                reading.Current.Connected = true;
            }
            finally { WlanFreeMemory(data); }
        }

        static int samples;

        /// <summary>Datos inventados para revisar la pantalla en equipos sin wifi. Solo con la variable NETTO_WIFI_EJEMPLO.</summary>
        static WifiReading Sample()
        {
            int wave = (int)(4 * Math.Sin(samples++));
            Func<string, int, int, WifiBand, int, int, int, string, string, WifiNetwork> make = (name, id, signal, band, channel, center, width, standard, security) => new WifiNetwork
            {
                Name = name, Bssid = "02:00:00:00:00:" + id.ToString("X2", CultureInfo.InvariantCulture), Signal = signal + (id % 2 == 0 ? wave : -wave), Primary = Frequency(band, channel),
                Center = Frequency(band, center), Width = width, Standard = standard, Security = security
            };
            var reading = new WifiReading { Adapter = "Datos de ejemplo", Receive = 866, Send = 780 };
            reading.Networks.Add(make("Mi casa", 1, -52, WifiBand.Ghz5, 36, 42, 80, "Wi-Fi 6 (ax)", "WPA2/WPA3"));
            reading.Networks.Add(make("Mi casa", 2, -47, WifiBand.Ghz24, 1, 1, 20, "Wi-Fi 6 (ax)", "WPA2/WPA3"));
            reading.Networks.Add(make("Vecino del segundo", 3, -63, WifiBand.Ghz24, 1, 3, 40, "Wi-Fi 4 (n)", "WPA2"));
            reading.Networks.Add(make("Cafetería", 4, -71, WifiBand.Ghz24, 6, 6, 20, "Wi-Fi 4 (n)", "Abierta"));
            reading.Networks.Add(make("", 5, -82, WifiBand.Ghz24, 11, 11, 20, "Wi-Fi 5 (ac)", "WPA2 empresa"));
            reading.Networks.Add(make("Vecino del segundo", 6, -70, WifiBand.Ghz5, 40, 42, 80, "Wi-Fi 5 (ac)", "WPA2"));
            reading.Networks.Add(make("Oficina", 7, -78, WifiBand.Ghz5, 100, 114, 160, "Wi-Fi 6 (ax)", "WPA3 empresa"));
            reading.Networks.Add(make("Router nuevo", 8, -66, WifiBand.Ghz6, 37, 39, 80, "Wi-Fi 7 (be)", "WPA3"));
            reading.Networks = reading.Networks.OrderByDescending(n => n.Signal).ToList();
            reading.Current = reading.Networks.First(n => n.Bssid.EndsWith("01"));
            reading.Current.Connected = true;
            return reading;
        }
    }

    /// <summary>Señal de cada red durante los últimos minutos.</summary>
    public class SignalHistory
    {
        public static readonly TimeSpan Length = TimeSpan.FromMinutes(5);
        public class Sample { public DateTime Time; public Dictionary<string, int> Signals; }
        public readonly List<Sample> Samples = new List<Sample>();

        public void Add(DateTime time, IEnumerable<WifiNetwork> networks)
        {
            Samples.RemoveAll(s => s.Time < time - Length || s.Time > time);
            Samples.Add(new Sample { Time = time, Signals = networks.GroupBy(n => n.Bssid).ToDictionary(g => g.Key, g => g.First().Signal) });
        }
    }
}
