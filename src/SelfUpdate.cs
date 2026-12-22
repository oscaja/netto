// Actualización del propio Netto desde las versiones publicadas en GitHub.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace Netto
{
    public class NettoRelease
    {
        public Version Version;
        public string Notes;
        public Uri Exe, Sums;
    }

    public static class SelfUpdate
    {
        public const string Page = "https://github.com/oscaja/netto/releases/latest";
        const string LatestUrl = "https://api.github.com/repos/oscaja/netto/releases/latest";
        const string Downloads = "/oscaja/netto/releases/download/";
        const int MaxSize = 50 << 20;

        /// <summary>Lee la respuesta de GitHub. Devuelve null si no trae una versión con sus dos archivos.</summary>
        public static NettoRelease Parse(string json)
        {
            var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            object tag, body, assets;
            if (data == null || !data.TryGetValue("tag_name", out tag) || !data.TryGetValue("assets", out assets)) return null;
            var number = Regex.Match(tag as string ?? "", @"^v(\d{1,5}\.\d{1,5}\.\d{1,5})\z");
            var files = assets as System.Collections.IEnumerable;
            if (!number.Success || files == null) return null;
            data.TryGetValue("body", out body);
            // Desde el primer apartado son instrucciones de la página de descarga: quien actualiza ya las ha seguido.
            string notes = Regex.Split((body as string ?? "").Replace("\r\n", "\n"), @"^## ", RegexOptions.Multiline)[0].Trim();
            var release = new NettoRelease { Version = new Version(number.Groups[1].Value), Notes = notes };
            foreach (var file in files.OfType<Dictionary<string, object>>())
            {
                object name, url;
                Uri address;
                if (!file.TryGetValue("name", out name) || !file.TryGetValue("browser_download_url", out url)) continue;
                if (!Uri.TryCreate(url as string, UriKind.Absolute, out address) || address.Scheme != "https" || address.Host != "github.com"
                    || !address.AbsolutePath.StartsWith(Downloads, StringComparison.OrdinalIgnoreCase)) continue;
                if ((string)name == "Netto.exe") release.Exe = address;
                if ((string)name == "SHA256SUMS.txt") release.Sums = address;
            }
            return release.Exe == null || release.Sums == null ? null : release;
        }

        /// <summary>Compara mayor, menor y revisión: la versión del programa lleva un cuarto número que no se publica.</summary>
        public static bool IsNewer(Version published, Version current)
        {
            return published > new Version(current.Major, current.Minor, Math.Max(0, current.Build));
        }

        /// <summary>La última versión publicada, o null si todavía no hay ninguna.</summary>
        public static NettoRelease Latest(CancellationToken token)
        {
            try { return Parse(System.Text.Encoding.UTF8.GetString(Get(new Uri(LatestUrl), token, null))); }
            catch (WebException ex)
            {
                var response = ex.Response as HttpWebResponse;
                if (response != null && response.StatusCode == HttpStatusCode.NotFound) return null;
                throw;
            }
        }

        static byte[] Get(Uri url, CancellationToken token, Action<double> progress)
        {
            if (ServicePointManager.SecurityProtocol != 0) ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "Netto"; // GitHub rechaza las peticiones que no se identifican
            request.Timeout = request.ReadWriteTimeout = 15000;
            using (token.Register(request.Abort))
            {
                try
                {
                    using (var response = request.GetResponse())
                    using (var stream = response.GetResponseStream())
                    using (var memory = new MemoryStream())
                    {
                        if (response.ResponseUri.Scheme != "https") throw new IOException("La descarga no es segura.");
                        var buffer = new byte[65536];
                        int read;
                        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            memory.Write(buffer, 0, read);
                            if (memory.Length > MaxSize) throw new IOException("La descarga es demasiado grande.");
                            if (progress != null && response.ContentLength > 0) progress((double)memory.Length / response.ContentLength);
                        }
                        if (response.ContentLength > 0 && memory.Length != response.ContentLength) throw new IOException("La descarga se ha cortado.");
                        token.ThrowIfCancellationRequested();
                        return memory.ToArray();
                    }
                }
                catch (WebException) { token.ThrowIfCancellationRequested(); throw; }
                catch (IOException) { token.ThrowIfCancellationRequested(); throw; }
            }
        }

        /// <summary>Comprueba que el archivo descargado es el que se publicó, según SHA256SUMS.txt.</summary>
        public static bool Matches(byte[] exe, string sums)
        {
            var line = Regex.Match(sums, @"^([0-9a-fA-F]{64})\s+\*?Netto\.exe\s*$", RegexOptions.Multiline);
            if (!line.Success) return false;
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(exe)).Replace("-", "").Equals(line.Groups[1].Value, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Descarga y comprueba la versión nueva y la deja en lugar de target. No cambia nada si algo no cuadra.</summary>
        public static void Install(NettoRelease release, string target, CancellationToken token, Action<double> progress)
        {
            string sums = System.Text.Encoding.ASCII.GetString(Get(release.Sums, token, null));
            byte[] exe = Get(release.Exe, token, progress);
            if (!Matches(exe, sums)) throw new InvalidDataException("El archivo descargado no coincide con el publicado.");
            string fresh = target + ".nueva";
            try
            {
                File.WriteAllBytes(fresh, exe);
                // Una versión mal numerada haría que Netto se actualizara sin fin.
                var name = AssemblyName.GetAssemblyName(fresh);
                if (name.Name != "Netto" || name.Version.ToString(3) != release.Version.ToString(3))
                    throw new InvalidDataException("El archivo descargado no es la versión " + release.Version + ".");
                Replace(target, fresh);
            }
            finally { TryDelete(fresh); }
        }

        /// <summary>Windows no deja borrar un programa abierto, pero sí cambiarle el nombre.</summary>
        public static void Replace(string target, string fresh)
        {
            string old = OldFile(target);
            File.Delete(old);
            File.Move(target, old);
            try { File.Move(fresh, target); }
            catch (Exception) { File.Move(old, target); throw; }
        }

        static string OldFile(string target) { return target + ".anterior"; }

        /// <summary>Borra la versión anterior, que puede tardar unos segundos en cerrarse del todo.</summary>
        public static void RemoveOld(string target)
        {
            for (int i = 0; i < 20 && File.Exists(OldFile(target)) && !TryDelete(OldFile(target)); i++) Thread.Sleep(500);
        }

        static bool TryDelete(string file)
        {
            try { File.Delete(file); return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
