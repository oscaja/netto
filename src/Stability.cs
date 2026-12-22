// Estabilidad de la conexión: mide cada segundo el router e internet y dice cuál de los dos falla.
// Los umbrales son los mismos que en Netto para Android.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Netto
{
    public enum Quality { Good, Fair, Bad }

    /// <summary>Resumen de una serie de medidas en milisegundos, una por segundo. -1 es sin respuesta.</summary>
    public class ProbeStats
    {
        public int Sent, Lost, Cuts, LongestCut, Latency, Jitter;
        public double LostPercent { get { return Sent == 0 ? 0 : Lost * 100.0 / Sent; } }
        public bool Silent { get { return Lost == Sent; } }

        /// <summary>Segundos seguidos sin respuesta que cuentan como corte.</summary>
        public const int CutLength = 3;

        public static ProbeStats From(IList<int> times)
        {
            var stats = new ProbeStats { Sent = times.Count, Lost = times.Count(t => t < 0) };
            var good = times.Where(t => t >= 0).ToList();
            if (good.Count > 0) stats.Latency = good.OrderBy(t => t).ElementAt(good.Count / 2);
            if (good.Count > 1) stats.Jitter = (int)Math.Round(good.Skip(1).Zip(good, (a, b) => Math.Abs(a - b)).Average());
            int run = 0;
            foreach (int time in times)
            {
                run = time < 0 ? run + 1 : 0;
                if (run == CutLength) stats.Cuts++;
                if (run >= CutLength) stats.LongestCut = Math.Max(stats.LongestCut, run);
            }
            return stats;
        }

        static Quality Rate(double value, double good, double fair) { return value <= good ? Quality.Good : value <= fair ? Quality.Fair : Quality.Bad; }

        /// <summary>Manda el peor dato.</summary>
        public Quality Level(bool router)
        {
            if (Cuts > 0 || Silent) return Quality.Bad;
            return new[] { Rate(LostPercent, 1, 3), Rate(Latency, router ? 20 : 60, router ? 50 : 150), Rate(Jitter, router ? 15 : 20, router ? 30 : 50) }.Max();
        }
    }

    public class StabilityResult
    {
        public ProbeStats Router, Internet;
        public string Title, Text;
        public Quality Level;
    }

    public class StabilitySample { public int Router, Internet; }

    public static class Stability
    {
        public const int Minimum = 20;
        public static string LevelName(Quality level) { return level == Quality.Good ? "Buena" : level == Quality.Fair ? "Regular" : "Mala"; }
        public static string LevelColor(Quality level) { return level == Quality.Good ? "#1D7A4F" : level == Quality.Fair ? "#9A5B00" : "#A33A00"; }

        /// <summary>Null si todavía no hay medidas suficientes.</summary>
        public static StabilityResult Analyze(IList<StabilitySample> samples, bool wifi)
        {
            if (samples.Count < Minimum) return null;
            var result = new StabilityResult { Router = ProbeStats.From(samples.Select(s => s.Router).ToList()), Internet = ProbeStats.From(samples.Select(s => s.Internet).ToList()) };
            var internet = result.Level = result.Internet.Level(false);
            var router = result.Router.Level(true);
            // Lo que se pierde fuera de casa: internet falla mientras el router responde.
            var outside = ProbeStats.From(samples.Select(s => s.Internet < 0 && s.Router >= 0 ? -1 : 0).ToList());
            string mine = wifi ? "tu wifi" : "tu cable o tu router", again = " Para confirmarlo, repite la medición sin descargas ni vídeos en marcha.";
            string advice = wifi ? "Acércate al router y repite la medición. Si mejora, el problema es la cobertura. El analizador wifi te dice si conviene cambiar de canal."
                : "Prueba otro cable u otra toma del router, y reinícialo.";

            if (internet == Quality.Good)
            {
                result.Title = "Conexión estable";
                result.Text = result.Router.Silent ? "Internet responde bien. Tu router no contesta a la medición, y eso es normal en algunos modelos."
                    : router != Quality.Good ? "Internet responde bien. Tu router contesta tarde a la medición, pero no afecta a la conexión." : "Tu router e internet responden bien.";
            }
            else if (result.Internet.Silent && result.Router.Silent) { result.Title = "Sin conexión"; result.Text = "No han respondido ni el router ni internet. Reinicia el router y revisa " + (wifi ? "el wifi." : "el cable."); }
            else if (result.Router.Silent) { result.Title = "No se sabe dónde falla"; result.Text = "Internet falla, pero tu router no contesta a la medición y no se puede comparar." + again; }
            else if (router == Quality.Good)
            {
                result.Title = internet == Quality.Bad ? "Falla tu operador" : "Tu operador va justo";
                result.Text = "La conexión hasta tu router va bien y el problema está después. Reinicia el router y, si sigue igual, llama a tu operador con estos datos." + again;
            }
            else if (outside.LostPercent > 3 || outside.Cuts > 0)
            {
                result.Title = (wifi ? "Fallan tu wifi" : "Fallan tu cable o tu router") + " y tu operador";
                result.Text = "Hay problemas hasta el router y también después. Arregla primero lo de casa. " + advice + again;
            }
            else
            {
                result.Title = internet == Quality.Bad ? "Falla " + mine : char.ToUpper(mine[0]) + mine.Substring(1) + (wifi ? " va justo" : " van justos");
                result.Text = "El problema empieza antes de salir a internet. " + advice + again;
            }
            return result;
        }

        // ---------- Medida ----------

        static readonly IPAddress[] Outside = { IPAddress.Parse("1.1.1.1"), IPAddress.Parse("9.9.9.9") };
        const int Wait = 1000;

        static async Task<int> PingAsync(IPAddress address)
        {
            try
            {
                using (var ping = new Ping())
                {
                    var reply = await ping.SendPingAsync(address, Wait).ConfigureAwait(false);
                    return reply.Status == IPStatus.Success && reply.RoundtripTime <= Wait ? (int)reply.RoundtripTime : -1;
                }
            }
            catch (PingException) { return -1; }
        }

        /// <summary>Un intento que falla cuando ya no se espera no debe contar como error sin tratar.</summary>
        static void IgnoreFailure(Task task) { task.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted); }

        static async Task<int> ConnectAsync(IPAddress address)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            using (var client = new TcpClient())
                try
                {
                    var attempt = client.ConnectAsync(address, 443);
                    IgnoreFailure(attempt);
                    if (await Task.WhenAny(attempt, Task.Delay(Wait)).ConfigureAwait(false) != attempt) return -1;
                    await attempt.ConfigureAwait(false);
                    return (int)watch.ElapsedMilliseconds;
                }
                catch (SocketException) { return -1; }
                catch (ObjectDisposedException) { return -1; }
        }

        /// <summary>Mide una vez por segundo y avisa de cada medida. Se detiene con token, sin excepción.</summary>
        public static async Task RunAsync(IPAddress router, int seconds, CancellationToken token, Action<StabilitySample> report)
        {
            if (Environment.GetEnvironmentVariable("NETTO_RED_EJEMPLO") == "1")
            {
                for (int i = 0; i < seconds && !token.IsCancellationRequested; i++)
                {
                    report(new StabilitySample { Router = 3 + i % 4, Internet = i % 60 > 52 ? -1 : 18 + i * 7 % 11 });
                    await Task.Delay(15).ConfigureAwait(false);
                }
                return;
            }
            bool blocked = false;
            var first = await Task.WhenAll(Outside.Select(PingAsync)).ConfigureAwait(false);
            if (first.All(t => t < 0)) blocked = await ConnectAsync(Outside[0]).ConfigureAwait(false) >= 0; // redes que descartan los ping
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < seconds && !token.IsCancellationRequested; i++)
            {
                var near = router == null ? Task.FromResult(-1) : PingAsync(router);
                var far = blocked ? new[] { ConnectAsync(Outside[0]) } : Outside.Select(PingAsync).ToArray();
                await Task.WhenAll(far.Concat(new[] { near })).ConfigureAwait(false);
                report(new StabilitySample { Router = near.Result, Internet = far.Select(t => t.Result).Where(t => t >= 0).DefaultIfEmpty(-1).First() });
                // Si se ha ido la hora, por ejemplo al suspender el equipo, no se recuperan las medidas de golpe.
                long pause = (i + 1) * 1000L - watch.ElapsedMilliseconds;
                if (pause < -2000) { watch.Restart(); seconds -= i + 1; i = -1; pause = 0; }
                if (pause > 0) try { await Task.Delay((int)pause, token).ConfigureAwait(false); } catch (OperationCanceledException) { }
            }
        }
    }
}
