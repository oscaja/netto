// Actualización de programas mediante winget, el gestor de paquetes de Windows.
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
    }

    public static class Winget
    {
        // Los identificadores acaban en una línea de órdenes, así que se validan de forma estricta.
        static readonly Regex ValidId = new Regex(@"^[\p{L}\p{N}_+\-]+(\.[\p{L}\p{N}_+\-]+)+$");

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
            var info = new ProcessStartInfo(exe, arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
            };
            using (var process = Process.Start(info))
            using (ct.Register(() =>
            {
                try { process.Kill(); }
                catch (InvalidOperationException) { }
                catch (Win32Exception) { }
            }))
            {
                output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                ct.ThrowIfCancellationRequested();
                return process.ExitCode;
            }
        }

        public static List<AvailableUpdate> List(CancellationToken ct, out int unreadable)
        {
            string output;
            int code = Run("upgrade --source winget --disable-interactivity", ct, out output);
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
            return "upgrade --id \"" + id + "\" --exact --source winget --silent --disable-interactivity --accept-package-agreements";
        }

        /// <summary>No se puede cancelar a medias: interrumpir un instalador puede dejar el programa roto.</summary>
        public static int Upgrade(string id)
        {
            string output;
            return Run(UpgradeArguments(id), CancellationToken.None, out output);
        }

        public static bool Succeeded(int code) { return code == 0 || code == unchecked((int)0x8A150109); }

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
                case 0x8A150011: return "Detenido: el instalador no coincide con el publicado";
                default: return "Error 0x" + code.ToString("X8");
            }
        }
    }
}
