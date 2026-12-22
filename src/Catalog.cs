// Lista de lo que Netto sabe limpiar. Para añadir una categoría, este es el único archivo que hay que tocar.
using System;
using System.Collections.Generic;
using System.IO;

namespace Netto
{
    public static class Catalog
    {
        public static List<Category> Create()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

            var list = new List<Category>();

            list.Add(new Category
            {
                Id = "user-temp", Name = "Archivos temporales", SelectedByDefault = true,
                Description = "Restos de programas e instaladores con más de 7 días.",
                Rules = { new CleanRule(Path.Combine(local, "Temp"), 7, true) }
            });
            list.Add(new Category
            {
                Id = "user-errors", Name = "Informes de errores", SelectedByDefault = true,
                Description = "Volcados e informes que dejan los programas al fallar.",
                Rules =
                {
                    new CleanRule(Path.Combine(local, "CrashDumps"), 0, false),
                    new CleanRule(Path.Combine(local, @"Microsoft\Windows\WER\ReportArchive"), 0, true),
                    new CleanRule(Path.Combine(local, @"Microsoft\Windows\WER\ReportQueue"), 0, true)
                }
            });

            AddChromium(list, "edge", "Edge", "msedge", Path.Combine(local, @"Microsoft\Edge\User Data"));
            AddChromium(list, "chrome", "Chrome", "chrome", Path.Combine(local, @"Google\Chrome\User Data"));
            AddChromium(list, "brave", "Brave", "brave", Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data"));

            var firefox = Browser("firefox-cache", "Caché de Firefox", "firefox", CacheNote, true);
            foreach (string profile in SubDirs(Path.Combine(local, @"Mozilla\Firefox\Profiles"), "*"))
                firefox.Rules.Add(new CleanRule(Path.Combine(profile, "cache2"), 0, false));
            list.Add(firefox);

            // El historial de Firefox comparte archivo con los marcadores, así que no se ofrece.
            var firefoxCookies = Browser("firefox-cookies", "Cookies de Firefox", "firefox", CookiesNote, false);
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            foreach (string profile in SubDirs(Path.Combine(roaming, @"Mozilla\Firefox\Profiles"), "*"))
                firefoxCookies.Rules.Add(Only(profile, "cookies.sqlite", "cookies.sqlite-wal", "cookies.sqlite-shm"));
            list.Add(firefoxCookies);

            // Fuera los navegadores que no están instalados.
            list.RemoveAll(c => c.BlockingProcesses.Length > 0 && c.Rules.Count == 0);

            list.Add(new Category
            {
                Id = "shaders", Name = "Caché de gráficos",
                Description = "Se regenera sola. Los juegos pueden ir a tirones la primera vez.",
                Rules =
                {
                    new CleanRule(Path.Combine(local, "D3DSCache"), 7, false),
                    new CleanRule(Path.Combine(local, @"NVIDIA\DXCache"), 7, false)
                }
            });
            list.Add(new Category
            {
                Id = "recycle-bin", Name = "Papelera de reciclaje", IsRecycleBin = true,
                Description = "Se vacía entera, en todas las unidades. Revísala antes."
            });

            list.Add(new Category
            {
                Id = "windows-temp", Name = "Temporales de Windows", NeedsAdmin = true, SelectedByDefault = true,
                Description = "Archivos temporales del sistema con más de 7 días.",
                Rules = { new CleanRule(Path.Combine(windows, "Temp"), 7, true) }
            });
            list.Add(new Category
            {
                Id = "windows-errors", Name = "Informes de errores del sistema", NeedsAdmin = true, SelectedByDefault = true,
                Description = "Informes de fallos guardados para todo el equipo.",
                Rules =
                {
                    new CleanRule(Path.Combine(common, @"Microsoft\Windows\WER\ReportArchive"), 0, true),
                    new CleanRule(Path.Combine(common, @"Microsoft\Windows\WER\ReportQueue"), 0, true)
                }
            });
            list.Add(new Category
            {
                Id = "windows-dumps", Name = "Volcados de pantallazos azules", NeedsAdmin = true,
                Description = "Consérvalos si estás investigando un cuelgue.",
                Rules =
                {
                    new CleanRule(Path.Combine(windows, "Minidump"), 0, false),
                    new CleanRule(Path.Combine(windows, "LiveKernelReports"), 0, false)
                }
            });
            list.Add(new Category
            {
                Id = "windows-update", Name = "Descargas de Windows Update", NeedsAdmin = true,
                ServiceToPause = "wuauserv",
                Description = "Windows volverá a descargar lo que necesite.",
                Rules = { new CleanRule(Path.Combine(windows, @"SoftwareDistribution\Download"), 0, true) }
            });
            return list;
        }

        const string CacheNote = "No toca contraseñas, historial ni sesiones. El navegador tiene que estar cerrado.";
        const string HistoryNote = "Borra las páginas visitadas y la lista de descargas, no los archivos descargados.";
        const string CookiesNote = "Cerrará tu sesión en las páginas web.";

        static Category Browser(string id, string name, string process, string note, bool selected)
        {
            return new Category
            {
                Id = id, Name = name, SelectedByDefault = selected,
                // "Caché de Edge" pertenece a Edge
                AppName = name.Substring(name.LastIndexOf(" de ") + 4), BlockingProcesses = new[] { process }, Description = note
            };
        }

        static CleanRule Only(string root, params string[] files)
        {
            return new CleanRule(root, 0, false) { OnlyFiles = files };
        }

        static void AddChromium(List<Category> list, string id, string browser, string process, string userData)
        {
            var cache = Browser(id + "-cache", "Caché de " + browser, process, CacheNote, true);
            var history = Browser(id + "-history", "Historial de " + browser, process, HistoryNote, false);
            var cookies = Browser(id + "-cookies", "Cookies de " + browser, process, CookiesNote, false);
            var profiles = new List<string>(SubDirs(userData, "Default"));
            profiles.AddRange(SubDirs(userData, "Profile *"));
            foreach (string profile in profiles)
            {
                foreach (string name in new[] { "Cache", "Code Cache", "GPUCache" })
                    cache.Rules.Add(new CleanRule(Path.Combine(profile, name), 0, false));
                history.Rules.Add(Only(profile, "History", "History-journal", "Visited Links", "Top Sites", "Top Sites-journal"));
                cookies.Rules.Add(Only(Path.Combine(profile, "Network"), "Cookies", "Cookies-journal"));
            }
            list.Add(cache);
            list.Add(history);
            list.Add(cookies);
        }

        static string[] SubDirs(string path, string pattern)
        {
            try { return Directory.Exists(path) ? Directory.GetDirectories(path, pattern) : new string[0]; }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
        }
    }
}
