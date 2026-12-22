// Motor de limpieza. Sin dependencias de interfaz para poder probarlo por separado.
// Compatible con C# 5 (el compilador incluido en Windows).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;

namespace Netto
{
    /// <summary>Una carpeta concreta cuyo contenido se puede borrar. La carpeta raíz nunca se borra.</summary>
    public class CleanRule
    {
        public string Root;
        /// <summary>Solo se tocan archivos creados y modificados hace más de este tiempo.</summary>
        public TimeSpan MinAge;
        public bool RemoveEmptyDirs;
        /// <summary>Si se indica, solo se tocan estos archivos de la raíz, sin entrar en subcarpetas.</summary>
        public string[] OnlyFiles;

        public CleanRule(string root, int minAgeDays, bool removeEmptyDirs)
        {
            Root = root;
            MinAge = TimeSpan.FromDays(minAgeDays);
            RemoveEmptyDirs = removeEmptyDirs;
        }
    }

    public class Category
    {
        public string Id;
        public string Name;
        public string Description;
        public bool NeedsAdmin;
        public bool SelectedByDefault;
        public bool IsRecycleBin;
        /// <summary>Si alguno de estos procesos está abierto, la categoría se omite.</summary>
        public string[] BlockingProcesses = new string[0];
        /// <summary>Servicio que se detiene durante la limpieza y se vuelve a iniciar después.</summary>
        public string ServiceToPause;
        public List<CleanRule> Rules = new List<CleanRule>();
    }

    public class FoundFile
    {
        public string Path;
        public long Size;
        public CleanRule Rule;
    }

    public class FoundDir
    {
        public string Path;
        public CleanRule Rule;
    }

    public class ScanResult
    {
        public List<FoundFile> Files = new List<FoundFile>();
        public List<FoundDir> Dirs = new List<FoundDir>();
        public long Bytes;
        public long Count;
        public int Unreadable;
    }

    public class CleanResult
    {
        public long Bytes;
        public long Deleted;
        public long Skipped;
        /// <summary>Motivo por el que se omitió la categoría entera, o null.</summary>
        public string Blocked;
    }

    public static class Safety
    {
        static readonly Environment.SpecialFolder[] Protected =
        {
            Environment.SpecialFolder.Windows,
            Environment.SpecialFolder.System,
            Environment.SpecialFolder.SystemX86,
            Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonApplicationData,
            Environment.SpecialFolder.UserProfile,
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.ApplicationData
        };

        static readonly Environment.SpecialFolder[] Personal =
        {
            Environment.SpecialFolder.DesktopDirectory,
            Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolder.MyMusic,
            Environment.SpecialFolder.MyVideos
        };

        /// <summary>
        /// Una raíz es válida si es una ruta local absoluta que no es, ni contiene, una carpeta
        /// protegida, y que tampoco está dentro de las carpetas personales del usuario.
        /// </summary>
        public static bool IsSafeRoot(string root)
        {
            if (string.IsNullOrWhiteSpace(root) || root.Length < 4) return false;
            if (root[1] != ':' || root[2] != '\\') return false;

            string full;
            try { full = Path.GetFullPath(root); }
            catch (Exception) { return false; }
            if (full.TrimEnd('\\').Length < 4) return false;

            foreach (var folder in Protected.Concat(Personal))
            {
                string p = Environment.GetFolderPath(folder);
                if (p.Length > 0 && IsSameOrInside(p, full)) return false;
            }
            foreach (var folder in Personal)
            {
                string p = Environment.GetFolderPath(folder);
                if (p.Length > 0 && IsSameOrInside(full, p)) return false;
            }
            return true;
        }

