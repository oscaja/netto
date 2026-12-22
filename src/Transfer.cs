// Copia de aplicaciones y controladores para formatear o cambiar de equipo, y mapa del disco.
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Netto
{
    public class TransferResult
    {
        public string Folder;
        public int Apps, Drivers;
        /// <summary>Lo que no se ha podido guardar.</summary>
        public List<string> Problems = new List<string>();
    }

    public static class Transfer
    {
        public const string AppsFile = "aplicaciones.json", DriversFolder = "drivers", ModelFile = "equipo.txt", ProgramsFile = "programas.txt";
        public const long SpaceNeeded = 6L << 30;

        static string PnpUtil { get { return Path.Combine(Environment.SystemDirectory, "pnputil.exe"); } }

        public static string NewFolder(string parent, DateTime today)
        {
            string name = Path.Combine(parent, "Netto-copia-" + today.ToString("yyyy-MM-dd")), folder = name;
            for (int i = 2; Directory.Exists(folder) || File.Exists(folder); i++) folder = name + "-" + i;
            Directory.CreateDirectory(folder);
            return folder;
        }

        public static string Model()
        {
            return string.Join("", Computer.Query(@"root\cimv2", "Win32_ComputerSystem", "Manufacturer", "Model")
                .Select(c => (Convert.ToString(c["Manufacturer"]).Trim() + " " + Convert.ToString(c["Model"]).Trim()).Trim()));
        }

        /// <summary>Guarda cada parte por separado: si una falla, las demás se conservan.</summary>
        public static TransferResult Save(string parent, Action<string> report, CancellationToken ct)
        {
            var result = new TransferResult { Folder = NewFolder(parent, DateTime.Today) };
            File.WriteAllText(Path.Combine(result.Folder, ModelFile), Model(), Encoding.UTF8);
            File.WriteAllLines(Path.Combine(result.Folder, ProgramsFile),
                InstalledProgram.List().Select(p => (p.Name + "  " + p.Version).Trim()).Distinct().OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase), Encoding.UTF8);

            report("Guardando la lista de aplicaciones…");
            try
            {
                string file = Path.Combine(result.Folder, AppsFile);
                Winget.Export(file, ct);
                int skipped;
                result.Apps = ReadApps(File.ReadAllText(file), out skipped).Count;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { result.Problems.Add("aplicaciones (" + ex.Message.TrimEnd('.') + ")"); }

            report("Guardando los controladores. Puede tardar varios minutos…");
            string drivers = Path.Combine(result.Folder, DriversFolder);
            Directory.CreateDirectory(drivers);
            string output;
            int code = Command.Run(PnpUtil, "/export-driver * \"" + drivers + "\"", null, ct, out output);
            result.Drivers = Directory.GetDirectories(drivers).Length;
            if (code != 0 || result.Drivers == 0) result.Problems.Add("todos los controladores (código " + code + ")");
            return result;
        }

        /// <summary>Lee un archivo de "winget export". Los identificadores no válidos y los de otros orígenes se descartan.</summary>
        public static List<AppEntry> ReadApps(string json, out int skipped)
        {
            skipped = 0;
            var apps = new List<AppEntry>();
            var known = AppCatalog.Create().GroupBy(a => a.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            object parsed;
            try { parsed = new JavaScriptSerializer { MaxJsonLength = 10 << 20 }.DeserializeObject(json); }
            catch (ArgumentException) { throw new InvalidDataException("El archivo no es una lista de aplicaciones."); }
            catch (InvalidOperationException) { throw new InvalidDataException("El archivo no es una lista de aplicaciones."); }
            var sources = Field(parsed, "Sources") as IEnumerable;
            if (sources == null) throw new InvalidDataException("El archivo no es una lista de aplicaciones.");
            foreach (object source in sources)
            {
                bool official = Field(Field(source, "SourceDetails"), "Name") as string == "winget";
                foreach (object package in Field(source, "Packages") as IEnumerable ?? new object[0])
                {
                    string id = Field(package, "PackageIdentifier") as string;
                    if (!official || !Winget.IsValidId(id)) { skipped++; continue; }
                    if (apps.Any(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase))) continue;
                    AppEntry app;
                    known.TryGetValue(id, out app);
                    apps.Add(new AppEntry { Group = "De tu copia", Id = id, Name = app != null ? app.Name : id, Detail = app != null ? app.Detail : "" });
                }
            }
            return apps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        static object Field(object item, string name)
        {
            var fields = item as Dictionary<string, object>;
            object value;
            return fields != null && fields.TryGetValue(name, out value) ? value : null;
        }

        /// <summary>Acepta la carpeta de la copia o la de los controladores. Devuelve null si no los contiene.</summary>
        public static string FindDrivers(string folder)
        {
            string inside = Path.Combine(folder, DriversFolder);
            if (Directory.Exists(inside)) folder = inside;
            bool any = Directory.EnumerateFiles(folder, "*.inf").Any()
                || Directory.EnumerateDirectories(folder).Any(d => Directory.EnumerateFiles(d, "*.inf").Any());
            return any ? folder : null;
        }

        /// <summary>Modelo del equipo donde se hizo la copia, o null si no consta.</summary>
        public static string SavedModel(string drivers)
        {
            foreach (string folder in new[] { drivers, Path.GetDirectoryName(drivers) })
            {
                string file = folder == null ? null : Path.Combine(folder, ModelFile);
                if (file != null && File.Exists(file)) return File.ReadAllText(file).Trim();
            }
            return null;
        }

        /// <summary>pnputil solo instala los que corresponden a dispositivos presentes, y Windows comprueba su firma.</summary>
        public static ProcessStartInfo RestoreDrivers(string drivers)
        {
            return new ProcessStartInfo(PnpUtil, "/add-driver \"" + drivers.TrimEnd('\\') + "\\*.inf\" /subdirs /install") { UseShellExecute = true, Verb = "runas" };
        }

        public static string DescribeRestore(int code)
        {
            return code == 0 ? "Controladores instalados." : code == 3010 || code == 1641 ? "Controladores instalados. Reinicia el equipo para terminar."
                : code == 259 ? "No había nada que instalar: ya tienes estos controladores o versiones más nuevas." : "Windows no ha podido instalar todos los controladores (código " + code + ").";
        }
    }

    // ---------- Mapa del disco ----------

    public class FolderSize
    {
        public string Path, Name;
        public FolderSize Parent;
        public List<FolderSize> Folders = new List<FolderSize>();
        /// <summary>Lo que suman los archivos de la propia carpeta.</summary>
        public long OwnBytes, OwnFiles;
        public long Bytes, Files;
        public bool Unreadable;
    }

    /// <summary>Mide carpetas. Solo lee: no abre ni cambia ningún archivo.</summary>
    public class DiskMap
    {
        // Archivos que solo están en la nube: no ocupan sitio en el disco.
        const FileAttributes CloudOnly = FileAttributes.Offline | (FileAttributes)0x00040000 | (FileAttributes)0x00400000;

        int pending, read, unreadable;
        public int Read { get { return Volatile.Read(ref read); } }
        public int Unreadable { get { return Volatile.Read(ref unreadable); } }

        public FolderSize Scan(string root, CancellationToken ct)
        {
            var top = new FolderSize { Path = root, Name = root };
            pending = 1;
            using (var queue = new BlockingCollection<FolderSize>(new ConcurrentStack<FolderSize>()))
            {
                queue.Add(top);
                var workers = Enumerable.Range(0, Math.Min(4, Environment.ProcessorCount)).Select(i => Task.Factory.StartNew(() =>
                {
                    foreach (var folder in queue.GetConsumingEnumerable())
                    {
                        // Al cancelar se vacía la cola sin leer más.
                        if (!ct.IsCancellationRequested)
                        {
                            Measure(folder);
                            Interlocked.Increment(ref read);
                            Interlocked.Add(ref pending, folder.Folders.Count);
                            foreach (var child in folder.Folders) queue.Add(child);
                        }
                        if (Interlocked.Decrement(ref pending) == 0) queue.CompleteAdding();
                    }
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
                Task.WaitAll(workers);
            }
            ct.ThrowIfCancellationRequested();
            if (top.Unreadable) throw new UnauthorizedAccessException("No hay permiso para leer esa carpeta.");
            Add(top);
            return top;
        }

        void Measure(FolderSize folder)
        {
            try
            {
                foreach (var entry in new DirectoryInfo(folder.Path).EnumerateFileSystemInfos())
                {
                    if (entry is DirectoryInfo)
                    {
                        // Los enlaces llevan a otra carpeta: se contaría dos veces. Las de OneDrive también son
                        // puntos de análisis, pero sus archivos sí están aquí.
                        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0 && Links.IsLink(entry.FullName)) continue;
                        folder.Folders.Add(new FolderSize { Path = entry.FullName, Name = entry.Name, Parent = folder });
                        continue;
                    }
                    folder.OwnFiles++;
                    if ((entry.Attributes & CloudOnly) == 0) folder.OwnBytes += ((FileInfo)entry).Length;
                }
            }
            catch (IOException) { Fail(folder); }
            catch (UnauthorizedAccessException) { Fail(folder); }
        }

        void Fail(FolderSize folder)
        {
            folder.Unreadable = true;
            Interlocked.Increment(ref unreadable);
        }

        /// <summary>Suma de abajo arriba, sin recursión: hay árboles muy profundos.</summary>
        static void Add(FolderSize top)
        {
            var order = new List<FolderSize> { top };
            for (int i = 0; i < order.Count; i++) order.AddRange(order[i].Folders);
            for (int i = order.Count - 1; i >= 0; i--)
            {
                var f = order[i];
                f.Bytes = f.OwnBytes + f.Folders.Sum(c => c.Bytes);
                f.Files = f.OwnFiles + f.Folders.Sum(c => c.Files);
            }
        }
    }

    static class Links
    {
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode, Pack = 4)]
        struct FindData
        {
            public uint Attributes;
            public long Created, Accessed, Written;
            public uint SizeHigh, SizeLow, Tag, Reserved;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 14)] public string ShortName;
        }
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        static extern IntPtr FindFirstFileW(string path, out FindData data);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool FindClose(IntPtr handle);

        /// <summary>Unión o enlace simbólico (la etiqueta sustituye al nombre). Ante la duda, sí.</summary>
        public static bool IsLink(string path)
        {
            FindData data;
            IntPtr handle = FindFirstFileW(path, out data);
            if (handle == new IntPtr(-1)) return true;
            FindClose(handle);
            return (data.Tag & 0x20000000) != 0;
        }
    }
}
