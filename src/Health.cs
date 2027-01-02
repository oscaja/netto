// Estado de seguridad, fallos recientes y revisión general. Solo consulta: no cambia nada.
using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace Netto
{
    // ---------- Seguridad ----------

    public static class Security
    {
        [DllImport("wscapi.dll")]
        static extern int WscGetSecurityProviderHealth(uint providers, out int health);
        [DllImport("tbs.dll")]
        static extern uint Tbsi_GetDeviceInfo(uint size, [In, Out] uint[] info);

        const uint Firewall = 1, Antivirus = 4;

        /// <summary>Estado según el Centro de seguridad de Windows, o -1 si no responde. Vale también para productos de terceros.</summary>
        static int Health(uint provider)
        {
            try
            {
                int health;
                return WscGetSecurityProviderHealth(provider, out health) == 0 ? health : -1;
            }
            catch (DllNotFoundException) { return -1; } // Windows Server
            catch (EntryPointNotFoundException) { return -1; }
        }

        public static InfoRow HealthAdvice(string name, int health, string good, string bad)
        {
            bool unknown = health < 0 || health > 3;
            return new InfoRow
            {
                Name = name, Warning = !unknown && health != 0,
                Value = unknown ? "Desconocido" : health == 0 ? "Correcto" : health == 3 ? "En pausa" : health == 1 ? "Sin supervisar" : "Con problemas",
                Detail = unknown ? "Windows no ha dado este dato." : health == 0 ? good : bad
            };
        }

        /// <summary>Valor de la propiedad de BitLocker del Explorador, que no exige ser administrador.</summary>
        public static InfoRow EncryptionAdvice(string drive, int? state, bool portable)
        {
            var row = new InfoRow { Name = "Cifrado de la unidad " + drive };
            switch (state)
            {
                case 1: row.Value = "Activado"; row.Detail = "Guarda la clave de recuperación fuera de este equipo."; break;
                case 2:
                    row.Value = "Desactivado"; row.Warning = portable;
                    row.Detail = portable ? "Si pierdes el portátil, se pueden leer tus archivos. Se activa en Windows con BitLocker o Cifrado de dispositivo."
                        : "Protege tus archivos si roban el equipo. Es menos urgente en uno de sobremesa.";
                    break;
                case 3: row.Value = "Cifrando"; row.Detail = "En marcha."; break;
                case 4: row.Value = "Descifrando"; row.Detail = "La unidad quedará sin cifrar."; row.Warning = portable; break;
                case 5: row.Value = "Suspendido"; row.Warning = true; row.Detail = "Está cifrada, pero la protección está en pausa. Reanúdala en BitLocker."; break;
                case 6: row.Value = "Bloqueada"; row.Detail = "Está cifrada y sin abrir."; break;
                default: row.Value = "Desconocido"; row.Detail = "Windows no ha dado este dato."; break;
            }
            return row;
        }

        static Dictionary<string, int?> Encryption()
        {
            var states = new Dictionary<string, int?>();
            var thread = new Thread(() =>
            {
                try
                {
                    dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                    foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
                    {
                        string name = d.Name.TrimEnd('\\');
                        states[name] = null;
                        dynamic folder = shell.NameSpace(name);
                        object value = folder == null ? null : folder.Self.ExtendedProperty("System.Volume.BitLockerProtection");
                        if (value != null) states[name] = Convert.ToInt32(value);
                    }
                }
                catch (Exception) { } // lo que falte se muestra como desconocido
            });
            thread.SetApartmentState(ApartmentState.STA); // el Explorador lo exige
            thread.IsBackground = true;
            thread.Start();
            return thread.Join(10000) ? states : new Dictionary<string, int?>();
        }

        /// <summary>Fin de las actualizaciones según learn.microsoft.com/lifecycle: Home y Pro, Enterprise y Education.</summary>
        static readonly Dictionary<int, DateTime[]> EndOfUpdates = new Dictionary<int, DateTime[]>
        {
            { 22000, new[] { new DateTime(2023, 10, 10), new DateTime(2024, 10, 8) } },
            { 22621, new[] { new DateTime(2024, 10, 8), new DateTime(2025, 10, 14) } },
            { 22631, new[] { new DateTime(2025, 11, 11), new DateTime(2026, 11, 10) } },
            { 26100, new[] { new DateTime(2026, 10, 13), new DateTime(2027, 10, 12) } },
            { 26200, new[] { new DateTime(2027, 10, 12), new DateTime(2028, 10, 10) } },
            { 28000, new[] { new DateTime(2028, 3, 14), new DateTime(2029, 3, 13) } },
            { 26300, new[] { new DateTime(2028, 10, 10), new DateTime(2029, 10, 9) } }
        };

        public static InfoRow SupportAdvice(int build, string edition, string version, DateTime today)
        {
            var row = new InfoRow { Name = "Versión de Windows", Value = version };
            // Las ediciones LTSC y Server tienen calendarios propios.
            bool special = edition.StartsWith("Server") || edition.StartsWith("EnterpriseS") || edition.StartsWith("IoTEnterprise");
            DateTime[] ends;
            if (!special && build < 22000)
            {
                row.Warning = today > new DateTime(2025, 10, 14);
                row.Detail = "El soporte general de Windows 10 terminó el 14/10/2025. Pasa a Windows 11 o usa el programa de actualizaciones ampliadas (ESU).";
            }
            else if (!special && EndOfUpdates.TryGetValue(build, out ends))
            {
                bool business = edition.StartsWith("Enterprise") || edition.StartsWith("Education");
                DateTime end = ends[business ? 1 : 0];
                row.Warning = today > end;
                row.Detail = (row.Warning ? "Ya no recibe actualizaciones de seguridad desde el " : "Recibe actualizaciones de seguridad hasta el ")
                    + end.ToString("dd/MM/yyyy") + (row.Warning ? ". Instala una versión más nueva." : ".");
            }
            else row.Detail = "Netto no conoce la fecha de fin de soporte de esta edición.";
            return row;
        }

        static object Machine(string path, string name)
        {
            using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = root.OpenSubKey(path)) return key == null ? null : key.GetValue(name);
        }

        static InfoRow SecureBoot()
        {
            object on = Machine(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled");
            var row = new InfoRow { Name = "Arranque seguro", Value = "No disponible", Detail = "El equipo arranca en modo BIOS clásico o no lo admite." };
            if (on is int && (int)on == 1) { row.Value = "Activado"; row.Detail = "Impide que arranque software manipulado antes de Windows."; }
            else if (on is int)
            {
                row.Value = "Desactivado"; row.Warning = true;
                row.Detail = "Se activa en la configuración UEFI del equipo. Si usas BitLocker, ten antes a mano la clave de recuperación.";
            }
            return row;
        }

        static InfoRow Tpm()
        {
            var row = new InfoRow { Name = "Chip de seguridad (TPM)", Value = "Desconocido", Detail = "Windows no ha dado este dato." };
            try
            {
                var info = new uint[] { 2, 0, 0, 0 };
                uint code = Tbsi_GetDeviceInfo(16, info);
                if (code == 0x8028400F)
                {
                    row.Value = "No hay"; row.Detail = "No tiene o está apagado en la UEFI. Windows 11 lo pide.";
                }
                else if (code == 0)
                {
                    row.Value = info[1] == 2 ? "2.0" : "1.2";
                    row.Detail = info[1] == 2 ? "Protege las claves de cifrado y de Windows Hello." : "Versión antigua. Windows 11 pide la 2.0.";
                }
            }
            catch (DllNotFoundException) { }
            return row;
        }

        static InfoRow LastUpdate()
        {
            var row = new InfoRow { Name = "Última instalación de Windows Update", Value = "Desconocida", Detail = "Windows no ha dado este dato." };
            try
            {
                dynamic updates = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.AutoUpdate"));
                object last = updates.Results.LastInstallationSuccessDate;
                if (last is DateTime && ((DateTime)last).Year < 2000) // Windows da una fecha de 1601 si no ha instalado nada
                {
                    row.Value = "Ninguna"; row.Warning = true;
                    row.Detail = "Windows no tiene anotada ninguna. Busca en Windows y drivers.";
                }
                else if (last is DateTime)
                {
                    var date = DateTime.SpecifyKind((DateTime)last, DateTimeKind.Utc).ToLocalTime();
                    row.Value = date.ToString("dd/MM/yyyy");
                    row.Warning = (DateTime.Now - date).TotalDays > 35;
                    row.Detail = row.Warning ? "Hace más de un mes. Busca en Windows y drivers." : "Incluye las definiciones del antivirus.";
                }
            }
            catch (COMException) { }
            catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
            return row;
        }

        public static List<InfoRow> Check()
        {
            var rows = new List<InfoRow>();
            var names = Computer.Query(@"root\SecurityCenter2", "AntiVirusProduct", "displayName").Select(p => Convert.ToString(p["displayName"])).Distinct().ToList();
            rows.Add(HealthAdvice("Antivirus", Health(Antivirus), names.Count > 0 ? string.Join(", ", names) + ". Activo y al día." : "Activo y al día.",
                "Está apagado o sin actualizar. Ábrelo desde Seguridad de Windows."));
            rows.Add(HealthAdvice("Cortafuegos", Health(Firewall), "Activo.", "Está apagado en alguna red. Actívalo desde Seguridad de Windows."));

            const string current = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
            int build;
            int.TryParse(Convert.ToString(Machine(current, "CurrentBuild")), out build);
            rows.Add(SupportAdvice(build, Convert.ToString(Machine(current, "EditionID")),
                (build >= 22000 ? "11 " : "10 ") + Convert.ToString(Machine(current, "DisplayVersion")), DateTime.Today));
            rows.Add(LastUpdate());
            rows.Add(Protection.Advice(Protection.State()));

            bool portable = Computer.Query(@"root\cimv2", "Win32_Battery", "DeviceID").Count > 0;
            foreach (var d in Encryption()) rows.Add(EncryptionAdvice(d.Key, d.Value, portable));
            rows.Add(SecureBoot());
            rows.Add(Tpm());

            object uac = Machine(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA");
            bool off = uac is int && (int)uac == 0;
            rows.Add(new InfoRow { Name = "Control de cuentas de usuario", Value = off ? "Desactivado" : "Activado", Warning = off,
                Detail = off ? "Cualquier programa puede cambiar el sistema sin preguntar." : "Windows pregunta antes de dar permiso de administrador." });
            object deny = Machine(@"SYSTEM\CurrentControlSet\Control\Terminal Server", "fDenyTSConnections");
            bool remote = deny is int && (int)deny == 0;
            rows.Add(new InfoRow { Name = "Escritorio remoto", Value = remote ? "Activado" : "Desactivado",
                Detail = remote ? "Se puede entrar en este equipo desde la red. Apágalo si no lo usas." : "Nadie puede entrar por esta vía." });
            return rows.OrderByDescending(r => r.Warning).ToList();
        }
    }

    // ---------- Fallos ----------

    public enum FailureKind { BlueScreen, Shutdown, Crash, Hang, Service, Disk, DiskSerious, Hardware }

    public class Failure
    {
        public FailureKind Kind;
        public DateTime Time;
        /// <summary>Programa, servicio, disco o código de error.</summary>
        public string Subject = "";
    }

    public static class Failures
    {
        public const int Days = 30;

        static readonly Dictionary<uint, string> StopCodes = new Dictionary<uint, string>
        {
            { 0x0A, "IRQL_NOT_LESS_OR_EQUAL|driver" }, { 0x1A, "MEMORY_MANAGEMENT|memory" }, { 0x1E, "KMODE_EXCEPTION_NOT_HANDLED|driver" },
            { 0x24, "NTFS_FILE_SYSTEM|disk" }, { 0x3B, "SYSTEM_SERVICE_EXCEPTION|driver" }, { 0x50, "PAGE_FAULT_IN_NONPAGED_AREA|memory" },
            { 0x7A, "KERNEL_DATA_INPAGE_ERROR|disk" }, { 0x7B, "INACCESSIBLE_BOOT_DEVICE|disk" }, { 0x7E, "SYSTEM_THREAD_EXCEPTION_NOT_HANDLED|driver" },
            { 0x9F, "DRIVER_POWER_STATE_FAILURE|power" }, { 0xC2, "BAD_POOL_CALLER|driver" }, { 0xD1, "DRIVER_IRQL_NOT_LESS_OR_EQUAL|driver" },
            { 0xEF, "CRITICAL_PROCESS_DIED|system" }, { 0xF4, "CRITICAL_OBJECT_TERMINATION|system" }, { 0x101, "CLOCK_WATCHDOG_TIMEOUT|hardware" },
            { 0x116, "VIDEO_TDR_FAILURE|video" }, { 0x124, "WHEA_UNCORRECTABLE_ERROR|hardware" }, { 0x133, "DPC_WATCHDOG_VIOLATION|driver" },
            { 0x139, "KERNEL_SECURITY_CHECK_FAILURE|driver" }, { 0x154, "UNEXPECTED_STORE_EXCEPTION|disk" }, { 0x18B, "SECURE_KERNEL_ERROR|firmware" }
        };

        static readonly Dictionary<string, string> Advice = new Dictionary<string, string>
        {
            { "driver", "Suele ser un controlador. Actualízalos en Windows y drivers." },
            { "memory", "Suele ser la memoria RAM o un controlador. Pasa Diagnóstico de memoria, en Herramientas." },
            { "disk", "Suele ser el disco. Haz copia de tus datos y usa Comprobar el disco, en Herramientas." },
            { "power", "Un dispositivo no ha respondido al suspender o reanudar. Actualiza los controladores." },
            { "system", "Ha fallado una parte de Windows. Usa Reparar archivos de Windows, en Herramientas." },
            { "hardware", "Suele ser un componente: calor, procesador o memoria. Quita el overclock si lo tienes y revisa la ventilación." },
            { "video", "Ha fallado el controlador gráfico. Actualízalo." },
            { "firmware", "Ha fallado la parte protegida de Windows. Instala las actualizaciones de Windows, controladores y BIOS." }
        };

        public static string ExplainStop(string code)
        {
            uint number;
            string known;
            if (!TryHex(code, out number) || !StopCodes.TryGetValue(number, out known))
                return "Si se repite, busca el código en la web de Microsoft.";
            var parts = known.Split('|');
            return parts[0] + ". " + Advice[parts[1]];
        }

        static bool TryHex(string code, out uint number)
        {
            number = 0;
            return code.StartsWith("0x") && uint.TryParse(code.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out number);
        }

        public static string StopCode(uint number) { return "0x" + number.ToString("X"); }

        static List<T> Read<T>(string log, string provider, string filter, Func<EventRecord, T> make)
        {
            string query = "*[System[Provider[@Name='" + provider + "'] and (" + filter + ") and TimeCreated[timediff(@SystemTime) <= " + Days * 86400000L + "]]]";
            var found = new List<T>();
            using (var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, query)))
                for (var e = reader.ReadEvent(); e != null; e = reader.ReadEvent())
                    using (e)
                        if (e.TimeCreated.HasValue) found.Add(make(e));
            return found;
        }

        static string Property(EventRecord e, int index)
        {
            return e.Properties.Count > index ? Convert.ToString(e.Properties[index].Value).Trim() : "";
        }

        static Failure Make(EventRecord e, FailureKind kind, string subject)
        {
            return new Failure { Kind = kind, Time = e.TimeCreated.Value, Subject = subject };
        }

        /// <summary>
        /// Un pantallazo deja dos eventos: el informe y, al arrancar, el aviso de que no se apagó bien.
        /// Se queda con uno. El aviso sin código de error es un corte de luz, un cuelgue o el botón de apagado.
        /// </summary>
        public static List<Failure> MergeShutdowns(List<Failure> reports, List<Failure> restarts)
        {
            var merged = new List<Failure>(reports);
            foreach (var r in restarts)
                if (!reports.Any(b => Math.Abs((b.Time - r.Time).TotalMinutes) <= 10)) merged.Add(r);
            return merged;
        }

        public static List<Failure> List()
        {
            var reports = Read("System", "Microsoft-Windows-WER-SystemErrorReporting", "EventID=1001", e =>
            {
                uint number;
                string code = Property(e, 0).Split(' ')[0];
                return Make(e, FailureKind.BlueScreen, TryHex(code, out number) ? StopCode(number) : code);
            });
            var restarts = Read("System", "Microsoft-Windows-Kernel-Power", "EventID=41", e =>
            {
                uint number;
                uint.TryParse(Property(e, 0), out number);
                return number == 0 ? Make(e, FailureKind.Shutdown, "") : Make(e, FailureKind.BlueScreen, StopCode(number));
            });
            var all = MergeShutdowns(reports, restarts);
            all.AddRange(Read("Application", "Application Error", "EventID=1000", e => Make(e, FailureKind.Crash, Property(e, 0))));
            all.AddRange(Read("Application", "Application Hang", "EventID=1002", e => Make(e, FailureKind.Hang, Property(e, 0))));
            all.AddRange(Read("System", "Service Control Manager", "EventID=7031 or EventID=7034", e => Make(e, FailureKind.Service, Property(e, 0))));
            all.AddRange(Read("System", "disk", "Level=1 or Level=2 or EventID=52", e =>
                Make(e, e.Id == 7 || e.Id == 52 ? FailureKind.DiskSerious : FailureKind.Disk, DiskName(Property(e, 0)))));
            foreach (string provider in new[] { "Ntfs", "Microsoft-Windows-Ntfs" })
                all.AddRange(Read("System", provider, "EventID=55", e => Make(e, FailureKind.DiskSerious, "Sistema de archivos")));
            all.AddRange(Read("System", "Microsoft-Windows-WHEA-Logger", "Level=1 or Level=2", e => Make(e, FailureKind.Hardware, "")));
            return all;
        }

        public static string DiskName(string device)
        {
            var match = System.Text.RegularExpressions.Regex.Match(device, @"Harddisk(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return match.Success ? "Disco " + match.Groups[1].Value : "Disco";
        }

        public static List<InfoRow> Summarize(IEnumerable<Failure> failures)
        {
            return failures.GroupBy(f => new { f.Kind, Subject = f.Subject.ToLowerInvariant() })
                .Select(g => new { Count = g.Count(), Last = g.OrderByDescending(f => f.Time).First() })
                .Select(g => new { g.Last, Row = Describe(g.Last, g.Count) })
                .OrderByDescending(g => g.Row.Warning).ThenBy(g => g.Last.Kind).ThenByDescending(g => g.Last.Time)
                .Select(g => g.Row).ToList();
        }

        static InfoRow Describe(Failure last, int count)
        {
            var row = new InfoRow { Value = count == 1 ? "1 vez" : count + " veces" };
            string text;
            switch (last.Kind)
            {
                case FailureKind.BlueScreen:
                    row.Name = "Pantallazo azul " + last.Subject; row.Warning = true; text = ExplainStop(last.Subject); break;
                case FailureKind.Shutdown:
                    row.Name = "Apagado inesperado"; row.Warning = count >= 2;
                    text = "Corte de luz, batería agotada, cuelgue o botón de apagado."; break;
                case FailureKind.Hardware:
                    row.Name = "Error de hardware"; row.Warning = true; text = Advice["hardware"]; break;
                case FailureKind.DiskSerious:
                    row.Name = last.Subject + ": errores graves"; row.Warning = true; text = "Haz copia de tus datos y usa Comprobar el disco, en Herramientas."; break;
                case FailureKind.Disk:
                    row.Name = last.Subject + ": errores de conexión"; row.Warning = count >= 3;
                    text = "Es normal si desconectaste un USB sin expulsarlo. Si es un disco interno, haz copia de tus datos."; break;
                case FailureKind.Service:
                    row.Name = last.Subject; row.Warning = count >= 5; text = "Servicio de Windows que se ha detenido solo."; break;
                case FailureKind.Hang:
                    row.Name = last.Subject; row.Warning = count >= 5; text = "Dejó de responder."; break;
                default:
                    row.Name = last.Subject; row.Warning = count >= 5; text = "Se cerró por un error." + (count >= 5 ? " Actualízalo o vuelve a instalarlo." : ""); break;
            }
            row.Detail = text + " Última vez: " + last.Time.ToString("dd/MM/yyyy HH:mm") + ".";
            return row;
        }
    }

    // ---------- Revisión ----------

    public class ReviewCheck
    {
        public string Name;
        /// <summary>Título de la sección donde se resuelve.</summary>
        public string Section;
        /// <summary>Botón que busca o analiza en esa sección, si hace falta pulsarlo para ver algo.</summary>
        public string Start;
        public Func<CancellationToken, InfoRow> Run;

        /// <summary>Conclusión, igual en la pantalla de inicio, en Revisión y en la aplicación de Android.</summary>
        public static string Headline(int warnings, int failed)
        {
            return warnings == 1 ? "1 cosa que mirar" : warnings > 1 ? warnings + " cosas que mirar" : failed > 0 ? "Sin avisos" : "Todo en orden";
        }

        static InfoRow Row(string value, string detail, bool warning) { return new InfoRow { Value = value, Detail = detail, Warning = warning }; }

        /// <summary>Resume varias comprobaciones: nombra las que hay que revisar.</summary>
        public static InfoRow Combine(IEnumerable<InfoRow> rows, string good)
        {
            var bad = rows.Where(r => r.Warning).ToList();
            return bad.Count == 0 ? Row("Correcto", good, false)
                : Row(bad.Count == 1 ? "1 aviso" : bad.Count + " avisos", string.Join(", ", bad.Select(r => r.Name)) + ".", true);
        }

        public static InfoRow Cleanable(long bytes)
        {
            bool many = bytes >= 1L << 30;
            return Row(Format.Bytes(bytes), many ? "Archivos temporales y cachés que se pueden borrar sin riesgo." : "Hay poco que limpiar.", many);
        }

        public static InfoRow Pending(int required, int optional)
        {
            string extra = optional == 0 ? "" : optional == 1 ? " 1 opcional o controlador." : " " + optional + " opcionales o controladores.";
            return required == 0 ? Row("Al día", "No falta ninguna importante." + extra, false)
                : Row(required == 1 ? "1 pendiente" : required + " pendientes", "Instálalas para tener los últimos arreglos de seguridad." + extra, true);
        }

        public static List<ReviewCheck> List()
        {
            return new List<ReviewCheck>
            {
                new ReviewCheck { Name = "Seguridad", Section = "Seguridad", Run = ct => Combine(Security.Check(), "Antivirus, cortafuegos, cifrado y arranque en orden.") },
                new ReviewCheck { Name = "Fallos de los últimos " + Failures.Days + " días", Section = "Fallos", Run = ct =>
                    Combine(Failures.Summarize(Failures.List()), "Ninguno grave ni repetido.") },
                new ReviewCheck { Name = "Salud de los discos", Section = "Equipo", Run = ct =>
                {
                    var disks = Computer.Disks();
                    if (disks.Count == 0) throw new InvalidOperationException("Windows no ha dado este dato.");
                    return Combine(disks, "Windows no detecta problemas en ellos.");
                } },
                new ReviewCheck { Name = "Actualizaciones de Windows", Section = "Windows y drivers", Start = "WinSearch", Run = ct =>
                {
                    var found = WindowsUpdates.Search();
                    int required = found.Count(u => !u.IsDriver && !u.Optional);
                    return Pending(required, found.Count - required);
                } },
                new ReviewCheck { Name = "Aplicaciones por actualizar", Section = "Aplicaciones", Start = "UpdSearch", Run = ct =>
                {
                    if (Winget.FindExe() == null) throw new InvalidOperationException("Este equipo no tiene winget.");
                    int unreadable;
                    int count = Winget.List(ct, out unreadable).Count(u => !u.UnknownVersion);
                    return count == 0 ? Row("Al día", "Todas las que winget reconoce.", false)
                        : Row(count == 1 ? "1 pendiente" : count + " pendientes", "Las versiones nuevas suelen corregir errores y fallos de seguridad.", true);
                } },
                new ReviewCheck { Name = "Espacio que puedes liberar", Section = "Limpieza", Start = "ScanButton", Run = ct =>
                    Cleanable(Catalog.Create().Where(c => c.SelectedByDefault && !c.NeedsAdmin).Sum(c => Cleaner.Scan(c, ct).Bytes)) },
                new ReviewCheck { Name = "Espacio libre", Section = "Archivos grandes", Start = "BigSearch", Run = ct =>
                {
                    var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                    return Computer.SpaceAdvice(drive.AvailableFreeSpace, drive.TotalSize);
                } },
                new ReviewCheck { Name = "Programas de inicio", Section = "Inicio", Run = ct => Computer.StartupAdvice(StartupItems.List().Count(i => i.Enabled)) },
                new ReviewCheck { Name = "Rendimiento", Section = "Acelerar", Run = ct =>
                    Combine(Computer.Performance(), "Memoria, tiempo sin reiniciar y tipo de disco en orden.") }
            };
        }
    }
}
