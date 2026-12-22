// Consulta, instalación y actualización de programas mediante winget, el gestor de paquetes de Windows.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Netto
{
    public class AvailableUpdate
    {
        public string Name;
        public string Id;
        public string Current;
        public string Available;
        /// <summary>winget no lo incluye al actualizar todo: hay que pedirlo de forma expresa.</summary>
        public bool Explicit;
        /// <summary>winget no sabe qué versión hay instalada, así que puede ofrecer una que ya se tiene.</summary>
        public bool UnknownVersion { get { return Current != null && !Current.Any(char.IsDigit); } }
        /// <summary>No se marca con las demás.</summary>
        public bool OnlyByHand { get { return Explicit || UnknownVersion; } }
    }

    public static class Winget
    {
        // Los identificadores acaban en una línea de órdenes, así que se validan de forma estricta.
        static readonly Regex ValidId = new Regex(@"^[\p{L}\p{N}_+\-]+(\.[\p{L}\p{N}_+\-]+)+\z");

        /// <summary>Hay una instalación o actualización en marcha. Solo se usa desde el hilo de la ventana.</summary>
        public static bool Busy;

        /// <summary>
        /// Lee nombre, identificador y versión de las tablas de "winget search" y "winget list".
        /// Las demás columnas varían y no se usan.
        /// </summary>
        public static List<AppEntry> ParseApps(string output)
        {
            var result = new List<AppEntry>();
            var lines = output.Replace("\r\n", "\n").Split('\n').Select(l => l.Substring(l.LastIndexOf('\r') + 1).TrimEnd()).ToList();
            int[] c = null;
            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i];
                if (line.Length >= 10 && line.All(ch => ch == '-') && i > 0)
                {
                    var starts = Regex.Matches(lines[i - 1], @"\S+").Cast<Match>().Select(m => m.Index).ToArray();
                    c = starts.Length >= 3 ? starts : null;
                    continue;
                }
                if (line.Length == 0) c = null;
                if (c == null) continue;

                string name = null, id = null, version = null;
                if (line.Length > c[2] && line[c[1] - 1] == ' ' && line[c[1]] != ' ' && line[c[2] - 1] == ' ' && line[c[2]] != ' ')
                {
                    int end = c.Length > 3 ? Math.Min(c[3], line.Length) : line.Length;
                    name = line.Substring(0, c[1]).Trim();
                    id = line.Substring(c[1], c[2] - c[1]).Trim();
                    version = line.Substring(c[2], end - c[2]).Trim();
                }
                if (!IsValidId(id))
                {
                    // Nombres con caracteres anchos: las columnas no coinciden, se separa por espacios.
                    var m = Regex.Match(line, @"^(.+?)\s{2,}(\S+)\s+(\S+)(\s|$)");
                    if (!m.Success || !IsValidId(m.Groups[2].Value)) continue;
                    name = m.Groups[1].Value.Trim();
                    id = m.Groups[2].Value;
                    version = m.Groups[3].Value;
                }
                if (name.Length > 0 && !result.Any(r => r.Id == id))
                    result.Add(new AppEntry { Group = "Resultados de winget", Name = name, Id = id, Detail = id + "  " + version });
            }
            return result;
        }

        /// <summary>El texto va entre comillas en la línea de órdenes: se quita lo que podría cerrarlas.</summary>
        public static string CleanQuery(string text)
        {
            return new string((text ?? "").Where(ch => ch != '"' && ch != '\\' && !char.IsControl(ch)).ToArray()).Trim().TrimStart('-').Trim();
        }

        public static List<AppEntry> Search(string text, CancellationToken ct)
        {
            string output;
            int code = Run("search --query \"" + CleanQuery(text) + "\" --source winget --disable-interactivity", ct, out output);
            var found = ParseApps(output);
            if (code != 0 && code != NoneFound && found.Count == 0) throw new InvalidOperationException(Describe(code));
            return found;
        }

        public static HashSet<string> InstalledIds(CancellationToken ct)
        {
            string output;
            int code = Run("list --source winget --disable-interactivity", ct, out output);
            var found = ParseApps(output);
            if (code != 0 && code != NoneFound && found.Count == 0) throw new InvalidOperationException(Describe(code));
            return new HashSet<string>(found.Select(a => a.Id), StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// "winget list" no asocia los programas que también están en Microsoft Store. Para la lista propuesta
        /// se compara el nombre con el que registra Windows: igual, o seguido de una versión o un paréntesis.
        /// </summary>
        public static bool MatchesInstalledName(string app, string displayName)
        {
            return Regex.IsMatch(displayName, "^" + Regex.Escape(app) + @"(\s+[\d(v].*)?$", RegexOptions.IgnoreCase);
        }

        public static string InstallArguments(string id)
        {
            if (!IsValidId(id)) throw new ArgumentException("Identificador no válido.");
            return "install --id \"" + id + "\" --exact --source winget --silent --no-upgrade --disable-interactivity --accept-package-agreements";
        }

        /// <summary>No se puede cancelar a medias, igual que Upgrade.</summary>
        public static int Install(string id)
        {
            string output;
            return Run(InstallArguments(id), CancellationToken.None, out output);
        }

        const int AlreadyInstalled = unchecked((int)0x8A150061);

        public static bool IsInstalledAfter(int code) { return Succeeded(code) || code == AlreadyInstalled; }

        public static string DescribeInstall(int code)
        {
            if (code == 0) return "Instalada";
            if (code == AlreadyInstalled) return "Ya estaba instalada";
            if (Succeeded(code)) return "Instalada. Reinicia el equipo para terminar";
            return Describe(code);
        }

        public static string FindExe()
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Microsoft\WindowsApps\winget.exe");
            return File.Exists(path) ? path : null;
        }

        public static bool IsValidId(string id) { return id != null && ValidId.IsMatch(id); }

        /// <summary>
        /// Lee las tablas de "winget upgrade". Los títulos cambian con el idioma, por lo que solo se usan
        /// sus posiciones. Las filas que no encajan (nombres con caracteres anchos) se leen desde el final.
        /// </summary>
        public static List<AvailableUpdate> Parse(string output, out int unreadable)
        {
            var result = new List<AvailableUpdate>();
            unreadable = 0;
            // El indicador de progreso se redibuja con retornos de carro sueltos.
            var lines = output.Replace("\r\n", "\n").Split('\n').Select(l => l.Substring(l.LastIndexOf('\r') + 1).TrimEnd()).ToList();
            int[] columns = null;
            int tables = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i];
                if (line.Length >= 10 && line.All(c => c == '-') && i > 0)
                {
                    var starts = Regex.Matches(lines[i - 1], @"\S+").Cast<Match>().Select(m => m.Index).ToArray();
                    columns = starts.Length == 4 || starts.Length == 5 ? starts : null;
                    tables++;
                    continue;
                }
                if (line.Length == 0) { columns = null; continue; }
                if (columns == null) continue;
                var row = ByPosition(line, columns) ?? FromEnd(line, columns.Length == 5);
                if (row == null)
                {
                    if (line.Contains("…")) unreadable++; // identificador recortado
                    continue;
                }
                row.Explicit = tables > 1;
                if (!result.Any(r => r.Id == row.Id)) result.Add(row);
            }
            return result;
        }

        static AvailableUpdate Make(string name, string id, string current, string available)
        {
            if (name.Length == 0 || current.Length == 0 || !IsValidId(id) || !available.Any(char.IsDigit) || available.Contains(' ')) return null;
            return new AvailableUpdate { Name = name, Id = id, Current = current, Available = available };
        }

        static AvailableUpdate ByPosition(string line, int[] c)
        {
            if (line.Length <= c[3]) return null;
            for (int i = 1; i < 4; i++) if (line[c[i] - 1] != ' ' || line[c[i]] == ' ') return null;
            int end = c.Length == 5 ? Math.Min(c[4], line.Length) : line.Length;
            return Make(line.Substring(0, c[1]).Trim(), line.Substring(c[1], c[2] - c[1]).Trim(),
                line.Substring(c[2], c[3] - c[2]).Trim(), line.Substring(c[3], end - c[3]).Trim());
        }

        static AvailableUpdate FromEnd(string line, bool hasSource)
        {
            var m = Regex.Match(line, @"^(.+?)\s+(\S+)\s+((?:[<>] )?\S+)\s+(\S+)" + (hasSource ? @"\s+\S+$" : "$"));
            return m.Success ? Make(m.Groups[1].Value.Trim(), m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value) : null;
        }

        static int Run(string arguments, CancellationToken ct, out string output)
        {
            string exe = FindExe();
            if (exe == null) throw new FileNotFoundException("winget no está instalado.");
            return Command.Run(exe, arguments, Encoding.UTF8, ct, out output);
        }

        /// <summary>Guarda los identificadores de lo instalado que winget sabe volver a instalar.</summary>
        public static void Export(string file, CancellationToken ct)
        {
            string output;
            int code = Run("export --output \"" + file + "\" --source winget --disable-interactivity", ct, out output);
            if (!File.Exists(file)) throw new InvalidOperationException(Describe(code));
        }

        public static List<AvailableUpdate> List(CancellationToken ct, out int unreadable)
        {
            string output;
            int code = Run("upgrade --include-unknown --source winget --disable-interactivity", ct, out output);
            var found = Parse(output, out unreadable);
            if (code != 0 && found.Count == 0 && code != NotApplicable && code != NoneFound)
                throw new InvalidOperationException(Explain(code));
            return found;
        }

        const int NotApplicable = unchecked((int)0x8A15002B);
        const int NoneFound = unchecked((int)0x8A150014);

        public static string UpgradeArguments(string id)
        {
            if (!IsValidId(id)) throw new ArgumentException("Identificador no válido.");
            return "upgrade --id \"" + id + "\" --exact --include-unknown --source winget --silent --disable-interactivity --accept-package-agreements";
        }

        /// <summary>No se puede cancelar a medias: interrumpir un instalador puede dejar el programa roto.</summary>
        public static int Upgrade(string id)
        {
            string output;
            return Run(UpgradeArguments(id), CancellationToken.None, out output);
        }

        public static bool Succeeded(int code) { return code == 0 || code == unchecked((int)0x8A150109); }

        /// <summary>winget no puede actualizar este programa: el instalador es de otro tipo o no admite actualizar.</summary>
        public static bool RetryIsUseless(int code)
        {
            return code == unchecked((int)0x8A15008E) || code == unchecked((int)0x8A150114);
        }

        /// <summary>Como Explain, pero pide a winget la descripción de los códigos que Netto no conoce.</summary>
        public static string Describe(int code)
        {
            string known = Explain(code);
            if (!known.StartsWith("Error 0x")) return known;
            try
            {
                string output;
                Run("error 0x" + code.ToString("X8") + " --disable-interactivity", CancellationToken.None, out output);
                // Primera línea: código y nombre interno. Segunda: descripción en el idioma del usuario.
                var lines = output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
                return lines.Length > 1 ? lines[1] + " (" + code.ToString("X8") + ")" : known;
            }
            catch (IOException) { return known; }
            catch (Win32Exception) { return known; }
        }

        public static string Summary(int done, int manual, int failed)
        {
            return done + (done == 1 ? " actualizado." : " actualizados.")
                + (manual > 0 ? " " + manual + " no se " + (manual == 1 ? "puede" : "pueden") + " actualizar con winget: mira qué hacer en Estado." : "")
                + (failed > 0 ? " " + failed + " con errores: mira la columna Estado." : "");
        }

        public static string Explain(int code)
        {
            switch (unchecked((uint)code))
            {
                case 0: return "Actualizado";
                case 0x8A150109: return "Actualizado. Reinicia el equipo para terminar";
                case 0x8A150101: return "Está abierto. Ciérralo y repite";
                case 0x8A150103: return "Archivos en uso. Cierra el programa y repite";
                case 0x8A15010A: return "Reinicia el equipo y repite";
                case 0x8A15010B: return "El equipo se va a reiniciar";
                case 0x8A15010C: return "Instalación cancelada";
                case 0x8A15002B: return "No hay una actualización aplicable";
                case 0x8A15008E: return "Cambia de instalador: desinstálalo en Programas e instala la versión nueva";
                case 0x8A150114: return "winget no puede actualizarlo: hazlo desde el propio programa";
                case 0x8A150011: return "Detenido: el instalador no coincide con el publicado";
                default: return "Error 0x" + code.ToString("X8");
            }
        }
    }

    public class UpdateRow : INotifyPropertyChanged
    {
        public readonly AvailableUpdate Update;
        bool selected;
        string state;
        public UpdateRow(AvailableUpdate update)
        {
            Update = update;
            state = update.UnknownVersion ? "winget no sabe qué versión tienes: puede que ya sea esta" : update.Explicit ? "Solo si lo marcas a mano" : "";
        }
        public event PropertyChangedEventHandler PropertyChanged;
        void Changed(string name) { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(name)); }
        public string Path { get { return Update.Name; } }
        public string Name { get { return Update.Name; } }
        public string Current { get { return Update.Current; } }
        public string Available { get { return Update.Available; } }
        public bool Done;
        public bool RetryIsUseless;
        public bool Selected { get { return selected; } set { selected = value && !Done && !RetryIsUseless; Changed("Selected"); } }
        public string State { get { return state; } set { state = value; Changed("State"); } }
    }

    public class InstallRow : INotifyPropertyChanged
    {
        public readonly AppEntry Entry;
        bool selected, installed;
        string state = "";
        public InstallRow(AppEntry entry) { Entry = entry; }
        public event PropertyChangedEventHandler PropertyChanged;
        void Changed(string name) { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(name)); }
        public string Group { get { return Entry.Group; } }
        public string Name { get { return Entry.Name; } }
        public string Detail { get { return Entry.Detail; } }
        public bool CanSelect { get { return !installed; } }
        public bool Selected { get { return selected; } set { selected = value && !installed; Changed("Selected"); } }
        public string State { get { return state; } set { state = value; Changed("State"); } }
        public bool Installed
        {
            get { return installed; }
            set
            {
                installed = value;
                if (value) { Selected = false; State = "Ya instalada"; }
                Changed("CanSelect");
            }
        }
    }
}
