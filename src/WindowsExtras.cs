// Publicidad y extras: qué funciones de Windows se pueden apagar sin afectar a su seguridad. Aquí se añaden más.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Netto
{
    /// <summary>Un valor DWORD del registro. On es null si la función activa es la que no tiene valor, como en las directivas.</summary>
    public class ExtraValue
    {
        public bool Machine;
        public string Path, Name;
        public int Off;
        public int? On;
        /// <summary>Las directivas solo las cambia un administrador, también las del usuario.</summary>
        public bool NeedsAdmin { get { return Machine || Path.StartsWith(@"Software\Policies\", StringComparison.OrdinalIgnoreCase); } }
    }

    public class WindowsExtra
    {
        public string Id, Group, Name, Detail, Warning;
        /// <summary>Se incluye en Apagar la publicidad.</summary>
        public bool Ads;
        /// <summary>Compilaciones de Windows en las que sirve. Last es 0 si no hay límite.</summary>
        public int First, Last;
        /// <summary>Microsoft no la documenta para Windows Home.</summary>
        public bool NotHome;
        public ExtraValue[] Values;

        public bool NeedsAdmin { get { return Values.Any(v => v.NeedsAdmin); } }
        public bool Applies(int build, bool home) { return build >= First && (Last == 0 || build <= Last) && !(home && NotHome); }

        const string Current = @"Software\Microsoft\Windows\CurrentVersion\", Content = Current + "ContentDeliveryManager", Explorer = Current + @"Explorer\Advanced", Policies = @"Software\Policies\Microsoft\";
        const int Windows11 = 22000;

        static ExtraValue[] User(string path, params string[] names) { return names.Select(n => new ExtraValue { Path = path, Name = n, Off = 0, On = 1 }).ToArray(); }
        static ExtraValue[] Policy(bool machine, string path, int off, params string[] names) { return names.Select(n => new ExtraValue { Machine = machine, Path = Policies + path, Name = n, Off = off }).ToArray(); }

        public static List<WindowsExtra> All()
        {
            const string Ads = "Publicidad y sugerencias", News = "Noticias, búsqueda e inteligencia artificial", Privacy = "Privacidad";
            const string Managed = " Edge mostrará que lo administra tu organización: es Netto.";
            return new List<WindowsExtra>
            {
                new WindowsExtra { Id = "inicio", Group = Ads, Ads = true, Name = "Sugerencias en el menú Inicio", Detail = "Aplicaciones promocionadas y consejos.",
                    Values = User(Explorer, "Start_IrisRecommendations").Concat(User(Content, "SystemPaneSuggestionsEnabled", "SubscribedContent-338388Enabled")).ToArray() },
                new WindowsExtra { Id = "promocionadas", Group = Ads, Ads = true, Name = "Aplicaciones que se instalan solas", Detail = "Juegos y aplicaciones de anunciantes que Windows añade por su cuenta.",
                    Values = User(Content, "SilentInstalledAppsEnabled", "PreInstalledAppsEnabled", "OemPreInstalledAppsEnabled") },
                new WindowsExtra { Id = "bloqueo", Group = Ads, Ads = true, Name = "Consejos en la pantalla de bloqueo", Detail = "Textos y curiosidades sobre la imagen. Con Contenido destacado de Windows, Windows puede volver a mostrarlos.",
                    Values = User(Content, "RotatingLockScreenOverlayEnabled", "SubscribedContent-338387Enabled") },
                new WindowsExtra { Id = "consejos", Group = Ads, Ads = true, Name = "Notificaciones con consejos", Detail = "Trucos y sugerencias mientras usas Windows.",
                    Values = User(Content, "SubscribedContent-338389Enabled", "SoftLandingEnabled") },
                new WindowsExtra { Id = "configuracion", Group = Ads, Ads = true, Name = "Contenido sugerido en Configuración", Detail = "Recomendaciones dentro de la aplicación Configuración.",
                    Values = User(Content, "SubscribedContent-338393Enabled", "SubscribedContent-353694Enabled", "SubscribedContent-353696Enabled") },
                new WindowsExtra { Id = "bienvenida", Group = Ads, Ads = true, Name = "Pantallas para «terminar de configurar» el equipo", Detail = "Salen tras algunas actualizaciones y ofrecen servicios de Microsoft.",
                    Values = User(Content, "SubscribedContent-310093Enabled").Concat(User(Current + "UserProfileEngagement", "ScoobeSystemSettingEnabled")).ToArray() },
                new WindowsExtra { Id = "explorador", Group = Ads, Ads = true, Name = "Anuncios en el Explorador de archivos", Detail = "Ofertas de OneDrive. También oculta otros avisos de los servicios de sincronización.",
                    Values = User(Explorer, "ShowSyncProviderNotifications") },
                new WindowsExtra { Id = "anuncios", Group = Ads, Ads = true, Name = "Identificador de publicidad", Detail = "Sin él, las aplicaciones no pueden seguirte para personalizar anuncios.",
                    Values = User(Current + "AdvertisingInfo", "Enabled") },
                new WindowsExtra { Id = "ofertas", Group = Ads, Ads = true, Name = "Ofertas personalizadas", Detail = "Consejos y anuncios basados en tus datos de diagnóstico.",
                    Values = User(Current + "Privacy", "TailoredExperiencesWithDiagnosticDataEnabled") },
                new WindowsExtra { Id = "edge", Group = Ads, Ads = true, Name = "Promociones en Microsoft Edge", Detail = "Recomendaciones, cupones y comparador de precios. Reinicia Edge para notarlo." + Managed,
                    Values = Policy(true, "Edge", 0, "ShowRecommendationsEnabled", "SpotlightExperiencesAndRecommendationsEnabled", "EdgeShoppingAssistantEnabled") },
                new WindowsExtra { Id = "cuenta", Group = Ads, First = Windows11, Name = "Avisos de la cuenta de Microsoft en Inicio", Detail = "Muchos ofrecen servicios de pago, pero alguno avisa de problemas con tu cuenta.",
                    Values = User(Explorer, "Start_AccountNotifications") },

                new WindowsExtra { Id = "bing", Group = News, Name = "Resultados de internet al buscar en Inicio", Detail = "La búsqueda se queda en tus aplicaciones, archivos y ajustes. Reinicia para notarlo.",
                    Values = Policy(false, @"Windows\Explorer", 1, "DisableSearchBoxSuggestions") },
                new WindowsExtra { Id = "destacados", Group = News, Name = "Contenido destacado en la búsqueda", Detail = "Dibujos, efemérides y noticias en el cuadro de búsqueda. Reinicia para notarlo.",
                    Values = Policy(true, @"Windows\Windows Search", 0, "EnableDynamicContentInWSB") },
                new WindowsExtra { Id = "widgets", Group = News, First = Windows11, Name = "Widgets", Detail = "El panel de noticias y el tiempo de la barra de tareas. Reinicia para notarlo.",
                    Values = Policy(true, "Dsh", 0, "AllowNewsAndInterests") },
                new WindowsExtra { Id = "noticias", Group = News, Last = Windows11 - 1, NotHome = true, Name = "Noticias e intereses", Detail = "El panel de noticias y el tiempo de la barra de tareas. Reinicia para notarlo.",
                    Values = Policy(true, @"Windows\Windows Feeds", 0, "EnableFeeds") },
                new WindowsExtra { Id = "edge-noticias", Group = News, Name = "Noticias en la pestaña nueva de Edge", Detail = "Puede no tener efecto si has iniciado sesión en Edge con una cuenta de Microsoft." + Managed,
                    Values = Policy(true, "Edge", 0, "NewTabPageContentEnabled") },
                new WindowsExtra { Id = "recall", Group = News, First = 26100, NotHome = true, Name = "Recuerdos (Recall)", Detail = "Guarda capturas de lo que haces. Solo existe en los equipos Copilot+.",
                    Warning = "Al apagar Recuerdos, Windows borra las capturas que ya haya guardado, y no se pueden recuperar.",
                    Values = Policy(true, @"Windows\WindowsAI", 1, "DisableAIDataAnalysis") },

                new WindowsExtra { Id = "diagnostico", Group = Privacy, Name = "Datos de diagnóstico opcionales", Detail = "Windows enviará solo los obligatorios. Si participas en Windows Insider, los necesitas. Configuración mostrará que lo administra tu organización: es Netto.",
                    Values = Policy(true, @"Windows\DataCollection", 1, "AllowTelemetry") },
                new WindowsExtra { Id = "opiniones", Group = Privacy, Name = "Peticiones de opinión", Detail = "Preguntas de Windows sobre qué te parece.",
                    Values = Policy(true, @"Windows\DataCollection", 1, "DoNotShowFeedbackNotifications") },
                new WindowsExtra { Id = "seguimiento", Group = Privacy, Name = "Registro de las aplicaciones que abres", Detail = "Inicio lo usa para enseñar las más usadas, que dejarán de salir.",
                    Values = User(Explorer, "Start_TrackProgs") }
            };
        }

        /// <summary>Las que sirven en este equipo.</summary>
        public static List<WindowsExtra> List()
        {
            int build;
            string edition;
            using (var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                int.TryParse(Convert.ToString(key == null ? null : key.GetValue("CurrentBuild")), out build);
                edition = Convert.ToString(key == null ? null : key.GetValue("EditionID"));
            }
            return All().Where(e => e.Applies(build, edition.StartsWith("Core", StringComparison.OrdinalIgnoreCase))).ToList();
        }

        /// <summary>El registro del usuario indicado, o el del actual si es null. El administrador puede ser otra cuenta.</summary>
        static RegistryKey Root(ExtraValue value, string user)
        {
            return value.Machine ? RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
                : user == null ? RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64)
                : RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64).OpenSubKey(user, true);
        }

        /// <summary>Está activa si algún valor no es el de apagado.</summary>
        public bool Read()
        {
            return Values.Any(v =>
            {
                using (var root = Root(v, null))
                using (var key = root.OpenSubKey(v.Path))
                {
                    object now = key == null ? null : key.GetValue(v.Name);
                    return !(now is int) || (int)now != v.Off;
                }
            });
        }

        public void Write(bool on, string user)
        {
            foreach (var v in Values)
                using (var root = Root(v, user))
                {
                    if (root == null) throw new IOException("No se encuentra el registro del usuario.");
                    if (on && v.On == null)
                    {
                        using (var key = root.OpenSubKey(v.Path, true)) if (key != null) key.DeleteValue(v.Name, false);
                        continue;
                    }
                    using (var key = root.CreateSubKey(v.Path)) key.SetValue(v.Name, on ? v.On.Value : v.Off, RegistryValueKind.DWord);
                }
        }

        // ---------- Con permiso de administrador ----------

        public const string Switch = "--extras";

        public static string Arguments(IEnumerable<WindowsExtra> extras, bool on, string user)
        {
            return Switch + " " + user + " " + (on ? "1" : "0") + " " + string.Join(" ", extras.Select(e => e.Id));
        }

        /// <summary>Las que nombran los argumentos. Solo admite los identificadores de esta lista; si algo no cuadra, null.</summary>
        public static List<WindowsExtra> Parse(string[] args, out bool on, out string user)
        {
            on = false;
            user = null;
            if (args.Length < 4 || args[0] != Switch || !Regex.IsMatch(args[1], @"^S-1-[0-9-]{3,180}\z") || args[2] != "0" && args[2] != "1") return null;
            var all = All();
            var chosen = args.Skip(3).Select(id => all.FirstOrDefault(e => e.Id == id)).ToList();
            if (chosen.Contains(null)) return null;
            user = args[1];
            on = args[2] == "1";
            return chosen;
        }

        /// <summary>Lo que hace la copia de Netto abierta como administrador: cambia los ajustes y se cierra.</summary>
        public static int RunElevated(string[] args)
        {
            bool on;
            string user;
            var chosen = Parse(args, out on, out user);
            if (chosen == null) return 2;
            try { foreach (var extra in chosen) extra.Write(on, user); return 0; }
            catch (UnauthorizedAccessException) { return 1; }
            catch (SecurityException) { return 1; }
            catch (IOException) { return 1; }
        }

        /// <summary>Cambia las indicadas. Pide permiso de administrador una sola vez y solo si hace falta.</summary>
        public static void Apply(List<WindowsExtra> extras, bool on)
        {
            using (var identity = WindowsIdentity.GetCurrent())
            {
                bool admin = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
                var elevated = admin ? new List<WindowsExtra>() : extras.Where(e => e.NeedsAdmin).ToList();
                if (elevated.Count > 0)
                    using (var process = Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, Arguments(elevated, on, identity.User.Value)) { UseShellExecute = true, Verb = "runas" }))
                    {
                        process.WaitForExit();
                        if (process.ExitCode != 0) throw new IOException("Windows no ha dejado cambiar el ajuste.");
                    }
                foreach (var extra in extras.Except(elevated)) extra.Write(on, null);
            }
        }
    }
}
