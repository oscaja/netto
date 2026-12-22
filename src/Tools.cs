// Lógica de archivos grandes, duplicados, programas de inicio y desinstalación.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using Microsoft.Win32;

namespace Netto
{
    /// <summary>Programas abiertos que impiden limpiar sus archivos.</summary>
    public static class RunningApp
    {
        delegate bool EnumWindowsProc(IntPtr window, IntPtr param);
        [DllImport("user32.dll")]
        static extern bool EnumWindows(EnumWindowsProc callback, IntPtr param);
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
        [DllImport("user32.dll")]
        static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")]
        static extern IntPtr GetWindow(IntPtr window, uint relation);
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool PostMessageW(IntPtr window, uint message, IntPtr w, IntPtr l);

        const uint CloseMessage = 0x0010, Owner = 4; // WM_CLOSE, GW_OWNER

        public static bool IsOpen(string process) { return Ids(process, false).Count > 0; }

        static HashSet<int> Ids(string process, bool thisSession)
        {
            var ids = new HashSet<int>();
            int session;
            using (var me = System.Diagnostics.Process.GetCurrentProcess()) session = me.SessionId;
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(process))
                using (p)
                {
                    try { if (!thisSession || p.SessionId == session) ids.Add(p.Id); }
                    catch (InvalidOperationException) { } // ha terminado mientras se leía
                }
            return ids;
        }

        static List<IntPtr> Windows(string process)
        {
            var ids = Ids(process, true);
            var windows = new List<IntPtr>();
            EnumWindows((w, x) =>
            {
                int id;
                GetWindowThreadProcessId(w, out id);
                if (ids.Contains(id) && IsWindowVisible(w) && GetWindow(w, Owner) == IntPtr.Zero) windows.Add(w);
                return true;
            }, IntPtr.Zero);
            return windows;
        }