        public static bool IsSameOrInside(string path, string parent)
        {
            string a = Path.GetFullPath(path).TrimEnd('\\') + "\\";
            string b = Path.GetFullPath(parent).TrimEnd('\\') + "\\";
            return a.StartsWith(b, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsReparsePoint(string path)
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }

        /// <summary>Comprueba que ningún tramo entre la raíz y la ruta sea un enlace o unión NTFS.</summary>
        public static bool HasNoLinks(string path, string root)
        {
            if (!IsSameOrInside(path, root)) return false;
            string stop = Path.GetFullPath(root).TrimEnd('\\');
            string current = Path.GetFullPath(path).TrimEnd('\\');
            while (true)
            {
                if (IsReparsePoint(current)) return false;
                if (current.Length <= stop.Length) return true;
                current = Path.GetDirectoryName(current);
            }
        }

        public static bool IsAdmin()
        {
            using (var id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public static class Cleaner
    {
        static bool OldEnough(FileSystemInfo info, TimeSpan minAge)
        {
            if (minAge <= TimeSpan.Zero) return true;
            DateTime limit = DateTime.UtcNow - minAge;
            // También cuenta la creación: un archivo recién descomprimido puede conservar una fecha antigua.
            return info.LastWriteTimeUtc < limit && info.CreationTimeUtc < limit;
        }

        static bool IsExpected(Exception ex)
        {
            return ex is IOException || ex is UnauthorizedAccessException
                || ex is System.Security.SecurityException;
        }

        /// <summary>Solo lee: nunca modifica nada.</summary>
        public static ScanResult Scan(Category category, CancellationToken ct)
        {
            var result = new ScanResult();
            if (category.IsRecycleBin)
            {
                RecycleBin.Query(out result.Bytes, out result.Count);
                return result;
            }

            foreach (var rule in category.Rules)
            {
                if (!Safety.IsSafeRoot(rule.Root) || !Directory.Exists(rule.Root)) continue;
                var pending = new Stack<DirectoryInfo>();
                pending.Push(new DirectoryInfo(rule.Root));

                while (pending.Count > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    var dir = pending.Pop();
                    FileSystemInfo[] entries;
                    try
                    {
                        if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        entries = dir.GetFileSystemInfos();
                    }
                    catch (Exception ex)
                    {
                        if (!IsExpected(ex)) throw;
                        result.Unreadable++;
                        continue;
                    }

                    foreach (var entry in entries)
                    {
                        try
                        {
                            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            var sub = entry as DirectoryInfo;
                            if (rule.OnlyFiles != null && (sub != null
                                || !rule.OnlyFiles.Contains(entry.Name, StringComparer.OrdinalIgnoreCase))) continue;
                            if (sub != null)
                            {
                                pending.Push(sub);
                                if (rule.RemoveEmptyDirs && OldEnough(sub, rule.MinAge))
                                    result.Dirs.Add(new FoundDir { Path = sub.FullName, Rule = rule });
                                continue;
                            }
                            if (!OldEnough(entry, rule.MinAge)) continue;
                            long size = ((FileInfo)entry).Length;
                            result.Files.Add(new FoundFile { Path = entry.FullName, Size = size, Rule = rule });
                            result.Bytes += size;
                            result.Count++;
                        }
                        catch (Exception ex)
                        {
                            if (!IsExpected(ex)) throw;
                            result.Unreadable++;
                        }
                    }
                }
            }
            return result;
        }

        /// <summary>Borra únicamente lo que encontró el análisis, volviendo a comprobar cada archivo.</summary>
        public static CleanResult Clean(Category category, ScanResult scan, CancellationToken ct, Action<long> onFreed)
        {
            var result = new CleanResult();

            foreach (string name in category.BlockingProcesses)
            {
                var running = Process.GetProcessesByName(name);
                foreach (var p in running) p.Dispose();
                if (running.Length > 0)
                {
                    result.Blocked = "Omitido: el navegador está abierto o en segundo plano. Ciérralo del todo y repite.";
                    return result;
                }
            }

            if (category.IsRecycleBin)
            {
                if (scan.Count == 0) return result;
                if (RecycleBin.Empty())
                {
                    result.Bytes = scan.Bytes;
                    result.Deleted = scan.Count;
                    if (onFreed != null) onFreed(scan.Bytes);
                }
                else result.Blocked = "Windows no pudo vaciar la papelera.";
                return result;
            }

            if (category.ServiceToPause == null)
            {
                DeleteFound(scan, result, ct, onFreed);
                return result;
            }

            if (WindowsUpdate.RestartPending())
            {
                result.Blocked = "Omitido: hay una actualización pendiente de reiniciar.";
                return result;
            }
            using (var service = new ServiceController(category.ServiceToPause))
            {
                bool stoppedByUs = false;
                try
                {
                    if (service.Status != ServiceControllerStatus.Stopped)
                    {
                        service.Stop();
                        stoppedByUs = true;
                        service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
                    }
                    DeleteFound(scan, result, ct, onFreed);
                }
                catch (InvalidOperationException)
                {
                    result.Blocked = "Omitido: no se pudo detener Windows Update.";
                }
                catch (System.ServiceProcess.TimeoutException)
                {
                    result.Blocked = "Omitido: Windows Update está ocupado.";
                }
                finally
                {
                    if (stoppedByUs) TryRestart(service);
                }
            }
            return result;
        }

        static void TryRestart(ServiceController service)
        {
            try
            {
                service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
                service.Start();
            }
            catch (InvalidOperationException) { /* ya iniciado; Windows también lo arranca a demanda */ }
            catch (System.ServiceProcess.TimeoutException) { }
        }

        static void DeleteFound(ScanResult scan, CleanResult result, CancellationToken ct, Action<long> onFreed)
        {
            foreach (var file in scan.Files)
            {
                if (ct.IsCancellationRequested) return;
                long freed;
                if (TryDeleteFile(file, out freed))
                {
                    result.Deleted++;
                    result.Bytes += freed;
                    if (onFreed != null) onFreed(freed);
                }
                else result.Skipped++;
            }

            // De la más profunda a la más superficial. Directory.Delete sin recursividad
            // falla si queda algo dentro, así que nunca arrastra contenido.
            foreach (var dir in scan.Dirs.OrderByDescending(d => d.Path.Length))
            {
                if (ct.IsCancellationRequested) return;
                try
                {
                    if (Safety.IsSafeRoot(dir.Rule.Root) && Safety.HasNoLinks(dir.Path, dir.Rule.Root))
                        Directory.Delete(dir.Path, false);
                }
                catch (Exception ex) { if (!IsExpected(ex)) throw; }
            }
        }

        static bool TryDeleteFile(FoundFile file, out long freed)
        {
            freed = 0;
            try
            {
                if (!Safety.IsSafeRoot(file.Rule.Root) || !Safety.HasNoLinks(file.Path, file.Rule.Root)) return false;
                var info = new FileInfo(file.Path);
                if (!info.Exists || !OldEnough(info, file.Rule.MinAge)) return false;
                long size = info.Length;
                if (info.IsReadOnly) info.IsReadOnly = false;
                info.Delete();
                freed = size;
                return true;
            }
            catch (Exception ex)
            {
                if (!IsExpected(ex)) throw;
                return false; // En uso o sin permiso: se deja como está.
            }
        }
    }

    static class WindowsUpdate
    {
        public static bool RestartPending()
        {
            using (var key = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"))
                return key != null;
        }
    }

    static class RecycleBin
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHQueryRecycleBinW(string root, IntPtr info);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHEmptyRecycleBinW(IntPtr hwnd, string root, uint flags);

        public static void Query(out long bytes, out long count)
        {
            // SHQUERYRBINFO tiene distinta alineación en 32 y 64 bits, por eso se lee a mano.
            int first = IntPtr.Size == 8 ? 8 : 4;
            int total = first + 16;
            bytes = 0;
            count = 0;
            IntPtr buffer = Marshal.AllocHGlobal(total);
            try
            {
                for (int i = 0; i < total; i++) Marshal.WriteByte(buffer, i, 0);
                Marshal.WriteInt32(buffer, total);
                if (SHQueryRecycleBinW(null, buffer) != 0) return;
                bytes = Marshal.ReadInt64(buffer, first);
                count = Marshal.ReadInt64(buffer, first + 8);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        public static bool Empty()
        {
            const uint NoConfirmation = 1, NoProgress = 2, NoSound = 4;
            return SHEmptyRecycleBinW(IntPtr.Zero, null, NoConfirmation | NoProgress | NoSound) == 0;
        }
    }

    public static class Format
    {
        public static string Bytes(long bytes)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double value = bytes;
            int unit = 0;
            while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
            return value.ToString(unit < 2 || value >= 100 ? "N0" : "N1") + " " + units[unit];
        }
    }
}
