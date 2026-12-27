// Historial, aplicaciones preinstaladas, tareas y servicios de inicio, y prueba de red.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace Netto
{
    // ---------- Historial ----------

    public class HistoryEntry
    {
        public string Date { get; set; }
        public string Section { get; set; }
        public string Text { get; set; }
    }

    /// <summary>Anota lo que Netto cambia. No guarda nombres de archivos personales ni sale del equipo.</summary>
    public static class History
    {
        const long MaxSize = 512 * 1024;
        static readonly object Lock = new object();
        public static string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"Netto\historial.txt");

        /// <summary>Nunca interrumpe la tarea que se anota: si no se puede escribir, se pierde la nota.</summary>
        public static void Add(string section, string text)
        {
            lock (Lock)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxSize)
                    {
                        var lines = File.ReadAllLines(FilePath, Encoding.UTF8);
                        File.WriteAllLines(FilePath, lines.Skip(lines.Length / 2), Encoding.UTF8);
                    }
                    File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "\t" + Clean(section) + "\t" + Clean(text) + "\r\n", Encoding.UTF8);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        static string Clean(string text) { return Regex.Replace(text ?? "", @"\s+", " ").Trim(); }

        /// <summary>De lo más reciente a lo más antiguo.</summary>
        public static List<HistoryEntry> Read()
        {
            lock (Lock)
            {
                if (!File.Exists(FilePath)) return new List<HistoryEntry>();
                return File.ReadAllLines(FilePath, Encoding.UTF8).Select(l => l.Split('\t')).Where(p => p.Length == 3)
                    .Select(p => new HistoryEntry { Date = p[0], Section = p[1], Text = p[2] }).Reverse().ToList();
            }
        }

        public static void Clear() { lock (Lock) File.Delete(FilePath); }
    }

    // ---------- Aplicaciones preinstaladas ----------

    public class StoreApp
    {
        public string Family;
        public string Name { get; set; }
        public string Detail { get; set; }
        public bool Dispensable;
        public string StoreAddress { get { return "ms-windows-store://pdp/?PFN=" + Family; } }
    }

    /// <summary>
    /// Solo se ofrecen las de esta lista: en Microsoft Store también hay piezas de Windows, códecs y controladores.
    /// Quitarlas afecta al usuario actual y se pueden volver a instalar desde la tienda.
    /// </summary>
    public static class StoreApps
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int GetPackagesByPackageFamily(string family, ref uint count, IntPtr[] names, ref uint length, char[] buffer);

        const string ByMicrosoft = "_8wekyb3d8bbwe";
        static readonly Regex ValidFullName = new Regex(@"^[A-Za-z0-9.\-]+_[0-9.]+_[a-z0-9]+_[A-Za-z0-9.\-]*_[a-z0-9]{13}\z");

        // Familia del paquete, nombre conocido, qué es y "sí" si casi nadie la echa de menos: promociones y aplicaciones retiradas.
        static readonly string[,] Known =
        {
            { "Clipchamp.Clipchamp_yxz26nhyzhsrt", "Clipchamp", "Editor de vídeo.", "" },
            { "Microsoft.BingNews" + ByMicrosoft, "Noticias", "Titulares de MSN, con anuncios.", "sí" },
            { "Microsoft.BingWeather" + ByMicrosoft, "El Tiempo", "Previsión del tiempo, con anuncios.", "" },
            { "Microsoft.BingSearch" + ByMicrosoft, "Búsqueda de Bing", "Añade los resultados de Bing a la búsqueda de Windows.", "sí" },
            { "Microsoft.Copilot" + ByMicrosoft, "Copilot", "Asistente de inteligencia artificial.", "" },
            { "Microsoft.GamingApp" + ByMicrosoft, "Xbox", "Tienda de juegos y Game Pass. Déjala si juegas con Game Pass.", "" },
            { "Microsoft.XboxApp" + ByMicrosoft, "Compañero de la consola Xbox", "Sustituida por la aplicación Xbox.", "sí" },
            { "Microsoft.XboxGamingOverlay" + ByMicrosoft, "Xbox Game Bar", "Grabación y panel en los juegos. Sin ella, algunos juegos pueden mostrar un aviso al abrirse.", "" },
            { "Microsoft.GetHelp" + ByMicrosoft, "Obtener ayuda", "Asistencia de Microsoft. La usan algunos solucionadores de problemas de Windows 11.", "" },
            { "Microsoft.Getstarted" + ByMicrosoft, "Sugerencias de Windows", "Trucos y novedades.", "sí" },
            { "Microsoft.Microsoft3DViewer" + ByMicrosoft, "Visor 3D", "Microsoft ya no la ofrece en la tienda: no podrás volver a instalarla.", "" },
            { "Microsoft.MSPaint" + ByMicrosoft, "Paint 3D", "Microsoft ya no la ofrece en la tienda: no podrás volver a instalarla.", "" },
            { "Microsoft.MicrosoftJournal" + ByMicrosoft, "Microsoft Journal", "Notas a mano. Se borran las que solo estén en este equipo.", "" },
            { "Microsoft.MicrosoftOfficeHub" + ByMicrosoft, "Microsoft 365 Copilot", "Acceso a Office y Copilot. No quita Word ni Excel.", "sí" },
            { "Microsoft.MicrosoftSolitaireCollection" + ByMicrosoft, "Solitario", "Juegos de cartas, con anuncios.", "sí" },
            { "Microsoft.MicrosoftStickyNotes" + ByMicrosoft, "Notas rápidas", "Se borran las notas que no estén sincronizadas con tu cuenta.", "" },
            { "Microsoft.MixedReality.Portal" + ByMicrosoft, "Portal de realidad mixta", "Para visores que Windows ya no admite.", "sí" },
            { "Microsoft.MixedRealityLink" + ByMicrosoft, "Mixed Reality Link", "Solo sirve con un visor de realidad mixta.", "sí" },
            { "Microsoft.Office.OneNote" + ByMicrosoft, "OneNote para Windows 10", "Versión antigua, ya sin soporte. Comprueba antes que tus notas están sincronizadas.", "" },
            { "Microsoft.OutlookForWindows" + ByMicrosoft, "Outlook (nuevo)", "Correo y calendario. Con cuentas gratuitas muestra anuncios.", "" },
            { "Microsoft.People" + ByMicrosoft, "Contactos", "Agenda antigua, ya sin uso.", "sí" },
            { "Microsoft.PowerAutomateDesktop" + ByMicrosoft, "Power Automate", "Automatiza tareas repetitivas.", "" },
            { "Microsoft.SkypeApp_kzf8qxf38zg5c", "Skype", "El servicio cerró en 2025.", "sí" },
            { "Microsoft.Todos" + ByMicrosoft, "Microsoft To Do", "Lista de tareas.", "" },
            { "Microsoft.Whiteboard" + ByMicrosoft, "Microsoft Whiteboard", "Pizarra compartida.", "" },
            { "Microsoft.WindowsFeedbackHub" + ByMicrosoft, "Centro de opiniones", "Para enviar sugerencias a Microsoft.", "sí" },
            { "Microsoft.WindowsMaps" + ByMicrosoft, "Mapas", "Microsoft la ha retirado.", "sí" },
            { "microsoft.windowscommunicationsapps" + ByMicrosoft, "Correo y Calendario", "Sustituida por Outlook. Ya no envía ni recibe correo.", "" },
            { "Microsoft.YourPhone" + ByMicrosoft, "Enlace Móvil", "Conecta tu teléfono con el PC.", "" },
            { "Microsoft.ZuneMusic" + ByMicrosoft, "Reproductor multimedia", "Música y vídeo. Comprueba que tienes otro reproductor.", "" },
            { "Microsoft.ZuneVideo" + ByMicrosoft, "Películas y TV", "Vídeos y películas compradas a Microsoft.", "" },
            { "MicrosoftCorporationII.MicrosoftFamily" + ByMicrosoft, "Microsoft Family", "Control parental. No la quites si lo usas.", "" },
            { "MicrosoftCorporationII.QuickAssist" + ByMicrosoft, "Asistencia rápida", "Para que alguien te ayude a distancia.", "" },
            { "7EE7776C.LinkedInforWindows_w1wdnht996qgy", "LinkedIn", "Red social profesional.", "" },
            { "SpotifyAB.SpotifyMusic_zpdnekdrzrea0", "Spotify", "Música.", "" },
            { "Disney.37853FC22B2CE_6rarf9sa4v8jt", "Disney+", "Series y películas.", "" },
            { "AmazonVideo.PrimeVideo_pwbj9vvecjh7j", "Prime Video", "Series y películas.", "" },
            { "4DF9E0F8.Netflix_mcm4njqhnhss8", "Netflix", "Series y películas.", "" },
            { "BytedancePte.Ltd.TikTok_6yccndn6064se", "TikTok", "Red social.", "" },
            { "FACEBOOK.FACEBOOK_8xx8rvfyw5nnt", "Facebook", "Red social.", "" },
            { "Facebook.InstagramBeta_8xx8rvfyw5nnt", "Instagram", "Red social.", "" },
            { "king.com.CandyCrushSaga_kgqvnymyfvs32", "Candy Crush Saga", "Juego promocionado.", "sí" },
            { "king.com.CandyCrushSodaSaga_kgqvnymyfvs32", "Candy Crush Soda Saga", "Juego promocionado.", "sí" },
            { "MSTeams" + ByMicrosoft, "Microsoft Teams", "Reuniones y chat. No la quites si la usas para el trabajo.", "" },
            { "MicrosoftTeams" + ByMicrosoft, "Microsoft Teams (personal)", "Versión antigua para uso personal.", "sí" },
            { "Microsoft.549981C3F5F10" + ByMicrosoft, "Cortana", "Microsoft la ha retirado.", "sí" },
            { "Microsoft.Windows.DevHome" + ByMicrosoft, "Dev Home", "Panel para programadores, retirado por Microsoft.", "sí" },
            { "Microsoft.StartExperiencesApp" + ByMicrosoft, "Contenido de Widgets", "Noticias y anuncios del panel de widgets.", "sí" },
            { "Microsoft.M365Companions" + ByMicrosoft, "Complementos de Microsoft 365", "Accesos a contactos, archivos y calendario en la barra de tareas.", "" },
            { "Microsoft.BingFinance" + ByMicrosoft, "Finanzas", "Bolsa y noticias, con anuncios.", "sí" },
            { "Microsoft.BingSports" + ByMicrosoft, "Deportes", "Resultados y noticias, con anuncios.", "sí" },
            { "Microsoft.Print3D" + ByMicrosoft, "Print 3D", "Impresión en 3D, retirada por Microsoft.", "sí" },
            { "Microsoft.OneConnect" + ByMicrosoft, "Planes móviles", "Para contratar datos móviles en portátiles con SIM.", "sí" },
            { "Microsoft.Messaging" + ByMicrosoft, "Mensajes", "Aplicación antigua, ya sin uso.", "sí" },
            { "5319275A.WhatsAppDesktop_cv1g1gvanyjgm", "WhatsApp", "Mensajería.", "" },
            { "5A894077.McAfeeSecurity_wafk5atnkzcwy", "McAfee", "Publicidad del antivirus. Si lo usas, quítalo antes desde Programas.", "" },
            { "king.com.BubbleWitch3Saga_kgqvnymyfvs32", "Bubble Witch 3 Saga", "Juego promocionado.", "sí" }
        };

        /// <summary>Nombres completos de una familia instalada para el usuario actual.</summary>
        public static List<string> Packages(string family)
        {
            uint count = 0, length = 0;
            var found = new List<string>();
            int code = GetPackagesByPackageFamily(family, ref count, null, ref length, null);
            if (code != 122 || count == 0) return found; // ERROR_INSUFFICIENT_BUFFER: hay datos que leer
            var names = new IntPtr[count];
            var buffer = new char[length];
            // Los punteros apuntan dentro del búfer: se lee el texto separado por nulos.
            var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try { if (GetPackagesByPackageFamily(family, ref count, names, ref length, buffer) != 0) return found; }
            finally { handle.Free(); }
            found.AddRange(new string(buffer).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries).Where(IsValid));
            return found;
        }

        static IEnumerable<StoreApp> All()
        {
            for (int i = 0; i < Known.GetLength(0); i++)
                yield return new StoreApp { Family = Known[i, 0], Name = Known[i, 1], Detail = Known[i, 2], Dispensable = Known[i, 3] == "sí" };
        }

        /// <summary>Las de la lista que tiene el usuario actual.</summary>
        public static List<StoreApp> Installed()
        {
            try { return All().Where(a => Packages(a.Family).Count > 0).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList(); }
            catch (EntryPointNotFoundException) { return new List<StoreApp>(); }
        }

        public static string RemovedPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Netto\quitadas.txt");

        /// <summary>Las que ha quitado Netto y siguen sin estar.</summary>
        public static List<StoreApp> Removed()
        {
            try
            {
                if (!File.Exists(RemovedPath)) return new List<StoreApp>();
                var families = File.ReadAllLines(RemovedPath);
                return All().Where(a => families.Contains(a.Family) && Packages(a.Family).Count == 0).ToList();
            }
            catch (IOException) { return new List<StoreApp>(); }
            catch (UnauthorizedAccessException) { return new List<StoreApp>(); }
        }

        /// <summary>Anota la que se ha quitado, para poder ofrecerla de nuevo. Si no se puede, se pierde solo la nota.</summary>
        public static void NoteRemoved(string family)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(RemovedPath));
                if (!File.Exists(RemovedPath) || !File.ReadAllLines(RemovedPath).Contains(family)) File.AppendAllText(RemovedPath, family + "\r\n");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static bool IsValid(string fullName) { return fullName != null && ValidFullName.IsMatch(fullName); }

        public static List<InstalledProgram> List()
        {
            var apps = new List<InstalledProgram>();
            try
            {
                for (int i = 0; i < Known.GetLength(0); i++)
                    if (Packages(Known[i, 0]).Count > 0)
                        apps.Add(new InstalledProgram { Name = Known[i, 1], Publisher = "Preinstalada o de Microsoft Store", Family = Known[i, 0],
                            Version = Packages(Known[i, 0])[0].Split('_')[1] });
            }
            catch (EntryPointNotFoundException) { }
            return apps;
        }

        public static string RemoveArguments(string fullName)
        {
            if (!IsValid(fullName)) throw new ArgumentException("Paquete no válido.");
            return "-NoProfile -NonInteractive -Command \"Remove-AppxPackage -Package '" + fullName + "' -ErrorAction Stop\"";
        }

        /// <summary>Quita la aplicación para el usuario actual y comprueba que ya no está.</summary>
        public static bool Remove(string family)
        {
            string powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), output;
            foreach (string package in Packages(family)) Command.Run(powershell, RemoveArguments(package), null, CancellationToken.None, out output);
            bool gone = Packages(family).Count == 0;
            if (gone) NoteRemoved(family);
            return gone;
        }
    }

    // ---------- Inicio: tareas y servicios ----------

    public static class StartupExtras
    {
        const string Services = @"SYSTEM\CurrentControlSet\Services";
        /// <summary>Marca que deja Netto en un servicio que ha pasado a manual, para poder devolverlo a su estado.</summary>
        const string Mark = "NettoInicioOriginal";

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr OpenSCManagerW(string machine, string database, uint access);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr OpenServiceW(IntPtr manager, string name, uint access);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool ChangeServiceConfigW(IntPtr service, uint type, uint start, uint error, string path, string group, IntPtr tag, string dependencies,
            string account, string password, string display);
        [DllImport("advapi32.dll")]
        static extern bool CloseServiceHandle(IntPtr handle);

        static dynamic Scheduler()
        {
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            service.Connect();
            return service;
        }

        /// <summary>Tareas que se ejecutan al arrancar o al iniciar sesión. Las de Windows (\Microsoft) no se muestran.</summary>
        public static List<StartupItem> Tasks()
        {
            var items = new List<StartupItem>();
            AddTasks(items, Scheduler().GetFolder("\\"));
            return items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        static void AddTasks(List<StartupItem> items, dynamic folder)
        {
            foreach (dynamic task in folder.GetTasks(1)) // 1: también las ocultas
            {
                try
                {
                    bool starts = false;
                    foreach (dynamic trigger in task.Definition.Triggers) starts |= (int)trigger.Type == 8 || (int)trigger.Type == 9;
                    if (!starts) continue;
                    string path = (string)task.Path, command = "";
                    foreach (dynamic action in task.Definition.Actions) if ((int)action.Type == 0 && command.Length == 0) command = (string)action.Path;
                    items.Add(new StartupItem { Group = "Tareas programadas", Name = TaskName((string)task.Name), Command = command, Enabled = (bool)task.Enabled,
                        Scope = "Al iniciar", Change = on => SetTask(path, on) });
                }
                catch (COMException) { }
                catch (UnauthorizedAccessException) { }
                catch (FileNotFoundException) { }
            }
            foreach (dynamic child in folder.GetFolders(0))
                if (!((string)child.Path).Equals(@"\Microsoft", StringComparison.OrdinalIgnoreCase)) AddTasks(items, child);
        }

        /// <summary>Quita el identificador de usuario o de instalación que algunos programas añaden al nombre.</summary>
        public static string TaskName(string name)
        {
            string clean = Regex.Replace(name, @"[-_ ]?(S-1(-\d+)+|\{[0-9A-Fa-f\-]{36}\})", "").Trim();
            return clean.Length > 0 ? clean : name;
        }

        static void SetTask(string path, bool on)
        {
            dynamic task = Scheduler().GetFolder("\\").GetTask(path);
            task.Enabled = on;
            if ((bool)task.Enabled != on) throw new InvalidOperationException("Windows no ha aceptado el cambio.");
        }

        /// <summary>Servicios de otros fabricantes que arrancan solos, y los que Netto ha pasado a manual.</summary>
        public static List<StartupItem> ServiceList()
        {
            var items = new List<StartupItem>();
            using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var all = root.OpenSubKey(Services))
                foreach (string name in all.GetSubKeyNames())
                {
                    try
                    {
                        using (var key = all.OpenSubKey(name))
                        {
                            object type = key.GetValue("Type"), start = key.GetValue("Start");
                            if (!(type is int) || ((int)type & 0x30) == 0 || !(start is int)) continue;
                            bool automatic = (int)start == 2;
                            if (!automatic && key.GetValue(Mark) == null) continue;
                            string exe = ServiceExe(Convert.ToString(key.GetValue("ImagePath")));
                            if (exe == null || !File.Exists(exe)) continue;
                            string company = (FileVersionInfo.GetVersionInfo(exe).CompanyName ?? "").Trim();
                            if (company.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            string service = name;
                            items.Add(new StartupItem { Group = "Servicios de otros fabricantes", Name = DisplayName(name), Command = exe, Enabled = automatic, AllUsers = true,
                                Scope = company.Length > 0 ? company : "Fabricante desconocido", IsService = true, Change = on => SetService(service, on) });
                        }
                    }
                    catch (System.Security.SecurityException) { }
                    catch (IOException) { }
                }
            return items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        static string DisplayName(string name)
        {
            try { using (var s = new System.ServiceProcess.ServiceController(name)) return s.DisplayName; }
            catch (InvalidOperationException) { return name; }
        }

        public static string ServiceExe(string image)
        {
            string path = Environment.ExpandEnvironmentVariables(image).Trim();
            if (path.StartsWith(@"\??\")) path = path.Substring(4);
            var quoted = Regex.Match(path, "^\"([^\"]+)\"");
            if (quoted.Success) return quoted.Groups[1].Value;
            var plain = Regex.Match(path, @"^(.+?\.exe)(\s|$)", RegexOptions.IgnoreCase);
            return plain.Success ? plain.Groups[1].Value : null;
        }

        /// <summary>Pasa a manual, no a deshabilitado: el programa aún puede arrancarlo si lo necesita. No lo detiene ahora.</summary>
        static void SetService(string name, bool on)
        {
            using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = root.OpenSubKey(Services + "\\" + name, true))
            {
                if (key == null) throw new InvalidOperationException("El servicio ya no existe.");
                if (!on) key.SetValue(Mark, 2, RegistryValueKind.DWord); // antes del cambio: si algo falla, seguirá en la lista
                try { Configure(name, on ? 2u : 3u); }
                catch { if (!on) key.DeleteValue(Mark, false); throw; }
                if (on) key.DeleteValue(Mark, false);
            }
        }

        static void Configure(string name, uint start)
        {
            const uint noChange = 0xFFFFFFFF;
            IntPtr manager = OpenSCManagerW(null, null, 1); // SC_MANAGER_CONNECT
            if (manager == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
            try
            {
                IntPtr service = OpenServiceW(manager, name, 2); // SERVICE_CHANGE_CONFIG
                if (service == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
                try
                {
                    if (!ChangeServiceConfigW(service, noChange, start, noChange, null, null, IntPtr.Zero, null, null, null, null))
                        throw new System.ComponentModel.Win32Exception();
                }
                finally { CloseServiceHandle(service); }
            }
            finally { CloseServiceHandle(manager); }
        }
    }

    // ---------- Red ----------

    public class NetworkState
    {
        public bool Link, Router, Internet, Dns, Web, Portal;
        /// <summary>Milisegundos de media y porcentaje perdido hasta el router.</summary>
        public int RouterTime, RouterLost;
    }

    /// <summary>Sigue el camino de la conexión: adaptador, router, internet, DNS y web.</summary>
    public static class NetworkTest
    {
        const string Outside = "1.1.1.1", Host = "www.msftconnecttest.com", Expected = "Microsoft Connect Test";

        public static InfoRow Conclusion(NetworkState s)
        {
            var row = new InfoRow { Name = "Conclusión", Warning = true };
            if (!s.Link) { row.Value = "Sin conexión"; row.Detail = "El equipo no está conectado a ninguna red. Revisa el Wi-Fi, el modo avión o el cable."; }
            else if (s.Web && s.Router && (s.RouterLost > 0 || s.RouterTime > 50))
            {
                row.Value = "Conexión inestable"; row.Detail = "Hay internet, pero el router responde tarde o pierde datos. Acércate al router o usa cable.";
            }
            else if (s.Web) { row.Value = "Todo funciona"; row.Warning = false; row.Detail = "Si una web no carga, el problema está en esa web."; }
            else if (s.Portal) { row.Value = "Falta iniciar sesión"; row.Detail = "La red pide aceptar condiciones o identificarse. Abre el navegador y entra en cualquier web."; }
            else if (s.Internet && !s.Dns) { row.Value = "Falla el DNS"; row.Detail = "Hay internet, pero no se traducen los nombres de las webs. Usa Vaciar la caché DNS, en Herramientas, y reinicia el router."; }
            else if (s.Internet || s.Dns) { row.Value = "Web bloqueada"; row.Detail = "Hay internet, pero las webs no cargan. Revisa la VPN, el proxy, el cortafuegos o el antivirus."; }
            else if (s.Router) { row.Value = "Sin internet"; row.Detail = "El router responde, pero no tiene internet. Reinícialo y, si sigue igual, llama a tu operador."; }
            else { row.Value = "No responde el router"; row.Detail = "Reinicia el router y vuelve a conectar el equipo a la red."; }
            return row;
        }

        static InfoRow Step(string name, bool ok, string value, string detail) { return new InfoRow { Name = name, Value = ok ? value : "Falla", Detail = detail, Warning = !ok }; }

        static int[] Ping(IPAddress address, int times)
        {
            var good = new List<int>();
            using (var ping = new Ping())
                for (int i = 0; i < times; i++)
                    try
                    {
                        var reply = ping.Send(address, 1000);
                        if (reply.Status == IPStatus.Success) good.Add((int)reply.RoundtripTime);
                    }
                    catch (PingException) { }
            return new[] { good.Count == 0 ? -1 : (int)good.Average(), 100 - good.Count * 100 / times };
        }

        /// <summary>Hay redes que descartan los ping: entonces se intenta abrir una conexión.</summary>
        static bool Connects(string address, int port)
        {
            using (var client = new TcpClient())
                try
                {
                    var attempt = client.BeginConnect(address, port, null, null);
                    if (!attempt.AsyncWaitHandle.WaitOne(3000)) return false;
                    client.EndConnect(attempt);
                    return true;
                }
                catch (SocketException) { return false; }
        }

        static string Download()
        {
            var request = (HttpWebRequest)WebRequest.Create("http://" + Host + "/connecttest.txt");
            request.Timeout = request.ReadWriteTimeout = 6000;
            request.AllowAutoRedirect = false; // una redirección es la página de acceso de la red
            request.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream()))
            {
                var buffer = new char[200];
                return new string(buffer, 0, reader.ReadBlock(buffer, 0, buffer.Length));
            }
        }

        public static List<InfoRow> Check()
        {
            var state = new NetworkState();
            var rows = new List<InfoRow>();
            var adapter = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(n => new { Adapter = n, Gateway = n.GetIPProperties().GatewayAddresses.Select(g => g.Address)
                    .Where(g => !g.Equals(IPAddress.Any) && !g.Equals(IPAddress.IPv6Any)).OrderBy(g => g.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).FirstOrDefault() })
                .Where(n => n.Gateway != null).OrderBy(n => n.Adapter.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 0 : 1).FirstOrDefault();
            state.Link = adapter != null;
            if (!state.Link)
            {
                rows.Add(Conclusion(state));
                return rows;
            }
            bool wifi = adapter.Adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
            rows.Add(Step("Adaptador", true, wifi ? "Wi-Fi" : "Cable", "Conectado a " + adapter.Adapter.Speed / 1000000 + " Mbps."));

            var router = Ping(adapter.Gateway, 5);
            state.Router = router[0] >= 0;
            state.RouterTime = Math.Max(0, router[0]);
            state.RouterLost = state.Router ? router[1] : 0;
            int routerRow = rows.Count;

            var outside = Ping(IPAddress.Parse(Outside), 3);
            state.Internet = outside[0] >= 0 || Connects(Outside, 443);

            var clock = Stopwatch.StartNew();
            try { state.Dns = System.Net.Dns.GetHostAddresses(Host).Length > 0; }
            catch (SocketException) { }
            long dnsTime = clock.ElapsedMilliseconds;

            try
            {
                string page = Download();
                state.Web = page.Trim() == Expected;
                state.Portal = !state.Web;
            }
            catch (WebException) { }
            catch (IOException) { }

            // Un router puede no contestar a los ping y funcionar bien.
            rows.Insert(routerRow, state.Router ? Step("Router", true, router[0] + " ms", router[1] == 0 ? "Responde siempre." : "Pierde el " + router[1] + " % de las pruebas.")
                : state.Internet || state.Web ? new InfoRow { Name = "Router", Value = "No contesta", Detail = "Es normal en algunas redes: la conexión funciona." }
                : Step("Router", false, "", "No responde."));
            rows.Add(Step("Internet", state.Internet, outside[0] >= 0 ? outside[0] + " ms" : "Conecta", state.Internet ? "Se llega a un servidor de fuera de tu red." : "No se llega fuera de tu red."));
            rows.Add(Step("DNS", state.Dns, dnsTime + " ms", state.Dns ? "Traduce los nombres de las webs." : "No traduce los nombres de las webs."));
            rows.Add(Step("Web", state.Web, "Carga", state.Web ? "La página de prueba de Microsoft carga bien." : state.Portal ? "Ha respondido otra página: la red pide iniciar sesión." : "La página de prueba no carga."));
            rows.Insert(0, Conclusion(state));
            return rows;
        }
    }
}