        static bool WaitUntil(Func<bool> done, int seconds)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!done())
            {
                if (clock.Elapsed.TotalSeconds >= seconds) return false;
                Thread.Sleep(200);
            }
            return true;
        }

        /// <summary>
        /// Pide a sus ventanas que se cierren, como al pulsar la X. Si alguna sigue abierta no se fuerza: puede estar
        /// preguntando algo. Sin ventanas, termina lo que quede en segundo plano. Devuelve si ha quedado cerrado.
        /// </summary>
        public static bool Close(string process, int seconds)
        {
            foreach (var w in Windows(process)) PostMessageW(w, CloseMessage, IntPtr.Zero, IntPtr.Zero);
            if (!WaitUntil(() => Windows(process).Count == 0, seconds)) return false;
            if (WaitUntil(() => !IsOpen(process), 5)) return true;
            if (Windows(process).Count > 0) return false; // se ha vuelto a abrir
            foreach (int id in Ids(process, true))
                try { using (var p = System.Diagnostics.Process.GetProcessById(id)) if (p.ProcessName.Equals(process, StringComparison.OrdinalIgnoreCase)) p.Kill(); }
                catch (ArgumentException) { } // ya ha terminado
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            return WaitUntil(() => !IsOpen(process), 5);
        }
    }

    public static class UserFiles
    {
        // Archivos que solo están en la nube (OneDrive y similares): abrirlos los descargaría.
        const FileAttributes CloudOnly = FileAttributes.Offline | (FileAttributes)0x00040000 | (FileAttributes)0x00400000;

        static bool SkipDir(DirectoryInfo dir)
        {
            if ((dir.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) != 0) return true;
            return dir.Name.StartsWith(".") || dir.Name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)
                || BelongsToPrograms(dir.FullName);
        }

        /// <summary>Carpetas de Windows y de los programas, donde los duplicados suelen ser necesarios.</summary>
        public static bool BelongsToPrograms(string path)
        {
            // Por nombre: AppData no siempre está oculta y puede ser la de otro usuario.
            if (path.Split('\\').Any(part => part.Equals("AppData", StringComparison.OrdinalIgnoreCase))) return true;
            foreach (var folder in new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles,
                Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData })
            {
                string p = Environment.GetFolderPath(folder);
                if (p.Length > 0 && Safety.IsSameOrInside(path, p)) return true;
            }
            return false;
        }

        public static List<FileInfo> Find(string root, long minSize, CancellationToken ct)
        {
            var found = new List<FileInfo>();
            var pending = new Stack<DirectoryInfo>();
            pending.Push(new DirectoryInfo(root));
            while (pending.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    foreach (var entry in pending.Pop().GetFileSystemInfos())
                    {
                        var dir = entry as DirectoryInfo;
                        if (dir != null) { if (!SkipDir(dir)) pending.Push(dir); continue; }
                        if ((entry.Attributes & (CloudOnly | FileAttributes.System | FileAttributes.ReparsePoint)) != 0) continue;
                        var file = (FileInfo)entry;
                        if (file.Length >= minSize) found.Add(file);
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return found;
        }

        // Piezas de programas: cada programa necesita su propia copia, esté donde esté.
        static readonly string[] ProgramParts = { ".dll", ".sys", ".ocx", ".pyd", ".node", ".so", ".lib", ".jar" };

        /// <summary>Grupos de archivos con el mismo contenido, del más antiguo al más reciente.</summary>
        public static List<List<FileInfo>> FindDuplicates(List<FileInfo> files, CancellationToken ct)
        {
            var groups = new List<List<FileInfo>>();
            foreach (var sameSize in files.Where(f => !ProgramParts.Contains(f.Extension.ToLowerInvariant())).GroupBy(f => f.Length).Where(g => g.Count() > 1))
                foreach (var sameStart in ByHash(sameSize, 65536, ct))
                    foreach (var same in ByHash(sameStart, long.MaxValue, ct))
                        groups.Add(same.OrderBy(f => f.LastWriteTimeUtc).ToList());
            return groups.OrderByDescending(g => g[0].Length * (g.Count - 1)).ToList();
        }

        static IEnumerable<List<FileInfo>> ByHash(IEnumerable<FileInfo> files, long limit, CancellationToken ct)
        {
            return files.Select(f => new { File = f, Hash = Hash(f, limit, ct) })
                .Where(x => x.Hash != null).GroupBy(x => x.Hash)
                .Where(g => g.Count() > 1).Select(g => g.Select(x => x.File).ToList()).ToList();
        }

        static string Hash(FileInfo file, long limit, CancellationToken ct)
        {
            try
            {
                using (var sha = SHA256.Create())
                using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var buffer = new byte[65536];
                    long total = 0;
                    int read;
                    while (total < limit && (read = stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        sha.TransformBlock(buffer, 0, read, null, 0);
                        total += read;
                    }
                    sha.TransformFinalBlock(buffer, 0, 0);
                    return BitConverter.ToString(sha.Hash);
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public static bool Unchanged(FileInfo file)
        {
            var now = new FileInfo(file.FullName);
            return now.Exists && now.Length == file.Length && now.LastWriteTimeUtc == file.LastWriteTimeUtc;
        }

        /// <summary>
        /// Lo que se puede quitar de un grupo de duplicados. Vacío si no queda al menos una copia
        /// conservada cuyo contenido, leído de nuevo, coincide con el de lo que se quita.
        /// </summary>
        public static List<FileInfo> SafeToRemove(IList<FileInfo> group, IList<FileInfo> chosen)
        {
            var kept = group.Where(f => !chosen.Contains(f)).ToList();
            var hashes = new HashSet<string>(kept.Where(f => File.Exists(f.FullName))
                .Select(f => Hash(f, long.MaxValue, CancellationToken.None)).Where(h => h != null));
            if (hashes.Count == 0) return new List<FileInfo>();
            return chosen.Where(f => File.Exists(f.FullName))
                .Where(f => { string h = Hash(f, long.MaxValue, CancellationToken.None); return h != null && hashes.Contains(h); }).ToList();
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
            [MarshalAs(UnmanagedType.LPWStr)] public string pTo;
            public ushort fFlags;
            // Desde aquí la alineación cambia entre 32 y 64 bits; no se leen.
            public int fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public IntPtr lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHFileOperationW(ref SHFILEOPSTRUCT op);

        /// <summary>Envía a la papelera y devuelve las rutas que realmente han desaparecido.</summary>
        public static List<string> SendToRecycleBin(IList<string> paths, IntPtr owner)
        {
            const ushort Silent = 0x4, NoConfirm = 0x10, AllowUndo = 0x40, NoErrorUi = 0x400, WarnIfPermanent = 0x4000;
            var existing = paths.Where(File.Exists).ToList();
            if (existing.Count == 0) return existing;
            var thread = new Thread(() =>
            {
                foreach (string path in existing)
                {
                    var op = new SHFILEOPSTRUCT
                    {
                        hwnd = owner, wFunc = 3, pFrom = path + "\0",
                        fFlags = (ushort)(Silent | NoConfirm | AllowUndo | NoErrorUi | WarnIfPermanent)
                    };
                    SHFileOperationW(ref op);
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            return existing.Where(p => !File.Exists(p)).ToList();
        }
    }

    public class Command
    {
        public string File;
        public string Arguments;

        /// <summary>Ejecuta un programa de consola sin ventana y espera a que termine. Al cancelar, lo cierra.</summary>
        public static int Run(string exe, string arguments, System.Text.Encoding encoding, CancellationToken ct, out string output)
        {
            var info = new System.Diagnostics.ProcessStartInfo(exe, arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = encoding
            };
            using (var process = System.Diagnostics.Process.Start(info))
            using (ct.Register(() =>
            {
                try { process.Kill(); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }))
            {
                output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                ct.ThrowIfCancellationRequested();
                return process.ExitCode;
            }
        }

        /// <summary>Separa ejecutable y argumentos sin pasar por cmd.exe. Devuelve null si no se entiende.</summary>
        public static Command Parse(string text)
        {
            text = Environment.ExpandEnvironmentVariables(text ?? "").Trim();
            if (text.Length == 0) return null;
            string file, args;
            if (text[0] == '"')
            {
                int end = text.IndexOf('"', 1);
                if (end < 0) return null;
                file = text.Substring(1, end - 1);
                args = text.Substring(end + 1).Trim();
            }
            else
            {
                int exe = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                int end = exe >= 0 ? exe + 4 : text.IndexOf(' ');
                if (end < 0) end = text.Length;
                file = text.Substring(0, end);
                args = text.Substring(end).Trim();
            }
            string name = Path.GetFileNameWithoutExtension(file);
            if (name.Equals("msiexec", StringComparison.OrdinalIgnoreCase))
            {
                file = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
                if (args.StartsWith("/I", StringComparison.OrdinalIgnoreCase)) args = "/X" + args.Substring(2);
            }
            return new Command { File = file, Arguments = args };
        }
    }

    public class InstalledProgram
    {
        public string Name { get; set; }
        public string Publisher { get; set; }
        public string Version { get; set; }
        public long Size;
        public string SizeText { get { return Size > 0 ? Format.Bytes(Size) : ""; } }
        public string UninstallString;
        /// <summary>Familia del paquete, si es una aplicación de Microsoft Store.</summary>
        public string Family;

        public static List<InstalledProgram> List()
        {
            const string path = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
            var all = new List<InstalledProgram>();
            Read(all, RegistryHive.LocalMachine, RegistryView.Registry64, path);
            Read(all, RegistryHive.LocalMachine, RegistryView.Registry32, path);
            Read(all, RegistryHive.CurrentUser, RegistryView.Default, path);
            return all.GroupBy(p => p.Name + "|" + p.Version + "|" + p.UninstallString).Select(g => g.First())
                .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        static void Read(List<InstalledProgram> all, RegistryHive hive, RegistryView view, string path)
        {
            using (var root = RegistryKey.OpenBaseKey(hive, view))
            using (var key = root.OpenSubKey(path))
            {
                if (key == null) return;
                foreach (string id in key.GetSubKeyNames())
                {
                    try
                    {
                        using (var app = key.OpenSubKey(id))
                        {
                            if (app == null) continue;
                            string name = Convert.ToString(app.GetValue("DisplayName")).Trim();
                            string command = Convert.ToString(app.GetValue("UninstallString"));
                            // Igual que Windows: oculta componentes internos y actualizaciones.
                            if (name.Length == 0 || command.Length == 0 || app.GetValue("ParentKeyName") != null) continue;
                            if (app.GetValue("SystemComponent") is int && (int)app.GetValue("SystemComponent") == 1) continue;
                            object size = app.GetValue("EstimatedSize");
                            all.Add(new InstalledProgram
                            {
                                Name = name, UninstallString = command,
                                Publisher = Convert.ToString(app.GetValue("Publisher")),
                                Version = Convert.ToString(app.GetValue("DisplayVersion")),
                                Size = size is int ? (uint)(int)size * 1024L : 0
                            });
                        }
                    }
                    catch (System.Security.SecurityException) { }
                }
            }
        }
    }

    public class StartupItem
    {
        public string Name;
        public string Command;
        public bool AllUsers;
        public bool Enabled;
        public string ApprovedKey;
        public string ValueName;
        public string Group = "Programas";
        public string Scope;
        public bool IsService;
        /// <summary>Cómo se activa o desactiva, si no es un programa.</summary>
        public Action<bool> Change;
    }

    /// <summary>Usa el mismo interruptor que el Administrador de tareas: no borra la entrada original.</summary>
    public static class StartupItems
    {
        const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

        public static bool IsEnabled(byte[] state) { return state == null || state.Length == 0 || (state[0] & 1) == 0; }

        public static byte[] MakeState(bool enabled)
        {
            var state = new byte[12];
            state[0] = (byte)(enabled ? 2 : 3);
            if (!enabled) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(state, 4);
            return state;
        }

        static RegistryKey Hive(bool allUsers)
        {
            return RegistryKey.OpenBaseKey(allUsers ? RegistryHive.LocalMachine : RegistryHive.CurrentUser,
                Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);
        }

        public static List<StartupItem> List()
        {
            var items = new List<StartupItem>();
            ReadRun(items, false, Run, "Run");
            ReadRun(items, true, Run, "Run");
            if (Environment.Is64BitOperatingSystem)
                ReadRun(items, true, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32");
            ReadFolder(items, false, Environment.SpecialFolder.Startup);
            ReadFolder(items, true, Environment.SpecialFolder.CommonStartup);
            foreach (var item in items)
                using (var hive = Hive(item.AllUsers))
                using (var key = hive.OpenSubKey(Approved + item.ApprovedKey))
                    item.Enabled = IsEnabled(key == null ? null : key.GetValue(item.ValueName) as byte[]);
            return items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        static void ReadRun(List<StartupItem> items, bool allUsers, string path, string approved)
        {
            using (var hive = Hive(allUsers))
            using (var key = hive.OpenSubKey(path))
            {
                if (key == null) return;
                foreach (string name in key.GetValueNames().Where(n => n.Length > 0))
                    items.Add(new StartupItem { Name = name, ValueName = name, ApprovedKey = approved, AllUsers = allUsers,
                        Command = Convert.ToString(key.GetValue(name)) });
            }
        }

        static void ReadFolder(List<StartupItem> items, bool allUsers, Environment.SpecialFolder folder)
        {
            string path = Environment.GetFolderPath(folder);
            if (path.Length == 0 || !Directory.Exists(path)) return;
            foreach (string file in Directory.GetFiles(path))
            {
                string name = Path.GetFileName(file);
                if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                items.Add(new StartupItem { Name = Path.GetFileNameWithoutExtension(file), ValueName = name,
                    ApprovedKey = "StartupFolder", AllUsers = allUsers, Command = file });
            }
        }

        public static void SetEnabled(StartupItem item, bool enabled)
        {
            if (item.Change != null)
            {
                item.Change(enabled);
                item.Enabled = enabled;
                return;
            }
            using (var hive = Hive(item.AllUsers))
            using (var key = hive.CreateSubKey(Approved + item.ApprovedKey))
                key.SetValue(item.ValueName, MakeState(enabled), RegistryValueKind.Binary);
            item.Enabled = enabled;
        }
    }
}
