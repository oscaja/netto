// Test de velocidad de la conexión, con los servidores públicos de LibreSpeed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Netto
{
    public class SpeedServer
    {
        public string Name;
        public Uri Down, Up;
        public int Latency;
    }

    public static class NetworkSpeed
    {
        const string ListUrl = "https://librespeed.org/backend-servers/servers.php";
        const int PerServer = 6, FirstPart = 25000, MaxPart = 2000000; // hay servidores que no aceptan envíos mayores
        const int MaxServers = 5;
        /// <summary>Tope de datos: en conexiones muy rápidas la medición termina antes.</summary>
        public const long MaxDown = 300000000, MaxUp = 300000000;
        public static TimeSpan Duration = TimeSpan.FromSeconds(8);

        public static double Mbps(long bytes, double seconds) { return seconds <= 0 ? 0 : bytes * 8 / seconds / 1000000; }

        public static string Text(double mbps) { return mbps.ToString(mbps < 10 ? "0.0" : "0"); }

        /// <summary>Orientación según lo que piden los servicios de vídeo: unos 5 Mbps en HD y 25 en 4K.</summary>
        public static string Describe(double down, double up)
        {
            string text = down < 5 ? "Bajada lenta: el vídeo en HD puede pararse."
                : down < 25 ? "Bajada suficiente para navegar y ver vídeo en HD."
                : down < 100 ? "Buena bajada: permite ver vídeo en 4K."
                : "Bajada muy buena: permite varios vídeos en 4K a la vez.";
            return text + (up < 3 ? " La subida es baja para videollamadas y copias en la nube." : "");
        }

        static HttpWebRequest Create(Uri url)
        {
            if (ServicePointManager.SecurityProtocol != 0) ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Timeout = request.ReadWriteTimeout = 8000;
            request.KeepAlive = true;
            request.ServicePoint.ConnectionLimit = PerServer * 2;
            request.ServicePoint.Expect100Continue = false;
            request.ServicePoint.UseNagleAlgorithm = false;
            return request;
        }

        /// <summary>Lee la lista de servidores. Solo admite direcciones https.</summary>
        public static List<SpeedServer> Parse(string json)
        {
            var servers = new List<SpeedServer>();
            foreach (var item in new JavaScriptSerializer().Deserialize<List<Dictionary<string, object>>>(json))
            {
                object name, server, down, up;
                if (!item.TryGetValue("name", out name) || !item.TryGetValue("server", out server) || !item.TryGetValue("dlURL", out down) || !item.TryGetValue("ulURL", out up)) continue;
                string root = Convert.ToString(server);
                if (root.StartsWith("//")) root = "https:" + root;
                Uri address;
                if (!Uri.TryCreate(root.TrimEnd('/') + "/", UriKind.Absolute, out address) || address.Scheme != "https") continue;
                var found = new SpeedServer { Name = Convert.ToString(name) };
                if (!Uri.TryCreate(address, Convert.ToString(down), out found.Down) || !Uri.TryCreate(address, Convert.ToString(up), out found.Up)) continue;
                if (found.Down.Host == address.Host && found.Up.Host == address.Host) servers.Add(found);
            }
            return servers;
        }

        public static List<SpeedServer> Servers(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using (var response = Create(new Uri(ListUrl)).GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream())) return Parse(reader.ReadToEnd());
        }

        /// <summary>Milisegundos de ida y vuelta: lo que tarda en abrirse una conexión. -1 si no responde.</summary>
        public static int Latency(Uri server, int times, CancellationToken token)
        {
            var good = new List<double>();
            try
            {
                var addresses = Dns.GetHostAddresses(server.Host);
                var address = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addresses[0];
                for (int i = 0; i < times; i++)
                {
                    token.ThrowIfCancellationRequested();
                    using (var client = new TcpClient(address.AddressFamily))
                    {
                        var clock = Stopwatch.StartNew();
                        var attempt = client.BeginConnect(address, server.Port, null, null);
                        if (!attempt.AsyncWaitHandle.WaitOne(1500)) return -1;
                        client.EndConnect(attempt);
                        good.Add(clock.Elapsed.TotalMilliseconds);
                    }
                }
            }
            catch (SocketException) { return -1; }
            return Math.Max(1, (int)Math.Round(good.OrderBy(t => t).ElementAt(good.Count / 2)));
        }

        /// <summary>Los servidores más cercanos que responden bien. Usar varios evita medir el límite de uno solo.</summary>
        public static List<SpeedServer> Choose(List<SpeedServer> servers, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var checks = servers.Select(s => Task.Factory.StartNew(() => { s.Latency = Latency(s.Down, 3, token); }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
            try { Task.WaitAll(checks); }
            catch (AggregateException) { token.ThrowIfCancellationRequested(); throw; }
            var chosen = new List<SpeedServer>();
            foreach (var server in servers.Where(s => s.Latency > 0).OrderBy(s => s.Latency))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var request = Create(new Uri(server.Down + "?ckSize=1"));
                    request.Timeout = 3000;
                    using (request.GetResponse()) request.Abort();
                    chosen.Add(server);
                    if (chosen.Count == MaxServers) break;
                }
                catch (WebException) { }
            }
            if (chosen.Count == 0) throw new IOException("Ningún servidor de medición responde.");
            return chosen;
        }

        /// <summary>Envía un bloque y espera a que el servidor lo confirme: lo que Windows tiene en cola aún no se ha enviado.</summary>
        static void Send(HttpWebRequest request, int part, byte[] buffer, ref int stop)
        {
            request.Method = "POST";
            request.ContentType = "application/octet-stream";
            request.AllowWriteStreamBuffering = false;
            request.ContentLength = part;
            using (var stream = request.GetRequestStream())
                for (int sent = 0; sent < part && Volatile.Read(ref stop) == 0; )
                {
                    int size = Math.Min(buffer.Length, part - sent);
                    stream.Write(buffer, 0, size);
                    sent += size;
                }
            using (request.GetResponse()) { }
        }

        /// <summary>Mide en Mbps con varias conexiones a la vez. Descarta el arranque, que siempre es más lento.</summary>
        public static double Measure(List<SpeedServer> servers, bool upload, CancellationToken token, Action<double> progress)
        {
            long total = 0, max = upload ? MaxUp : MaxDown;
            int stop = 0, failed = 0;
            Exception error = null;
            var warmUp = TimeSpan.FromSeconds(Duration.TotalSeconds * 0.15);
            var requests = new HttpWebRequest[servers.Count * PerServer];
            var workers = Enumerable.Range(0, requests.Length).Select(n => Task.Factory.StartNew(() =>
            {
                var server = servers[n % servers.Count];
                var buffer = new byte[65536];
                int part = FirstPart;
                try
                {
                    while (Volatile.Read(ref stop) == 0)
                    {
                        var request = Create(upload ? server.Up : new Uri(server.Down + "?ckSize=100"));
                        requests[n] = request;
                        if (upload)
                        {
                            // Cada envío dura una fracción de segundo: así el recuento avanza también en líneas lentas.
                            var time = Stopwatch.StartNew();
                            Send(request, part, buffer, ref stop);
                            Interlocked.Add(ref total, part);
                            if (time.Elapsed.TotalSeconds < 0.15) part = Math.Min(MaxPart, part * 2);
                            continue;
                        }
                        using (var response = request.GetResponse())
                        using (var stream = response.GetResponseStream())
                        {
                            int read;
                            while (Volatile.Read(ref stop) == 0 && (read = stream.Read(buffer, 0, buffer.Length)) > 0) Interlocked.Add(ref total, read);
                            if (Volatile.Read(ref stop) != 0) request.Abort();
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (Volatile.Read(ref stop) != 0) return;
                    Interlocked.Increment(ref failed);
                    Interlocked.CompareExchange(ref error, ex, null);
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

            var clock = Stopwatch.StartNew();
            long startBytes = 0;
            double startTime = 0, speed = 0;
            bool warm = false;
            while (true)
            {
                bool finished = Task.WaitAll(workers, 100);
                double now = clock.Elapsed.TotalSeconds;
                long bytes = Interlocked.Read(ref total);
                speed = Mbps(bytes - startBytes, now - startTime);
                if (progress != null) progress(speed);
                if (finished || Volatile.Read(ref failed) * 2 > workers.Length || token.IsCancellationRequested || bytes >= max || clock.Elapsed >= Duration) break;
                if (!warm && clock.Elapsed >= warmUp) { warm = true; startBytes = bytes; startTime = now; }
            }
            Volatile.Write(ref stop, 1);
            foreach (var request in requests) if (request != null) request.Abort();
            Task.WaitAll(workers, 3000);
            token.ThrowIfCancellationRequested();
            // Alguna conexión puede caerse, pero con más de la mitad caídas la velocidad saldría más baja que la real.
            if (failed * 2 > workers.Length) throw error;
            if (Interlocked.Read(ref total) == 0) throw error ?? new IOException("El servidor de medición no responde.");
            return speed;
        }
    }
}
