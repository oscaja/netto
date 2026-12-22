// Dispositivos conectados: busca equipos en la red propia, los identifica y recuerda cuáles son conocidos.
// La lista de equipos conocidos se guarda solo en este PC.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Netto
{
    /// <summary>La red por la que este equipo sale a internet.</summary>
    public class LocalNetwork
    {
        public string Adapter = "";
        public bool Wifi, Vpn;
        /// <summary>Address es null si no hay red. Gateway puede ser null.</summary>
        public IPAddress Address, Mask, Gateway;

        public static LocalNetwork Find()
        {
            IPAddress used = null;
            try
            {
                // Conectar un socket UDP no envía nada: solo pregunta a Windows qué adaptador usaría.
                using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    socket.Connect(IPAddress.Parse("1.1.1.1"), 53);
                    used = ((IPEndPoint)socket.LocalEndPoint).Address;
                }
            }
            catch (SocketException) { }
            var all = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(n =>
                {
                    var data = n.GetIPProperties();
                    var own = data.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork).OrderByDescending(a => a.Address.Equals(used)).FirstOrDefault();
                    return new
                    {
                        Physical = n.NetworkInterfaceType == NetworkInterfaceType.Ethernet || n.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet || n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211,
                        Network = new LocalNetwork
                        {
                            Adapter = n.Name, Wifi = n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211,
                            Address = own == null ? null : own.Address, Mask = own == null ? null : own.IPv4Mask,
                            Gateway = data.GatewayAddresses.Select(g => g.Address).FirstOrDefault(g => g.AddressFamily == AddressFamily.InterNetwork && !g.Equals(IPAddress.Any))
                        }
                    };
                }).Where(n => n.Network.Address != null).ToList();
            var route = all.FirstOrDefault(n => n.Network.Address.Equals(used));
            // Una VPN no es la red de casa: se usa el adaptador físico que tiene router.
            var chosen = route != null && route.Physical && route.Network.Gateway != null ? route
                : all.FirstOrDefault(n => n.Physical && n.Network.Gateway != null) ?? route ?? all.FirstOrDefault(n => n.Physical);
            if (chosen == null) return new LocalNetwork();
            chosen.Network.Vpn = route != null && route != chosen;
            return chosen.Network;
        }
    }

    public class Device
    {
        public string Name = "", Address = "", Mac = "", Maker = "";
        public bool Self, Router;
    }

    public enum DeviceState { New, Present, Away }

    /// <summary>Un equipo guardado. Las propiedades son las del archivo.</summary>
    public class KnownDevice
    {
        public string Mac { get; set; }
        public string Name { get; set; }
        public string Address { get; set; }
        /// <summary>Último día que se vio, como 2026-12-31.</summary>
        public string Seen { get; set; }
        public bool Known { get; set; }
    }

    public class DeviceEntry
    {
        public Device Device;
        public DeviceState State;
        public string Seen = "";
    }

    public class DeviceScan
    {
        /// <summary>Texto para el usuario si no se ha podido buscar.</summary>
        public string Problem;
        /// <summary>Se ha buscado solo en las direcciones cercanas porque la red es muy grande.</summary>
        public bool Partial;
        /// <summary>Distingue una red de otra: la dirección física del router o, si no se sabe, la suya de red.</summary>
        public string NetworkId = "";
        public List<Device> Devices = new List<Device>();
    }

    public static class Devices
    {
        const int MaxAddresses = 1022;

        public static bool IsPrivate(IPAddress address)
        {
            var b = address.GetAddressBytes();
            return b.Length == 4 && (b[0] == 10 || b[0] == 172 && b[1] >= 16 && b[1] < 32 || b[0] == 192 && b[1] == 168);
        }

        static uint Number(IPAddress address)
        {
            var b = address.GetAddressBytes();
            return (uint)b[0] << 24 | (uint)b[1] << 16 | (uint)b[2] << 8 | b[3];
        }

        static IPAddress Address(uint n) { return new IPAddress(new[] { (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n }); }

        /// <summary>Las direcciones de la red, sin la primera ni la última. Si son demasiadas, las 254 cercanas a la propia.</summary>
        public static List<IPAddress> Range(IPAddress own, IPAddress mask, out bool partial)
        {
            uint m = Number(mask), me = Number(own);
            partial = ~m > MaxAddresses + 1;
            if (partial) m = 0xFFFFFF00;
            uint first = me & m, last = first | ~m;
            var list = new List<IPAddress>();
            for (uint n = first + 1; n < last && n > first; n++) list.Add(Address(n));
            return list;
        }

        // ---------- Fabricante ----------

        static Dictionary<string, string> makers;

        public static Dictionary<string, string> ReadMakers(Stream packed)
        {
            var result = new Dictionary<string, string>();
            using (var reader = new StreamReader(new GZipStream(packed, CompressionMode.Decompress), Encoding.UTF8))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    int tab = line.IndexOf('\t');
                    string name = line.Substring(0, tab);
                    for (int i = tab + 1; i + 6 <= line.Length; i += 6) result[line.Substring(i, 6)] = name;
                }
            }
            return result;
        }

        public static string Maker(string mac, Dictionary<string, string> known)
        {
            if (mac.Length < 8) return "";
            if ((Convert.ToInt32(mac.Substring(0, 2), 16) & 2) != 0) return "Dirección privada";
            string name;
            return known.TryGetValue(mac.Substring(0, 8).Replace(":", ""), out name) ? name : "Desconocido";
        }

        static Dictionary<string, string> Makers()
        {
            if (makers != null) return makers;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("fabricantes.gz"))
                return makers = stream == null ? new Dictionary<string, string>() : ReadMakers(stream);
        }

        // ---------- Nombre ----------

        /// <summary>Quita el dominio local y lo que no se puede enseñar. Lo que dice otro equipo no es de fiar.</summary>
        public static string CleanName(string name, string address)
        {
            name = Regex.Replace(name ?? "", @"[\p{C}]", "").Trim().TrimEnd('.');
            if (name == address || name.EndsWith(".in-addr.arpa", StringComparison.OrdinalIgnoreCase)) return "";
            if (Regex.IsMatch(name, @"^[\w-]+(\.[\w-]+)+$")) name = name.Substring(0, name.IndexOf('.'));
            return name.Length > 60 ? name.Substring(0, 60) : name;
        }

        /// <summary>Pregunta por mDNS qué nombre tiene una dirección.</summary>
        public static byte[] NameQuery(IPAddress address)
        {
            var packet = new List<byte> { 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
            foreach (var label in address.GetAddressBytes().Reverse().Select(b => b.ToString()).Concat(new[] { "in-addr", "arpa" }))
            {
                packet.Add((byte)label.Length);
                packet.AddRange(Encoding.ASCII.GetBytes(label));
            }
            packet.AddRange(new byte[] { 0, 0, 12, 0x80, 1 }); // PTR, con respuesta directa
            return packet.ToArray();
        }

        /// <summary>El primer nombre (PTR) de una respuesta, o vacío si no lo trae o está mal formada.</summary>
        public static string ReadAnswer(byte[] data)
        {
            if (data.Length < 12) return "";
            int questions = data[4] << 8 | data[5], answers = data[6] << 8 | data[7], at = 12;
            for (int i = 0; i < questions; i++)
            {
                if (ReadName(data, ref at) == null) return "";
                at += 4;
            }
            for (int i = 0; i < answers; i++)
            {
                if (ReadName(data, ref at) == null || at + 10 > data.Length) return "";
                int type = data[at] << 8 | data[at + 1], length = data[at + 8] << 8 | data[at + 9];
                at += 10;
                if (at + length > data.Length) return "";
                int start = at;
                if (type == 12) return ReadName(data, ref start) ?? "";
                at += length;
            }
            return "";
        }

        static string ReadName(byte[] data, ref int at)
        {
            var labels = new List<string>();
            int i = at, jumps = 0;
            bool jumped = false;
            while (i < data.Length)
            {
                int length = data[i];
                if (length == 0)
                {
                    if (!jumped) at = i + 1;
                    return string.Join(".", labels);
                }
                if ((length & 0xC0) == 0xC0)
                {
                    if (i + 1 >= data.Length || ++jumps > 10) return null;
                    if (!jumped) at = i + 2;
                    jumped = true;
                    i = (length & 0x3F) << 8 | data[i + 1];
                }
                else
                {
                    if (length > 63 || i + 1 + length > data.Length) return null;
                    labels.Add(Encoding.UTF8.GetString(data, i + 1, length));
                    i += length + 1;
                }
            }
            return null;
        }

        static string AskName(IPAddress address)
        {
            try
            {
                using (var client = new UdpClient(AddressFamily.InterNetwork))
                {
                    client.Client.ReceiveTimeout = 1500;
                    client.Connect(address, 5353); // solo acepta respuestas de ese equipo
                    var query = NameQuery(address);
                    client.Send(query, query.Length);
                    IPEndPoint from = null;
                    return ReadAnswer(client.Receive(ref from));
                }
            }
            catch (SocketException) { return ""; }
        }

        static string DnsName(IPAddress address)
        {
            try { return Dns.GetHostEntry(address).HostName; }
            catch (SocketException) { return ""; }
        }

        /// <summary>Pregunta a televisores, altavoces y routers dónde describen su nombre (SSDP). Solo vale una dirección del propio equipo.</summary>
        static Dictionary<string, Uri> Describe(IPAddress own, CancellationToken token)
        {
            var found = new Dictionary<string, Uri>();
            try
            {
                using (var client = new UdpClient(new IPEndPoint(own, 0)))
                {
                    var target = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
                    var query = Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: upnp:rootdevice\r\n\r\n");
                    client.Send(query, query.Length, target);
                    client.Send(query, query.Length, target);
                    var end = DateTime.UtcNow.AddSeconds(3);
                    while (DateTime.UtcNow < end && !token.IsCancellationRequested)
                    {
                        if (client.Available == 0) { Thread.Sleep(50); continue; }
                        IPEndPoint from = null;
                        var match = Regex.Match(Encoding.ASCII.GetString(client.Receive(ref from)), @"^LOCATION:\s*(\S+)", RegexOptions.IgnoreCase | RegexOptions.Multiline);
                        Uri address;
                        if (match.Success && Uri.TryCreate(match.Groups[1].Value, UriKind.Absolute, out address) && address.Scheme == "http" && address.Host == from.Address.ToString())
                            found[address.Host] = address;
                    }
                }
            }
            catch (SocketException) { }
            return found;
        }

        static string ReadDescription(Uri address)
        {
            try
            {
                var request = (HttpWebRequest)WebRequest.Create(address);
                request.Timeout = request.ReadWriteTimeout = 2000;
                request.AllowAutoRedirect = false;
                request.Proxy = null;
                using (var response = request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream()))
                {
                    var buffer = new char[32768];
                    return FriendlyName(new string(buffer, 0, reader.ReadBlock(buffer, 0, buffer.Length)));
                }
            }
            catch (WebException) { return ""; }
            catch (IOException) { return ""; }
        }

        public static string FriendlyName(string xml)
        {
            var match = Regex.Match(xml, "<friendlyName>([^<]{1,200})</friendlyName>");
            return match.Success ? WebUtility.HtmlDecode(match.Groups[1].Value) : "";
        }

        // ---------- Búsqueda ----------

        [DllImport("iphlpapi.dll")] static extern int SendARP(int target, int source, byte[] mac, ref int length);

        /// <summary>La dirección física de un equipo de la red local, o null si no contesta. Contestan también los que ignoran el ping.</summary>
        public static string Ask(IPAddress address, IPAddress own)
        {
            var mac = new byte[6];
            int length = 6;
            if (SendARP(BitConverter.ToInt32(address.GetAddressBytes(), 0), BitConverter.ToInt32(own.GetAddressBytes(), 0), mac, ref length) != 0 || length != 6 || mac.All(b => b == 0)) return null;
            return BitConverter.ToString(mac).Replace('-', ':');
        }

        /// <summary>Reparte el trabajo entre varios hilos. Las llamadas no se pueden interrumpir, así que al pasar el límite se sigue sin ellas.</summary>
        static void Spread<T>(List<T> items, int threads, int limit, CancellationToken token, Action<T> work)
        {
            int next = -1;
            var stop = DateTime.UtcNow.AddMilliseconds(limit);
            var all = Enumerable.Range(0, Math.Min(threads, items.Count)).Select(_ => Task.Factory.StartNew(() =>
            {
                int i;
                while (!token.IsCancellationRequested && DateTime.UtcNow < stop && (i = Interlocked.Increment(ref next)) < items.Count) work(items[i]);
            }, TaskCreationOptions.LongRunning)).ToArray();
            Task.WaitAll(all, limit, token);
        }

        /// <summary>Busca los equipos. progress recibe el porcentaje.</summary>
        public static DeviceScan Scan(CancellationToken token, Action<int> progress)
        {
            if (Environment.GetEnvironmentVariable("NETTO_RED_EJEMPLO") == "1") return Sample();
            var scan = new DeviceScan();
            var network = LocalNetwork.Find();
            if (network.Address == null) { scan.Problem = "Este equipo no está conectado a ninguna red."; return scan; }
            if (!IsPrivate(network.Address) || network.Mask == null)
            {
                scan.Problem = "La red de " + network.Adapter + " no es una red local normal, así que Netto no busca en ella.";
                return scan;
            }
            var addresses = Range(network.Address, network.Mask, out scan.Partial).Where(a => !a.Equals(network.Address)).ToList();
            if (network.Gateway != null && !addresses.Contains(network.Gateway) && IsPrivate(network.Gateway)) addresses.Insert(0, network.Gateway);

            var described = Task.Factory.StartNew(() => Describe(network.Address, token), TaskCreationOptions.LongRunning);
            var found = new ConcurrentDictionary<string, string>();
            int done = 0;
            Spread(addresses, addresses.Count > 254 ? 128 : 64, 90000, token, address =>
            {
                string mac = Ask(address, network.Address);
                if (mac != null) found[address.ToString()] = mac;
                progress(Interlocked.Increment(ref done) * 90 / addresses.Count);
            });
            token.ThrowIfCancellationRequested();

            string gateway = network.Gateway == null ? "" : network.Gateway.ToString(), router;
            scan.NetworkId = found.TryGetValue(gateway, out router) ? router : gateway + "/" + network.Mask;

            var locations = described.Result;
            var answers = new ConcurrentDictionary<string, string>();
            Spread(found.Keys.ToList(), 48, 12000, token, address =>
            {
                var ip = IPAddress.Parse(address);
                Uri where;
                string name = CleanName(AskName(ip), address);
                if (name.Length == 0 && locations.TryGetValue(address, out where)) name = CleanName(ReadDescription(where), address);
                if (name.Length == 0) name = CleanName(DnsName(ip), address);
                answers[address] = name;
            });
            token.ThrowIfCancellationRequested();

            var known = Makers();
            foreach (var pair in found.ToArray())
            {
                string name;
                answers.TryGetValue(pair.Key, out name);
                scan.Devices.Add(new Device { Address = pair.Key, Mac = pair.Value, Name = name ?? "", Maker = Maker(pair.Value, known), Router = pair.Key == gateway });
            }
            var self = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.GetIPProperties().UnicastAddresses.Any(a => a.Address.Equals(network.Address)));
            string own = self == null ? "" : string.Join(":", self.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2")));
            scan.Devices.Add(new Device { Address = network.Address.ToString(), Mac = own, Name = Environment.MachineName, Maker = Maker(own, known), Self = true });
            progress(100);
            return scan;
        }

        // ---------- Equipos conocidos ----------

        static readonly object FileLock = new object();
        public static string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Netto\dispositivos.json");

        static Dictionary<string, List<KnownDevice>> Load()
        {
            try
            {
                var data = new JavaScriptSerializer().Deserialize<Dictionary<string, List<KnownDevice>>>(File.ReadAllText(FilePath));
                if (data != null) return data.Where(p => p.Value != null).ToDictionary(p => p.Key, p => p.Value.Where(k => k != null && !string.IsNullOrEmpty(k.Mac)).ToList());
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (ArgumentException) { } // archivo estropeado: se empieza de nuevo
            catch (InvalidOperationException) { }
            return new Dictionary<string, List<KnownDevice>>();
        }

        static void Save(Dictionary<string, List<KnownDevice>> data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            string temporary = FilePath + ".tmp";
            File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(data));
            if (File.Exists(FilePath)) File.Replace(temporary, FilePath, null); else File.Move(temporary, FilePath);
        }

        /// <summary>Compara lo encontrado con lo guardado y lo guarda. first indica que es la primera búsqueda en esta red.</summary>
        public static List<DeviceEntry> Remember(DeviceScan scan, DateTime today, out bool first)
        {
            lock (FileLock)
            {
                var data = Load();
                List<KnownDevice> known;
                if (!data.TryGetValue(scan.NetworkId, out known)) data[scan.NetworkId] = known = new List<KnownDevice>();
                var entries = Merge(known, scan.Devices, today, out first);
                Save(data);
                return entries;
            }
        }

        public static List<DeviceEntry> Merge(List<KnownDevice> known, List<Device> found, DateTime today, out bool first)
        {
            first = known.Count == 0;
            string day = today.ToString("yyyy-MM-dd"), recent = today.AddDays(-30).ToString("yyyy-MM-dd");
            var entries = new List<DeviceEntry>();
            foreach (var device in found)
            {
                var saved = known.FirstOrDefault(k => k.Mac == device.Mac);
                if (saved == null) known.Add(saved = new KnownDevice { Mac = device.Mac, Known = first || device.Self || device.Router });
                if (device.Name.Length > 0) saved.Name = device.Name;
                else device.Name = saved.Name ?? ""; // hoy no ha dicho su nombre, pero otro día sí
                saved.Address = device.Address;
                saved.Seen = day;
                entries.Add(new DeviceEntry { Device = device, State = saved.Known ? DeviceState.Present : DeviceState.New, Seen = day });
            }
            foreach (var saved in known.Where(k => found.All(d => d.Mac != k.Mac) && string.CompareOrdinal(k.Seen, recent) >= 0))
                entries.Add(new DeviceEntry { Device = new Device { Mac = saved.Mac, Name = saved.Name ?? "", Address = saved.Address ?? "" }, State = DeviceState.Away, Seen = saved.Seen });
            return entries.OrderBy(e => e.State).ThenByDescending(e => e.Device.Router).ThenByDescending(e => e.Device.Self)
                .ThenBy(e => { IPAddress ip; return IPAddress.TryParse(e.Device.Address, out ip) && ip.AddressFamily == AddressFamily.InterNetwork ? Number(ip) : 0; }).ToList();
        }

        public static void AcceptAll(string network)
        {
            lock (FileLock)
            {
                var data = Load();
                List<KnownDevice> known;
                if (!data.TryGetValue(network, out known)) return;
                foreach (var device in known) device.Known = true;
                Save(data);
            }
        }

        /// <summary>Borra los equipos guardados de todas las redes.</summary>
        public static void Forget() { lock (FileLock) if (File.Exists(FilePath)) File.Delete(FilePath); }

        /// <summary>El fabricante de un equipo guardado, que no se guarda.</summary>
        public static string MakerOf(string mac) { return Maker(mac, Makers()); }

        /// <summary>Datos inventados para revisar la pantalla. Solo con la variable NETTO_RED_EJEMPLO.</summary>
        static DeviceScan Sample()
        {
            var scan = new DeviceScan { NetworkId = "ejemplo" };
            Action<string, string, string, bool, bool> add = (name, address, mac, router, self) => scan.Devices.Add(new Device { Name = name, Address = address, Mac = mac, Maker = MakerOf(mac), Router = router, Self = self });
            add("Router de ejemplo", "192.168.1.1", "50:C7:BF:00:00:01", true, false);
            add("PC-DE-EJEMPLO", "192.168.1.20", "00:15:5D:00:00:02", false, true);
            add("Televisor del salón", "192.168.1.35", "00:1E:75:00:00:03", false, false);
            add("", "192.168.1.41", "DA:A1:19:00:00:04", false, false);
            return scan;
        }
    }
}
