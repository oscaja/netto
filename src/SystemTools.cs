// Diagnóstico, ajustes reversibles, herramientas de mantenimiento e información del equipo.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Netto
{
    public class InfoRow
    {
        public string Group { get; set; }
        public string Name { get; set; }
        public string Detail { get; set; }
        public string Value { get; set; }
        /// <summary>Conviene hacer algo al respecto.</summary>
        public bool Warning { get; set; }
        public string Weight { get { return Warning ? "SemiBold" : "Normal"; } }
    }

    // ---------- Ajustes ----------

    /// <summary>Función de Windows que se puede apagar y volver a encender. Todo es del usuario actual.</summary>
    public class Tweak
    {
        public string Name;
        public string Detail;
        public Func<bool> Read;
        public Action<bool> Write;

        /// <summary>Valores DWORD de HKEY_CURRENT_USER que valen 1 (o faltan) con la función activa y 0 apagada.</summary>
        public static Tweak FromRegistry(string name, string detail, string path, params string[] values)
        {
            return new Tweak
            {
                Name = name, Detail = detail,
                Read = () =>
                {
                    using (var key = Registry.CurrentUser.OpenSubKey(path))
                        return key == null || values.Any(v => { object x = key.GetValue(v); return !(x is int) || (int)x != 0; });
                },
                Write = on =>
                {
                    using (var key = Registry.CurrentUser.CreateSubKey(path))
                        foreach (string v in values) key.SetValue(v, on ? 1 : 0, RegistryValueKind.DWord);
                }
            };
        }

        public static List<Tweak> List()
        {
            return new List<Tweak>
            {
                new Tweak
                {
                    Name = "Animaciones de Windows", Detail = "Sin ellas, ventanas y menús aparecen al instante.",
                    Read = Animations.Get, Write = Animations.Set
                },
                FromRegistry("Transparencias", "Efecto translúcido en la barra de tareas y los menús. Se nota en equipos modestos.",
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency"),
                FromRegistry("Capturas de Xbox Game Bar", "Grabación de partidas. Apágala si no grabas tus juegos.",
                    @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled"),
                FromRegistry("Sugerencias y aplicaciones promocionadas", "Consejos en Inicio y aplicaciones que Windows instala por su cuenta.",
                    @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager",
                    "SilentInstalledAppsEnabled", "SystemPaneSuggestionsEnabled", "SubscribedContent-338388Enabled", "SubscribedContent-338389Enabled")
            };
        }
    }

    static class Animations
    {
        [StructLayout(LayoutKind.Sequential)]
        struct AnimationInfo { public uint Size; public int MinAnimate; }

        [DllImport("user32.dll", SetLastError = true, EntryPoint = "SystemParametersInfoW")]
        static extern bool GetFlag(uint action, uint param, out int value, uint flags);
        [DllImport("user32.dll", SetLastError = true, EntryPoint = "SystemParametersInfoW")]
        static extern bool SetFlag(uint action, uint param, IntPtr value, uint flags);
        [DllImport("user32.dll", SetLastError = true, EntryPoint = "SystemParametersInfoW")]
        static extern bool SetInfo(uint action, uint param, ref AnimationInfo value, uint flags);

        const uint SaveAndNotify = 3;

        public static bool Get()
        {
            int on;
            return !GetFlag(0x1042, 0, out on, 0) || on != 0; // SPI_GETCLIENTAREAANIMATION
        }

        public static void Set(bool on)
        {
            var info = new AnimationInfo { Size = 8, MinAnimate = on ? 1 : 0 };
            if (!SetFlag(0x1043, 0, new IntPtr(on ? 1 : 0), SaveAndNotify) || !SetInfo(0x0049, 8, ref info, SaveAndNotify))
                throw new System.ComponentModel.Win32Exception();
        }
    }

    // ---------- Diagnóstico e información ----------

    public static class Computer
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MemoryStatus
        {
            public uint Length, Load;
            public ulong Total, Available, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, Extended;
        }
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
        [DllImport("kernel32.dll")]
        static extern ulong GetTickCount64();

        const string Storage = @"root\Microsoft\Windows\Storage";

        /// <summary>Consulta WMI que devuelve una lista vacía si el equipo no ofrece ese dato.</summary>
        internal static List<Dictionary<string, object>> Query(string scope, string type, params string[] fields)
        {
            var rows = new List<Dictionary<string, object>>();
            try
            {
                using (var search = new ManagementObjectSearcher(scope, "SELECT " + string.Join(",", fields) + " FROM " + type))
                using (var found = search.Get())
                    foreach (ManagementBaseObject item in found)
                        using (item) rows.Add(fields.ToDictionary(f => f, f => item[f]));
            }
            catch (ManagementException) { }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }
            return rows;
        }

        static string Text(object value) { return Convert.ToString(value).Trim(); }

        public static string Uptime(TimeSpan time)
        {
            if (time.TotalDays >= 1) return (int)time.TotalDays + ((int)time.TotalDays == 1 ? " día" : " días");
            return (int)time.TotalHours + " h " + time.Minutes + " min";
        }

        public static InfoRow StartupAdvice(int enabled)
        {
            return new InfoRow { Name = "Programas de inicio", Value = enabled + " activos", Warning = enabled > 8,
                Detail = enabled > 8 ? "Son bastantes. Desactiva en Inicio los que no necesites al arrancar." : "Una cantidad razonable." };
        }

        public static InfoRow SpaceAdvice(long free, long total)
        {
            bool low = free < total * 0.15;
            return new InfoRow { Name = "Espacio libre en el disco de Windows", Value = (int)(100.0 * free / total) + " %", Warning = low,
                Detail = low ? "Queda poco. Usa Limpieza y Archivos grandes." : "Hay margen suficiente." };
        }

        public static InfoRow MemoryAdvice(uint load, ulong total)
        {
            return new InfoRow { Name = "Memoria en uso", Value = load + " % de " + Format.Bytes((long)total), Warning = load >= 85,
                Detail = load >= 85 ? "Casi llena. Cierra lo que no uses; si pasa a menudo, conviene ampliarla." : "Hay memoria disponible." };
        }

        public static InfoRow UptimeAdvice(TimeSpan time)
        {
            return new InfoRow { Name = "Tiempo sin reiniciar", Value = Uptime(time), Warning = time.TotalDays >= 7,
                Detail = time.TotalDays >= 7 ? "Reinicia. Apagar no equivale: con el inicio rápido, Windows no arranca de cero." : "Reciente." };
        }

        public static List<InfoRow> Diagnose()
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
            var rows = new List<InfoRow> { StartupAdvice(StartupItems.List().Count(i => i.Enabled)), SpaceAdvice(drive.AvailableFreeSpace, drive.TotalSize) };
            rows.AddRange(Performance());
            return rows.OrderByDescending(r => r.Warning).ToList();
        }

        /// <summary>Memoria, tiempo encendido, reinicio pendiente y tipo de disco.</summary>
        public static List<InfoRow> Performance()
        {
            var rows = new List<InfoRow>();
            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            if (GlobalMemoryStatusEx(ref memory)) rows.Add(MemoryAdvice(memory.Load, memory.Total));
            rows.Add(new InfoRow { Name = "Programas que más memoria usan", Value = "", Detail = TopProcesses() });
            rows.Add(UptimeAdvice(TimeSpan.FromMilliseconds(GetTickCount64())));
            if (WindowsUpdate.RestartPending())
                rows.Add(new InfoRow { Name = "Reinicio pendiente", Value = "Sí", Warning = true, Detail = "Windows Update necesita reiniciar para terminar." });
            int media = SystemDiskMedia(Environment.SystemDirectory[0]);
            if (media == 3) rows.Add(new InfoRow { Name = "Tipo de disco", Value = "Mecánico", Warning = true,
                Detail = "Pasar Windows a un SSD es la mejora que más se nota." });
            else if (media == 4) rows.Add(new InfoRow { Name = "Tipo de disco", Value = "SSD", Detail = "Adecuado." });
            return rows;
        }

        static string TopProcesses()
        {
            var used = new Dictionary<string, long>();
            foreach (var p in Process.GetProcesses())
                using (p)
                {
                    try
                    {
                        long before;
                        used.TryGetValue(p.ProcessName, out before);
                        used[p.ProcessName] = before + p.PrivateMemorySize64;
                    }
                    catch (InvalidOperationException) { } // ha terminado mientras se leía
                    catch (System.ComponentModel.Win32Exception) { }
                }
            return string.Join(", ", used.OrderByDescending(u => u.Value).Take(5).Select(u => u.Key + " (" + Format.Bytes(u.Value) + ")"));
        }

        static int SystemDiskMedia(char letter)
        {
            var part = Query(Storage, "MSFT_Partition", "DriveLetter", "DiskNumber").FirstOrDefault(p => p["DriveLetter"] is char && (char)p["DriveLetter"] == letter);
            if (part == null) return 0;
            var disk = Query(Storage, "MSFT_PhysicalDisk", "DeviceId", "MediaType").FirstOrDefault(d => Text(d["DeviceId"]) == Text(part["DiskNumber"]));
            return disk == null ? 0 : Convert.ToInt32(disk["MediaType"]);
        }

        /// <summary>Sin número de serie, nombre del equipo ni usuario, para poder compartir el informe.</summary>
        public static List<InfoRow> Describe()
        {
            var rows = new List<InfoRow>();
            Action<string, string, string, bool> add = (g, n, d, w) => { if (d.Length > 0) rows.Add(new InfoRow { Group = g, Name = n, Detail = d, Warning = w }); };
            const string cim = @"root\cimv2";

            foreach (var os in Query(cim, "Win32_OperatingSystem", "Caption", "Version", "OSArchitecture"))
                add("Sistema", "Windows", Text(os["Caption"]) + ", " + Text(os["Version"]) + ", " + Text(os["OSArchitecture"]), false);
            foreach (var pc in Query(cim, "Win32_ComputerSystem", "Manufacturer", "Model"))
                add("Sistema", "Equipo", (Text(pc["Manufacturer"]) + " " + Text(pc["Model"])).Trim(), false);
            foreach (var bios in Query(cim, "Win32_BIOS", "SMBIOSBIOSVersion")) add("Sistema", "BIOS", Text(bios["SMBIOSBIOSVersion"]), false);
            add("Sistema", "Encendido desde hace", Uptime(TimeSpan.FromMilliseconds(GetTickCount64())), false);

            foreach (var cpu in Query(cim, "Win32_Processor", "Name", "NumberOfCores", "NumberOfLogicalProcessors"))
                add("Componentes", "Procesador", Text(cpu["Name"]) + ", " + Text(cpu["NumberOfCores"]) + " núcleos, " + Text(cpu["NumberOfLogicalProcessors"]) + " hilos", false);
            var modules = Query(cim, "Win32_PhysicalMemory", "Capacity", "Speed");
            if (modules.Count > 0)
                add("Componentes", "Memoria", Format.Bytes(modules.Sum(m => Convert.ToInt64(m["Capacity"]))) + ", " + Text(modules[0]["Speed"]) + " MT/s", false);
            foreach (var gpu in Query(cim, "Win32_VideoController", "Name", "DriverVersion"))
                add("Componentes", "Gráficos", Text(gpu["Name"]) + ", controlador " + Text(gpu["DriverVersion"]), false);

            rows.AddRange(Disks());
            foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
                add("Discos", "Unidad " + d.Name[0], Format.Bytes(d.AvailableFreeSpace) + " libres de " + Format.Bytes(d.TotalSize), d.AvailableFreeSpace < d.TotalSize * 0.1);

            var full = Query(@"root\wmi", "BatteryFullChargedCapacity", "FullChargedCapacity");
            foreach (var b in Query(cim, "Win32_Battery", "EstimatedChargeRemaining"))
                add("Batería", "Carga", Text(b["EstimatedChargeRemaining"]) + " %" + (full.Count > 0 ? ". Capacidad actual: "
                    + (Convert.ToInt64(full[0]["FullChargedCapacity"]) / 1000.0).ToString("N1") + " Wh" : "") + ". Más datos en Herramientas, Informe de la batería", false);
            return rows;
        }

        public static List<InfoRow> Disks()
        {
            var rows = new List<InfoRow>();
            foreach (var disk in Query(Storage, "MSFT_PhysicalDisk", "FriendlyName", "MediaType", "HealthStatus", "Size"))
            {
                int media = Convert.ToInt32(disk["MediaType"]), health = Convert.ToInt32(disk["HealthStatus"]);
                rows.Add(new InfoRow { Group = "Discos", Name = Text(disk["FriendlyName"]), Warning = health == 1 || health == 2,
                    Detail = (media == 3 ? "Mecánico, " : media == 4 ? "SSD, " : "") + Format.Bytes(Convert.ToInt64(disk["Size"])) + ". Salud: "
                        + (health == 0 ? "correcta" : health == 1 ? "con avisos. Haz copia de tus datos" : health == 2 ? "mala. Haz copia de tus datos ya" : "desconocida") });
            }
            return rows;
        }

        public static string Report(IEnumerable<InfoRow> rows)
        {
            return string.Join("\r\n\r\n", rows.GroupBy(r => r.Group).Select(g => g.Key + "\r\n" + string.Join("\r\n", g.Select(r => "  " + r.Name + ": " + r.Detail))));
        }
    }

    // ---------- Herramientas ----------

    public enum ProtectionState { On, Off, Blocked }

    /// <summary>Protección del sistema: sin ella, Windows no crea puntos de restauración.</summary>
    public static class Protection
    {
        static bool Is(string path, string name, int value)
        {
            using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = root.OpenSubKey(path))
            {
                object x = key == null ? null : key.GetValue(name);
                return x is int && (int)x == value;
            }
        }

        public static ProtectionState State()
        {
            if (Is(@"SOFTWARE\Policies\Microsoft\Windows NT\SystemRestore", "DisableSR", 1)) return ProtectionState.Blocked;
            return Is(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "RPSessionInterval", 0) ? ProtectionState.Off : ProtectionState.On;
        }

        public static InfoRow Advice(ProtectionState state)
        {
            return new InfoRow { Name = "Protección del sistema", Value = state == ProtectionState.On ? "Activada" : "Desactivada", Warning = state == ProtectionState.Off,
                Detail = state == ProtectionState.On ? "Windows puede crear puntos de restauración."
                    : state == ProtectionState.Off ? "Sin ella no hay puntos de restauración. Actívala con Crear punto de restauración, en Herramientas."
                    : "La ha desactivado el administrador de este equipo." };
        }

        public static SystemTool RestorePoint(ProtectionState state, string drive)
        {
            var tool = new SystemTool { Name = "Crear punto de restauración", Admin = true, Detail = "Para volver atrás si algo sale mal. Windows crea como mucho uno al día." };
            if (state == ProtectionState.Blocked) tool.Blocked = "El administrador de este equipo ha desactivado los puntos de restauración.";
            tool.Command = "powershell -NoProfile -Command \"$ErrorActionPreference='Stop'; "
                + (state == ProtectionState.Off ? "Enable-ComputerRestore -Drive '" + drive + "\\'; " : "")
                + "Checkpoint-Computer -Description Netto -RestorePointType MODIFY_SETTINGS; Get-ComputerRestorePoint | Select-Object -Last 1\"";
            if (state == ProtectionState.Off)
                tool.Warning = "La Protección del sistema está desactivada en " + drive + " y sin ella no se pueden crear puntos de restauración.\n\n"
                    + "Si continúas, se activará. Windows reservará parte del disco para guardar los puntos.";
            return tool;
        }
    }

    public class SystemTool
    {
        public string Name { get; set; }
        public string Detail { get; set; }
        /// <summary>Orden de consola. Si es null, se abre File con Arguments.</summary>
        public string Command;
        public string File;
        public string Arguments = "";
        public bool Admin;
        /// <summary>Consecuencia que hay que aceptar antes de ejecutarla.</summary>
        public string Warning;
        /// <summary>Motivo por el que no se puede usar en este equipo.</summary>
        public string Blocked;
        /// <summary>Vuelve a prepararla justo antes de ejecutarla, si depende del estado del equipo.</summary>
        public Func<SystemTool> Refresh;
        public string Action { get { return Command != null ? "Ejecutar" : "Abrir"; } }

        /// <summary>Las órdenes son fijas y se ven en una ventana de consola, con su propio permiso de administrador.</summary>
        public ProcessStartInfo StartInfo()
        {
            var info = Command != null
                ? new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c title Netto: " + Name + " & " + Command + " & echo. & pause")
                : new ProcessStartInfo(File, Arguments);
            info.UseShellExecute = true;
            if (Admin) info.Verb = "runas";
            return info;
        }

        public static List<SystemTool> Maintenance()
        {
            string drive = Path.GetPathRoot(Environment.SystemDirectory).TrimEnd('\\');
            var restore = Protection.RestorePoint(ProtectionState.On, drive);
            restore.Refresh = () => Protection.RestorePoint(Protection.State(), drive);
            return new List<SystemTool>
            {
                restore,
                new SystemTool { Name = "Reparar archivos de Windows", Admin = true, Detail = "Comprueba y repara el sistema con DISM y SFC. Puede tardar media hora.",
                    Command = "DISM /Online /Cleanup-Image /RestoreHealth & sfc /scannow" },
                new SystemTool { Name = "Comprobar el disco", Admin = true, Detail = "Busca errores en " + drive + " sin reiniciar.", Command = "chkdsk " + drive + " /scan" },
                new SystemTool { Name = "Optimizar unidades", Admin = true, Detail = "TRIM en los SSD y desfragmentación en los mecánicos. Windows ya lo hace cada semana.",
                    Command = "defrag /C /O /U" },
                new SystemTool { Name = "Quitar componentes antiguos de Windows", Admin = true, Detail = "Libera espacio borrando versiones sustituidas por actualizaciones.",
                    Command = "DISM /Online /Cleanup-Image /StartComponentCleanup", Warning = "Las versiones antiguas borradas no se pueden recuperar." },
                new SystemTool { Name = "Vaciar la caché DNS", Admin = true, Detail = "Útil si una web no carga y en otros equipos sí.", Command = "ipconfig /flushdns" },
                new SystemTool { Name = "Restablecer la red", Admin = true, Detail = "Último recurso si no hay conexión. Requiere reiniciar.",
                    Command = "netsh winsock reset & netsh int ip reset",
                    Warning = "Se pierde la configuración manual de IP y puede que tengas que reinstalar la VPN. Hay que reiniciar después." },
                new SystemTool { Name = "Desatascar la impresora", Admin = true, Detail = "Vacía la cola de impresión.",
                    Command = "net stop spooler & del /q \"%SystemRoot%\\System32\\spool\\PRINTERS\\*\" & net start spooler", Warning = "Se cancelan todos los documentos en espera." },
                new SystemTool { Name = "Reiniciar el Explorador", Detail = "Si la barra de tareas o el escritorio no responden.",
                    Command = "taskkill /f /im explorer.exe & start explorer.exe", Warning = "Se cierran las ventanas de carpetas y se interrumpen las copias de archivos en marcha." },
                new SystemTool { Name = "Informe de la batería", Detail = "Desgaste y uso en portátiles. Se abre en el navegador.",
                    Command = "powercfg /batteryreport /output \"%TEMP%\\netto-bateria.html\" && start \"\" \"%TEMP%\\netto-bateria.html\"" }
            };
        }

        public static List<SystemTool> Shortcuts()
        {
            string system = Environment.SystemDirectory + "\\";
            return new List<SystemTool>
            {
                new SystemTool { Name = "Administrador de tareas", Detail = "Qué usa el procesador, la memoria y el disco.", File = system + "taskmgr.exe" },
                new SystemTool { Name = "Monitor de confiabilidad", Detail = "Historial de fallos de Windows y los programas.", File = system + "perfmon.exe", Arguments = "/rel" },
                new SystemTool { Name = "Administrador de dispositivos", Detail = "Controladores, y volver a la versión anterior de uno.", File = system + "devmgmt.msc" },
                new SystemTool { Name = "Modo de energía", Detail = "Elige más rendimiento o más batería.", File = "ms-settings:powersleep" },
                new SystemTool { Name = "Sensor de almacenamiento", Detail = "Limpieza automática de Windows.", File = "ms-settings:storagesense" },
                new SystemTool { Name = "Actualizaciones de Microsoft Store", Detail = "Pone al día las aplicaciones de la tienda, que winget no actualiza aquí.", File = "ms-windows-store://downloadsandupdates" },
                new SystemTool { Name = "Seguridad de Windows", Detail = "Antivirus y cortafuegos.", File = "windowsdefender:" },
                new SystemTool { Name = "Diagnóstico de memoria", Detail = "Comprueba la RAM al reiniciar.", File = system + "mdsched.exe" }
            };
        }
    }
}
