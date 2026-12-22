// Limpieza conservadora del registro: solo entradas que apuntan a archivos que ya no existen.
// Nada se borra sin haber guardado antes una copia .reg que Windows puede importar.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Netto
{
    public class RegistryItem
    {
        public string Group;
        public string Name;
        /// <summary>Archivo que falta.</summary>
        public string Target;
        public RegistryHive Hive;
        public string KeyPath;
        /// <summary>Valor concreto, o null si sobra la clave entera.</summary>
        public string ValueName;
        /// <summary>Vuelve a leer el registro y el disco. Devuelve null si la entrada ya no sobra.</summary>
        public Func<string> Recheck;
        public bool NeedsAdmin { get { return Hive == RegistryHive.LocalMachine; } }
    }

    public class RegistryCleanResult
    {
        public List<RegistryItem> Deleted = new List<RegistryItem>();
        public int Skipped;
        public string BackupFile;
    }

    public static class RegistryCleaner
    {
        const string Windows = @"Microsoft\Windows\CurrentVersion\";

        public static string BackupFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"Netto\Copias del registro"); }
        }

        static RegistryKey Open(RegistryHive hive)
        {
            // Vista de 64 bits siempre: las claves de 32 bits se nombran de forma explícita con WOW6432Node.
            return RegistryKey.OpenBaseKey(hive, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);
        }

        // ---------- ¿Falta de verdad el archivo? ----------

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetFileAttributesW(string path);

        /// <summary>
        /// Verdadero solo si Windows confirma que no existe. Sin permiso, unidad extraíble, de red o
        /// desconectada cuentan como "no se sabe", y entonces la entrada no se toca.
        /// </summary>
        public static bool IsMissing(string path)
        {
            if (path == null || path.Length < 4 || path[1] != ':' || path[2] != '\\' || path.IndexOf('%') >= 0) return false;
            if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.IndexOfAny(new[] { '*', '?' }) >= 0) return false;
            try
            {
                var drive = new DriveInfo(path.Substring(0, 3));
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) return false;
            }
            catch (ArgumentException) { return false; }
            // Windows trae de fábrica entradas que apuntan a archivos suyos que no están. No son restos de programas.
            if (Safety.IsSameOrInside(path, Environment.GetFolderPath(Environment.SpecialFolder.Windows))) return false;
            return Gone(path);
        }

        static bool Gone(string path)
        {
            if (GetFileAttributesW(path) != 0xFFFFFFFF) return false;
            int error = Marshal.GetLastWin32Error();
            return error == 2 || error == 3; // archivo o ruta no encontrados
        }

        /// <summary>Ejecutable que falta en una orden, o null si existe o hay cualquier duda.</summary>
        public static string MissingExe(string command)
        {
            string text = Environment.ExpandEnvironmentVariables(command ?? "").Trim().Replace('/', '\\');
            if (text.StartsWith("\""))
            {
                int end = text.IndexOf('"', 1);
                string file = end > 1 ? text.Substring(1, end - 1) : null;
                return IsMissing(file) ? file : null;
            }
            // Sin comillas, la ruta puede acabar en cualquiera de los ".exe": tienen que faltar todos.
            string first = null;
            for (int i = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); i >= 0;
                i = text.IndexOf(".exe", i + 4, StringComparison.OrdinalIgnoreCase))
            {
                string file = text.Substring(0, i + 4);
                if (!IsMissing(file)) return null;
                if (first == null) first = file;
            }
            return first;
        }

        // ---------- Búsqueda ----------

        public static List<RegistryItem> Scan()
        {
            var items = new List<RegistryItem>();
            foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            {
                var roots = new List<string> { @"SOFTWARE\" };
                if (hive == RegistryHive.LocalMachine && Environment.Is64BitOperatingSystem) roots.Add(@"SOFTWARE\WOW6432Node\");
                foreach (string root in roots)
                {
                    ScanRun(items, hive, root + Windows + "Run");
                    ScanUninstall(items, hive, root + Windows + "Uninstall");
                    ScanSharedDlls(items, hive, root + Windows + "SharedDLLs");
                }
                ScanAppPaths(items, hive, @"SOFTWARE\" + Windows + "App Paths");
            }
            ScanMuiCache(items, RegistryHive.CurrentUser, @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache");
            return items;
        }

        static T Read<T>(RegistryHive hive, string path, Func<RegistryKey, T> read) where T : class
        {
            try
            {
                using (var root = Open(hive))
                using (var key = root.OpenSubKey(path))
                    return key == null ? null : read(key);
            }
            catch (System.Security.SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (IOException) { return null; }
        }

        static void AddValues(List<RegistryItem> items, string group, RegistryHive hive, string path,
            Func<string, string> title, Func<string, object, string> missing)
        {
            foreach (string name in Read(hive, path, k => k.GetValueNames()) ?? new string[0])
            {
                string value = name;
                Func<string> check = () => Read(hive, path, k => { object v = k.GetValue(value); return v == null ? null : missing(value, v); });
                string target = check();
                if (target != null)
                    items.Add(new RegistryItem { Group = group, Name = title(value), Target = target, Hive = hive, KeyPath = path, ValueName = value, Recheck = check });
            }
        }

        static void AddKeys(List<RegistryItem> items, string group, RegistryHive hive, string path,
            Func<RegistryKey, string, string> title, Func<RegistryKey, string> missing)
        {
            foreach (string name in Read(hive, path, k => k.GetSubKeyNames()) ?? new string[0])
            {
                string sub = path + "\\" + name;
                Func<string> check = () => Read(hive, sub, missing);
                string target = check(), id = name;
                if (target != null)
                    items.Add(new RegistryItem { Group = group, Name = Read(hive, sub, k => title(k, id)) ?? id, Target = target, Hive = hive, KeyPath = sub, Recheck = check });
            }
        }

        public static void ScanRun(List<RegistryItem> items, RegistryHive hive, string path)
        {
            AddValues(items, "Programas de inicio que ya no existen", hive, path, n => n, (n, v) => MissingExe(v as string));
        }

        public static void ScanSharedDlls(List<RegistryItem> items, RegistryHive hive, string path)
        {
            AddValues(items, "Archivos compartidos que ya no existen", hive, path, n => n.Substring(n.LastIndexOf('\\') + 1), (n, v) => IsMissing(n) ? n : null);
        }

        public static void ScanMuiCache(List<RegistryItem> items, RegistryHive hive, string path)
        {
            AddValues(items, "Nombres guardados de programas que ya no existen", hive, path, n => n.Substring(n.LastIndexOf('\\') + 1), (n, v) =>
            {
                foreach (string suffix in new[] { ".FriendlyAppName", ".ApplicationCompany" })
                    if (n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    {
                        string file = n.Substring(0, n.Length - suffix.Length);
                        return IsMissing(file) ? file : null;
                    }
                return null;
            });
        }

        public static void ScanAppPaths(List<RegistryItem> items, RegistryHive hive, string path)
        {
            AddKeys(items, "Accesos a programas que ya no existen", hive, path, (k, id) => id, k => MissingExe(k.GetValue("") as string));
        }

        public static void ScanUninstall(List<RegistryItem> items, RegistryHive hive, string path)
        {
            AddKeys(items, "Desinstaladores que ya no existen", hive, path,
                (k, id) => { string n = Convert.ToString(k.GetValue("DisplayName")); return n.Length > 0 ? n : id; },
                k =>
                {
                    if (k.GetValue("WindowsInstaller") is int && (int)k.GetValue("WindowsInstaller") == 1) return null;
                    // Falta el desinstalador y no queda rastro del programa.
                    string target = MissingExe(k.GetValue("UninstallString") as string);
                    if (target == null) return null;
                    string location = Convert.ToString(k.GetValue("InstallLocation")).Trim().Trim('"').TrimEnd('\\');
                    if (location.Length > 0 && !IsMissing(location)) return null;
                    string icon = Convert.ToString(k.GetValue("DisplayIcon")).Trim();
                    int comma = icon.LastIndexOf(',');
                    if (comma > 2) icon = icon.Substring(0, comma);
                    icon = Environment.ExpandEnvironmentVariables(icon.Trim().Trim('"'));
                    return icon.Length > 0 && !IsMissing(icon) ? null : target;
                });
        }

        // ---------- Copia, borrado y restauración ----------

        static string HiveName(RegistryHive hive)
        {
            return hive == RegistryHive.LocalMachine ? "HKEY_LOCAL_MACHINE" : "HKEY_CURRENT_USER";
        }

        static string Quote(string text) { return "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; }

        static string Hex(string prefix, byte[] data)
        {
            var text = new StringBuilder(prefix);
            for (int i = 0; i < data.Length; i++)
            {
                if (i > 0) text.Append(i % 25 == 0 ? ",\\\r\n  " : ",");
                text.Append(data[i].ToString("x2"));
            }
            return text.ToString();
        }

        static byte[] Utf16(string text) { return Encoding.Unicode.GetBytes(text + "\0"); }

        static string Line(RegistryKey key, string name)
        {
            if (name.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0) throw new NotSupportedException("Nombre de valor no exportable.");
            object value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            string data;
            switch (key.GetValueKind(name))
            {
                case RegistryValueKind.String:
                    string s = (string)value;
                    data = s.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0 ? Hex("hex(1):", Utf16(s)) : Quote(s);
                    break;
                case RegistryValueKind.ExpandString: data = Hex("hex(2):", Utf16((string)value)); break;
                case RegistryValueKind.MultiString:
                    data = Hex("hex(7):", Encoding.Unicode.GetBytes(string.Concat(((string[])value).Select(x => x + "\0")) + "\0"));
                    break;
                case RegistryValueKind.DWord: data = "dword:" + ((int)value).ToString("x8"); break;
                case RegistryValueKind.QWord: data = Hex("hex(b):", BitConverter.GetBytes((long)value)); break;
                case RegistryValueKind.Binary: data = Hex("hex:", (byte[])value); break;
                case RegistryValueKind.None: data = Hex("hex(0):", (byte[])value ?? new byte[0]); break;
                default: throw new NotSupportedException("Tipo de valor no exportable.");
            }
            return (name.Length == 0 ? "@" : Quote(name)) + "=" + data + "\r\n";
        }

        static void ExportKey(StringBuilder text, RegistryKey key, string fullPath)
        {
            text.Append("\r\n[" + fullPath + "]\r\n");
            foreach (string name in key.GetValueNames()) text.Append(Line(key, name));
            foreach (string sub in key.GetSubKeyNames())
                using (var child = key.OpenSubKey(sub))
                {
                    if (child == null) throw new NotSupportedException("Subclave no legible.");
                    ExportKey(text, child, fullPath + "\\" + sub);
                }
        }

        /// <summary>Texto .reg de una entrada, o null si no se puede copiar entera.</summary>
        public static string Export(RegistryItem item)
        {
            try
            {
                using (var root = Open(item.Hive))
                using (var key = root.OpenSubKey(item.KeyPath))
                {
                    if (key == null) return null;
                    var text = new StringBuilder();
                    string full = HiveName(item.Hive) + "\\" + item.KeyPath;
                    if (item.ValueName == null) ExportKey(text, key, full);
                    else text.Append("\r\n[" + full + "]\r\n" + Line(key, item.ValueName));
                    return text.ToString();
                }
            }
            catch (NotSupportedException) { return null; }
            catch (System.Security.SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (IOException) { return null; }
        }

        /// <summary>Copia y después borra. Si la copia no se puede guardar, lanza una excepción sin haber borrado nada.</summary>
        public static RegistryCleanResult Clean(IList<RegistryItem> chosen, string folder)
        {
            var result = new RegistryCleanResult();
            var ready = new List<RegistryItem>();
            var backup = new StringBuilder("Windows Registry Editor Version 5.00\r\n");
            foreach (var item in chosen)
            {
                string text = item.Recheck() == null ? null : Export(item);
                if (text == null) { result.Skipped++; continue; }
                backup.Append(text);
                ready.Add(item);
            }
            if (ready.Count == 0) return result;

            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "registro-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".reg");
            using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
            {
                var bytes = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(backup.ToString())).ToArray();
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
            if (File.ReadAllText(file) != backup.ToString()) throw new IOException("La copia guardada no coincide. No se ha borrado nada.");
            result.BackupFile = file;

            foreach (var item in ready)
            {
                try
                {
                    if (Delete(item)) result.Deleted.Add(item); else result.Skipped++;
                }
                catch (System.Security.SecurityException) { result.Skipped++; }
                catch (UnauthorizedAccessException) { result.Skipped++; }
                catch (IOException) { result.Skipped++; }
            }
            return result;
        }

        static bool Delete(RegistryItem item)
        {
            using (var root = Open(item.Hive))
            {
                if (item.ValueName != null)
                {
                    using (var key = root.OpenSubKey(item.KeyPath, true))
                    {
                        if (key == null) return false;
                        key.DeleteValue(item.ValueName, false);
                        return true;
                    }
                }
                int cut = item.KeyPath.LastIndexOf('\\');
                using (var parent = root.OpenSubKey(item.KeyPath.Substring(0, cut), true))
                {
                    if (parent == null) return false;
                    parent.DeleteSubKeyTree(item.KeyPath.Substring(cut + 1), false);
                    return true;
                }
            }
        }

        public static bool TouchesMachine(string file)
        {
            return File.ReadAllText(file).IndexOf("[HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool Restore(string file)
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "reg.exe"), "import \"" + file + "\"")
            { UseShellExecute = false, CreateNoWindow = true };
            using (var process = Process.Start(info))
            {
                process.WaitForExit();
                return process.ExitCode == 0;
            }
        }
    }
}
