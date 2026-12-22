// Pruebas del motor. Solo trabajan dentro de una carpeta propia creada en %TEMP%.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Netto;

static class Tests
{
    static int failures;

    static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "  ok    " : "  FALLO ") + name);
        if (!ok) failures++;
    }

    static string Make(string path, int ageDays)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, "0123456789");
        Age(path, ageDays);
        return path;
    }

    static void Age(string file, int days)
    {
        File.SetCreationTimeUtc(file, DateTime.UtcNow.AddDays(-days));
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-days));
    }

    static int Main()
    {
        string sandbox = Path.Combine(Path.GetTempPath(), "netto-tests-" + Guid.NewGuid().ToString("N"));
        string root = Path.Combine(sandbox, "root");
        string outside = Path.Combine(sandbox, "outside");
        string junction = Path.Combine(root, "junction");
        string swapped = Path.Combine(root, "swapped");
        Directory.CreateDirectory(root);
        try
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            foreach (string bad in new[] { null, "", "Temp", @"C:", @"C:\", @"\\server\share\x", @"C:\Windows\Temp\..", @"C:\Users",
                windows, profile, Path.Combine(windows, "System32"), docs + @"\algo" })
                Check(!Safety.IsSafeRoot(bad), "raíz rechazada: " + (bad == null ? "null" : bad.Replace(profile, "%USERPROFILE%")));
            Check(Safety.IsSafeRoot(Path.Combine(windows, "Temp")), "raíz aceptada: Windows\\Temp");
            Check(!Safety.IsSameOrInside(@"C:\a\bc", @"C:\a\b"), "prefijo parecido no cuenta como interior");
            Check(Catalog.Create().SelectMany(c => c.Rules).All(r => Safety.IsSafeRoot(r.Root)), "todo el catálogo usa raíces seguras");

            string old = Make(Path.Combine(root, @"a\old.tmp"), 30);
            string recent = Make(Path.Combine(root, @"b\new.tmp"), 0);
            string unpacked = Make(Path.Combine(root, @"b\unpacked.tmp"), 30);
            File.SetCreationTimeUtc(unpacked, DateTime.UtcNow);
            string readOnly = Make(Path.Combine(root, "readonly.tmp"), 30);
            File.SetAttributes(readOnly, FileAttributes.ReadOnly);
            string locked = Make(Path.Combine(root, "locked.tmp"), 30);
            string touched = Make(Path.Combine(root, "touched.tmp"), 30);
            string inSwapped = Make(Path.Combine(swapped, "victim.txt"), 30);
            string precious = Make(Path.Combine(outside, "precious.txt"), 30);
            string victim = Make(Path.Combine(outside, "victim.txt"), 30);
            MakeJunction(junction, outside);
            Directory.SetCreationTimeUtc(Path.Combine(root, "a"), DateTime.UtcNow.AddDays(-30));
            Directory.SetLastWriteTimeUtc(Path.Combine(root, "a"), DateTime.UtcNow.AddDays(-30));

            var category = new Category { Id = "t", Name = "t" };
            category.Rules.Add(new CleanRule(root, 7, true));
            var scan = Cleaner.Scan(category, CancellationToken.None);
            Check(scan.Count == 5 && scan.Bytes == 50, "el análisis cuenta solo lo antiguo (" + scan.Count + ")");
            Check(File.Exists(old), "el análisis no borra nada");
            Check(!scan.Files.Any(f => f.Path.StartsWith(junction)), "el análisis no sigue uniones NTFS");

            // Cambios entre el análisis y la limpieza.
            Age(touched, 0);
            string late = Make(Path.Combine(root, "late.tmp"), 30);
            Directory.Delete(swapped, true);
            MakeJunction(swapped, outside);

            CleanResult result;
            using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
                result = Cleaner.Clean(category, scan, CancellationToken.None, null);

            Check(result.Deleted == 2 && result.Bytes == 20 && result.Skipped == 3, "recuento de borrados y omitidos");
            Check(!File.Exists(old) && !File.Exists(readOnly), "borra lo antiguo, también si es de solo lectura");
            Check(!Directory.Exists(Path.Combine(root, "a")), "borra la carpeta que queda vacía");
            Check(File.Exists(recent) && File.Exists(unpacked), "conserva lo reciente");
            Check(File.Exists(locked), "conserva lo que está en uso");
            Check(File.Exists(touched), "conserva lo modificado tras el análisis");
            Check(File.Exists(late), "conserva lo que no salía en el análisis");
            Check(File.Exists(precious) && File.Exists(victim), "no borra a través de una unión, ni cambiada a última hora");
            Check(Directory.Exists(root), "conserva la carpeta raíz");

            var guarded = new Category { Id = "g", Name = "g", BlockingProcesses = new[] { Process.GetCurrentProcess().ProcessName } };
            guarded.Rules.Add(new CleanRule(root, 0, false));
            var blocked = Cleaner.Clean(guarded, Cleaner.Scan(guarded, CancellationToken.None), CancellationToken.None, null);
            Check(blocked.Blocked != null && blocked.Deleted == 0 && File.Exists(recent), "omite la categoría si el programa está abierto");

            // Reglas de archivos concretos: historial y cookies.
            string prof = Path.Combine(sandbox, "profile");
            string history = Make(Path.Combine(prof, "History"), 0);
            string passwords = Make(Path.Combine(prof, "Login Data"), 0);
            string nested = Make(Path.Combine(prof, @"sub\History"), 0);
            var only = new Category { Id = "o", Name = "o" };
            only.Rules.Add(new CleanRule(prof, 0, false) { OnlyFiles = new[] { "History" } });
            Cleaner.Clean(only, Cleaner.Scan(only, CancellationToken.None), CancellationToken.None, null);
            Check(!File.Exists(history) && File.Exists(passwords) && File.Exists(nested), "historial: solo borra el archivo indicado");

            TestDuplicates(Path.Combine(sandbox, "dups"));
            TestCommands();
            TestWinget();
            if (Environment.GetEnvironmentVariable("NETTO_TEST_RECYCLE") == "1")
            {
                string trash = Make(Path.Combine(sandbox, "netto-prueba-papelera.txt"), 0);
                string keep = Make(Path.Combine(sandbox, "se-queda.txt"), 0);
                var gone = UserFiles.SendToRecycleBin(new[] { trash }, IntPtr.Zero);
                Check(gone.Count == 1 && !File.Exists(trash) && File.Exists(keep), "envía a la papelera solo lo pedido");
            }
        }
        finally
        {
            foreach (string link in new[] { junction, swapped })
                if (Directory.Exists(link) && Safety.IsReparsePoint(link)) Directory.Delete(link, false);
            Directory.Delete(sandbox, true);
        }
        Console.WriteLine(failures == 0 ? "Todo correcto." : failures + " fallos.");
        return failures == 0 ? 0 : 1;
    }

    static void TestDuplicates(string dir)
    {
        var a = new byte[200000];
        new Random(1).NextBytes(a);
        var b = (byte[])a.Clone();
        b[199999] ^= 1; // mismo tamaño y mismo principio, distinto final
        Directory.CreateDirectory(Path.Combine(dir, ".git"));
        File.WriteAllBytes(Path.Combine(dir, "1.bin"), a);
        File.WriteAllBytes(Path.Combine(dir, "2.bin"), a);
        File.WriteAllBytes(Path.Combine(dir, "3.bin"), b);
        File.WriteAllBytes(Path.Combine(dir, @".git\4.bin"), a);

        var files = UserFiles.Find(dir, 1000, CancellationToken.None);
        Make(Path.Combine(dir, @"visible\AppData\x\5.bin"), 0);
        Check(UserFiles.Find(Path.Combine(dir, "visible"), 1, CancellationToken.None).Count == 0, "la búsqueda salta AppData aunque no esté oculta");
        Check(UserFiles.BelongsToPrograms(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))
            && UserFiles.BelongsToPrograms(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles))
            && !UserFiles.BelongsToPrograms(@"D:\Fotos\AppData viejo"), "reconoce las carpetas de los programas");
        Check(files.Count == 3, "la búsqueda salta carpetas que empiezan por punto");
        var groups = UserFiles.FindDuplicates(files, CancellationToken.None);
        Check(groups.Count == 1 && groups[0].Count == 2, "duplicados: distingue archivos que solo cambian al final");
        File.WriteAllBytes(Path.Combine(dir, "a.dll"), a);
        File.WriteAllBytes(Path.Combine(dir, "b.DLL"), a);
        Check(UserFiles.FindDuplicates(UserFiles.Find(dir, 1000, CancellationToken.None), CancellationToken.None).Single().Count == 2,
            "duplicados: no ofrece bibliotecas de programas");
        var one = new[] { groups[0][0] };
        Check(UserFiles.SafeToRemove(groups[0], one).Count == 1, "duplicados: permite quitar una copia");
        Check(UserFiles.SafeToRemove(groups[0], groups[0]).Count == 0, "duplicados: nunca quita todas las copias");
        File.WriteAllBytes(groups[0][1].FullName, b);
        Check(UserFiles.SafeToRemove(groups[0], one).Count == 0, "duplicados: no borra si la copia conservada ha cambiado");
    }

    static void TestWinget()
    {
        int bad;
        string five = "\r   - \r   \\ \rNombre           Id                  Versión    Disponible Origen\r\n" + new string('-', 66) + "\r\n"
            + "Visor (x64) 1.2  Acme.Visor.2015+.x64 < 1.2.3    2.0.0      winget\r\n"
            + "2 actualizaciones disponibles.\r\n\r\nRequieren un destino explícito:\r\n"
            + "Nombre Id       Versión Disponible Origen\r\n" + new string('-', 41) + "\r\n"
            + "Studio Acme.Std 1.0     1.1        winget\r\n";
        var u = Winget.Parse(five, out bad);
        Check(u.Count == 2 && u[0].Id == "Acme.Visor.2015+.x64" && u[0].Name == "Visor (x64) 1.2" && u[0].Current == "< 1.2.3" && u[0].Available == "2.0.0"
            && !u[0].Explicit && u[1].Explicit, "winget: lee las dos tablas con origen");

        string four = "Name             Id         Version Available\n" + new string('-', 45) + "\n"
            + "Editor de texto  Acme.Edit  1.0     1.1\n"
            + "微信阅读         Acme.Wide  3.0     3.1\n"
            + "Recortado        Acme.Muy…  1.0     1.1\n"
            + "Malo             A.b\"&calc  1.0     1.1\n"
            + "3 upgrades available.\n";
        u = Winget.Parse(four, out bad);
        Check(u.Count == 2 && u[0].Available == "1.1" && u[1].Id == "Acme.Wide" && bad == 1, "winget: sin origen, caracteres anchos y filas no válidas");
        Check(Winget.Parse("No se encontró ningún paquete.\r\n", out bad).Count == 0, "winget: sin actualizaciones");
        bool rejected = false;
        try { Winget.UpgradeArguments("A.b\" --override \"x"); } catch (ArgumentException) { rejected = true; }
        Check(rejected && Winget.UpgradeArguments("A.b").Contains("--id \"A.b\" --exact"), "winget: no admite argumentos inyectados");
        Check(Winget.Succeeded(0) && Winget.Succeeded(unchecked((int)0x8A150109)) && !Winget.Succeeded(unchecked((int)0x8A150101)), "winget: distingue éxito y error");
    }

    static void TestCommands()
    {
        Command c = Command.Parse("\"C:\\Archivos de programa\\X\\un.exe\" /S");
        Check(c.File == @"C:\Archivos de programa\X\un.exe" && c.Arguments == "/S", "orden entre comillas");
        c = Command.Parse(@"C:\Program Files\X\un.exe /a b");
        Check(c.File == @"C:\Program Files\X\un.exe" && c.Arguments == "/a b", "orden con espacios sin comillas");
        c = Command.Parse("MsiExec.exe /I{ABC}");
        Check(c.Arguments == "/X{ABC}" && Path.IsPathRooted(c.File), "MSI: desinstala en lugar de modificar");
        Check(Command.Parse("") == null && Command.Parse("\"roto") == null, "orden no válida");
        Check(StartupItems.IsEnabled(null) && StartupItems.IsEnabled(new byte[] { 2, 0 }) && StartupItems.IsEnabled(new byte[] { 4, 0 })
            && !StartupItems.IsEnabled(new byte[] { 3, 0 }), "estado de los programas de inicio");
        Check(!StartupItems.IsEnabled(StartupItems.MakeState(false)) && StartupItems.IsEnabled(StartupItems.MakeState(true)), "estado de inicio de ida y vuelta");
    }

    static void MakeJunction(string link, string target)
    {
        var info = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        using (var p = Process.Start(info)) { p.StandardOutput.ReadToEnd(); p.WaitForExit(); }
        if (!Directory.Exists(link)) throw new IOException("No se pudo crear la union de prueba.");
    }
}
