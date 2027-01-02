// Pruebas del motor. Solo trabajan dentro de una carpeta propia creada en %TEMP%.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Netto;
using Microsoft.Win32;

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
            TestRunningApp(sandbox);
            TestExtras(sandbox);
            TestSpeed();
            TestWinget();
            TestWingetErrors();
            TestInstall();
            TestSelfUpdate(sandbox);
            TestWifi();
            TestWindowsExtras(sandbox);
            TestDevices(sandbox);
            TestStability();
            TestRegistry(sandbox);
            TestSystemTools();
            TestHealth();
            TestTransfer(root);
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
        Check(rejected && Winget.UpgradeArguments("A.b").Contains("--id \"A.b\" --exact --include-unknown"), "winget: no admite argumentos inyectados");
        u = Winget.Parse("Name  Id   Version Available\n" + new string('-', 29) + "\nUno   A.b  Unknown 1.1\nDos   A.c  1.0     1.1\n", out bad);
        Check(u.Count == 2 && u[0].UnknownVersion && u[0].OnlyByHand && !u[1].OnlyByHand && new UpdateRow(u[0]).State.Length > 0, "winget: una versión desconocida solo se actualiza a mano");
        Check(Winget.Succeeded(0) && Winget.Succeeded(unchecked((int)0x8A150109)) && !Winget.Succeeded(unchecked((int)0x8A150101)), "winget: distingue éxito y error");
    }

    static void TestInstall()
    {
        string search = "Nombre            Id            Versión Coincidencia\r\n" + new string('-', 52) + "\r\n"
            + "VLC media player  VideoLAN.VLC  3.0.24  Moniker: vlc\r\n"
            + "微信阅读          Acme.Wide     3.0     Tag: vlc\r\n"
            + "Recortado         Acme.Muy…     1.0     Tag: vlc\r\n";
        var found = Winget.ParseApps(search);
        Check(found.Count == 2 && found[0].Name == "VLC media player" && found[0].Id == "VideoLAN.VLC" && found[0].Detail.EndsWith("3.0.24")
            && found[1].Id == "Acme.Wide", "instalar: lee los resultados de búsqueda");
        Check(Winget.ParseApps("Name  Id       Version\n" + new string('-', 22) + "\nGit   Git.Git  2.56.1\n").Single().Id == "Git.Git",
            "instalar: lee tablas sin columna de coincidencia");
        Check(Winget.CleanQuery(" --a\" --override \"b\\ ") == "a --override b", "instalar: la búsqueda no puede cerrar las comillas");
        bool rejected = false;
        try { Winget.InstallArguments("A.b\" --override \"x"); } catch (ArgumentException) { rejected = true; }
        Check(rejected, "instalar: no admite argumentos inyectados");
        Check(Winget.MatchesInstalledName("Brave", "Brave") && Winget.MatchesInstalledName("7-Zip", "7-Zip 26.06 (x64)")
            && !Winget.MatchesInstalledName("Telegram", "Telegram Web") && !Winget.MatchesInstalledName("Git", "GitHub Copilot CLI"),
            "instalar: reconoce por nombre lo ya instalado");
        var apps = AppCatalog.Create();
        Check(apps.All(a => Winget.IsValidId(a.Id)) && apps.Select(a => a.Id).Distinct().Count() == apps.Count, "instalar: identificadores válidos y sin repetir");
        Check(apps.Select(a => a.Name).Distinct().Count() == apps.Count && apps.All(a => a.Name.Trim() == a.Name && a.Name.Length > 0 && a.Detail.Length > 0)
            && apps.Select(a => a.Group).Where((g, i) => i == 0 || apps[i - 1].Group != g).GroupBy(g => g).All(g => g.Count() == 1), "instalar: nombres sin repetir y grupos seguidos");
        var vlc = apps.Single(a => a.Id == "VideoLAN.VLC");
        Check(AppCatalog.Matches(vlc, " vIdeo ") && AppCatalog.Matches(vlc, "musica") && AppCatalog.Matches(vlc, "") && !AppCatalog.Matches(vlc, "hoja"), "instalar: filtra sin distinguir acentos");
        var row = new InstallRow(apps[0]) { Selected = true };
        row.Installed = true;
        Check(!row.Selected && !row.CanSelect, "instalar: no deja marcar lo ya instalado");
    }

    // Trabaja solo en una clave propia de HKEY_CURRENT_USER, que se borra al acabar.
    static WifiNetwork Net(string name, string bssid, int signal, WifiBand band, int channel, int center, int width)
    {
        return new WifiNetwork { Name = name, Bssid = bssid, Signal = signal, Primary = Wifi.Frequency(band, channel), Center = Wifi.Frequency(band, center), Width = width };
    }

    static WifiNetwork Elements(int mhz, bool privacy, params byte[] data)
    {
        var n = new WifiNetwork { Primary = mhz };
        Wifi.ReadElements(n, data, privacy);
        return n;
    }

    static void TestWifi()
    {
        Check(Wifi.ChannelOf(2412) == 1 && Wifi.ChannelOf(2472) == 13 && Wifi.ChannelOf(2484) == 14 && Wifi.ChannelOf(5180) == 36 && Wifi.ChannelOf(5825) == 165 && Wifi.ChannelOf(5955) == 1 && Wifi.ChannelOf(6135) == 37
            && Wifi.Frequency(WifiBand.Ghz6, 37) == 6135 && Wifi.BandOf(5825) == WifiBand.Ghz5 && Wifi.BandOf(5955) == WifiBand.Ghz6, "wifi: canales y bandas");
        Check(Wifi.LevelName(-60) == "Buena" && Wifi.LevelName(-61) == "Normal" && Wifi.LevelName(-75) == "Normal" && Wifi.LevelName(-76) == "Débil", "wifi: niveles de señal");

        byte[] psk = { 48, 20, 1, 0, 0, 15, 172, 4, 1, 0, 0, 15, 172, 4, 1, 0, 0, 15, 172, 2, 0, 0 };
        var n = Elements(2412, true, new byte[] { 45, 0, 61, 2, 1, 5 }.Concat(psk).ToArray());
        Check(n.Width == 40 && n.Center == 2422 && n.Standard == "Wi-Fi 4 (n)" && n.Security == "WPA2", "wifi: 40 MHz en 2,4 GHz");
        n = Elements(5180, true, 45, 0, 61, 2, 36, 5, 191, 0, 192, 3, 1, 42, 0, 255, 1, 35, 48, 22, 1, 0, 0, 15, 172, 4, 1, 0, 0, 15, 172, 4, 2, 0, 0, 15, 172, 2, 0, 15, 172, 8);
        Check(n.Width == 80 && n.Center == 5210 && n.Standard == "Wi-Fi 6 (ax)" && n.Security == "WPA2/WPA3", "wifi: 80 MHz, Wi-Fi 6 y seguridad mixta");
        n = Elements(5500, true, 45, 0, 191, 0, 192, 3, 1, 106, 114);
        Check(n.Width == 160 && n.Center == 5570 && n.Standard == "Wi-Fi 5 (ac)" && n.Security == "WEP", "wifi: 160 MHz en 5 GHz");
        n = Elements(6135, true, 255, 1, 35, 255, 12, 36, 0, 0, 2, 0, 0, 0, 37, 2, 39, 0, 6);
        Check(n.Width == 80 && n.Center == 6145 && n.Channel == 37, "wifi: ancho en 6 GHz");
        n = Elements(6135, true, 255, 1, 108, 255, 9, 106, 1, 0, 0, 0, 0, 4, 47, 31);
        Check(n.Width == 320 && n.Center == 6105 && n.Standard == "Wi-Fi 7 (be)", "wifi: 320 MHz y Wi-Fi 7");
        Check(Elements(2412, false).Security == "Abierta" && Elements(2412, false).Standard == "Antiguo (b/g)" && Elements(5180, true, 48, 200, 1).Width == 20
            && Elements(5180, true, 48, 3, 1, 0, 0).Security == "WPA2" && Elements(5180, true, 192, 3, 1, 155, 0).Width == 20 && Elements(5180, true, 48, 8, 1, 0, 0, 15, 172, 4, 255, 255).Security == "WPA2",
            "wifi: no falla con datos cortados o absurdos");

        var mine = Net("Mi casa", "a", -40, WifiBand.Ghz24, 1, 1, 20);
        var all = new List<WifiNetwork> { mine, Net("Mi casa", "b", -45, WifiBand.Ghz24, 11, 11, 20), Net("x", "c", -50, WifiBand.Ghz24, 1, 1, 20), Net("y", "d", -80, WifiBand.Ghz24, 6, 6, 20) };
        var advice = Wifi.Advise(all, mine, WifiBand.Ghz24);
        Check(advice.Change && advice.Best == 11 && advice.Current == 1 && advice.Text.Contains("no lo pisa ninguna red") && advice.Text.Contains("lo pisa 1 red"), "wifi: recomienda el canal libre y no cuenta la red propia");
        all.RemoveAt(2);
        advice = Wifi.Advise(all, mine, WifiBand.Ghz24);
        Check(!advice.Change && advice.Text.Contains("ya es bueno"), "wifi: no propone cambiar sin motivo");
        Check(Wifi.Advise(all, null, WifiBand.Ghz24).Current == 0 && Wifi.Advise(new WifiNetwork[0], null, WifiBand.Ghz5).Best == 36, "wifi: recomienda sin estar conectado");
        var wide = Net("z", "e", -50, WifiBand.Ghz5, 36, 42, 80);
        Check(Wifi.Advise(new[] { wide }, null, WifiBand.Ghz5).Best == 149 && Wifi.Overlap(wide, 5240) == 1 && Wifi.Overlap(wide, 5260) == 0 && Wifi.Overlap(Net("", "f", -50, WifiBand.Ghz24, 3, 3, 20), 2412) == 0.5, "wifi: una red ancha ocupa varios canales");

        var home = Net("Mi casa", "g", -50, WifiBand.Ghz5, 36, 42, 80);
        Check(Wifi.Advise(new[] { wide, home }, home, WifiBand.Ghz5).Text.Contains("sigue en el 36") && Wifi.Advise(new[] { wide }, null, WifiBand.Ghz5).Text.Contains("usa el 36"), "wifi: alternativa si el router no ofrece el canal");

        var history = new SignalHistory();
        var start = new DateTime(2026, 1, 1);
        history.Add(start, all);
        history.Add(start.AddMinutes(4), all);
        history.Add(start.AddMinutes(6), all);
        Check(history.Samples.Count == 2 && history.Samples[0].Signals["a"] == -40, "wifi: guarda solo los últimos cinco minutos");
        var reading = Wifi.Read(false, CancellationToken.None);
        Console.WriteLine("        wifi en este equipo: " + reading.Problem + ", " + reading.Networks.Count + " redes");
        Check(reading.Problem != WifiProblem.Error && (reading.Problem != WifiProblem.None || reading.Adapter.Length > 0), "wifi: lee este equipo o explica por qué no");
    }

    static void TestWindowsExtras(string sandbox)
    {
        var all = WindowsExtra.All();
        Check(all.Select(e => e.Id).Distinct().Count() == all.Count && all.All(e => System.Text.RegularExpressions.Regex.IsMatch(e.Id, "^[a-z-]+$") && e.Values.Length > 0 && e.Detail.EndsWith("."))
            && all.SelectMany(e => e.Values).Select(v => v.Machine + v.Path + v.Name).Distinct().Count() == all.Sum(e => e.Values.Length), "extras: sin repetidos");
        Check(all.All(e => e.Values.All(v => v.NeedsAdmin == (v.On == null) && v.On != v.Off)), "extras: las directivas piden administrador y se quitan al activar");
        Check(all.SelectMany(e => e.Values).All(v => !System.Text.RegularExpressions.Regex.IsMatch(v.Path + v.Name, "Defender|WindowsUpdate|WindowsStore|SmartScreen|Firewall", System.Text.RegularExpressions.RegexOptions.IgnoreCase)), "extras: no toca la seguridad de Windows");
        Func<string, WindowsExtra> get = id => all.First(e => e.Id == id);
        Check(get("widgets").Applies(26200, true) && !get("widgets").Applies(19045, true) && get("noticias").Applies(19045, false) && !get("noticias").Applies(19045, true) && !get("noticias").Applies(22000, false)
            && !get("recall").Applies(26100, true) && !get("recall").Applies(22631, false), "extras: solo ofrece lo que sirve en cada Windows");
        bool on;
        string user;
        const string sid = "S-1-5-21-1-2-3-1001";
        var parsed = WindowsExtra.Parse(WindowsExtra.Arguments(new[] { get("edge"), get("bing") }, true, sid).Split(' '), out on, out user);
        Check(parsed.Count == 2 && parsed[1].Id == "bing" && on && user == sid, "extras: pasa los cambios a la copia con permiso");
        int bad = 0;
        foreach (string line in new[] { "--extras", "--extras " + sid + " 0", "--extras " + sid + " 2 bing", "--extras " + sid + " 0 bing otro", "--extras S-1-5-21\\Software 0 bing", "--extras .DEFAULT 0 bing", "x " + sid + " 0 bing" })
            if (WindowsExtra.Parse(line.Split(' '), out on, out user) == null) bad++;
        Check(bad == 7 && WindowsExtra.RunElevated(new[] { "--extras" }) == 2, "extras: rechaza argumentos que no son suyos");

        string path = @"Software\NettoTest-" + Guid.NewGuid().ToString("N");
        try
        {
            var extra = new WindowsExtra { Values = new[] { new ExtraValue { Path = path, Name = "a", Off = 0, On = 1 }, new ExtraValue { Path = path, Name = "b", Off = 1 } } };
            bool before = extra.Read();
            extra.Write(false, null);
            bool off = extra.Read();
            extra.Write(true, null);
            using (var k = Registry.CurrentUser.OpenSubKey(path)) Check(before && !off && extra.Read() && (int)k.GetValue("a") == 1 && k.GetValue("b") == null, "extras: apaga y deja lo que trae Windows");
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(path, false); }
        Check(WindowsExtra.List().Count >= 0, "extras: lee la versión de Windows");

        string real = StoreApps.RemovedPath;
        StoreApps.RemovedPath = Path.Combine(sandbox, "extras", "quitadas.txt");
        try
        {
            bool none = StoreApps.Removed().Count == 0;
            StoreApps.NoteRemoved("king.com.CandyCrushSaga_kgqvnymyfvs32");
            StoreApps.NoteRemoved("king.com.CandyCrushSaga_kgqvnymyfvs32");
            Check(none && File.ReadAllLines(StoreApps.RemovedPath).Length == 1, "extras: recuerda las aplicaciones quitadas");
            var apps = StoreApps.Installed();
            Console.WriteLine("        aplicaciones que se pueden quitar aquí: " + string.Join(", ", apps.Select(a => a.Name)));
            Check(apps.All(a => a.Detail.Length > 0), "extras: explica cada aplicación");
        }
        finally { StoreApps.RemovedPath = real; }
    }

    static void TestDevices(string sandbox)
    {
        bool partial;
        Func<string, System.Net.IPAddress> ip = System.Net.IPAddress.Parse;
        var range = Devices.Range(ip("192.168.1.20"), ip("255.255.255.0"), out partial);
        Check(range.Count == 254 && !partial && range[0].ToString() == "192.168.1.1" && range[253].ToString() == "192.168.1.254", "dispositivos: recorre solo la red propia");
        range = Devices.Range(ip("10.1.2.3"), ip("255.0.0.0"), out partial);
        Check(range.Count == 254 && partial && range[0].ToString() == "10.1.2.1", "dispositivos: limita las redes enormes");
        range = Devices.Range(ip("10.1.2.3"), ip("255.255.252.0"), out partial);
        Check(range.Count == 1022 && !partial && Devices.Range(ip("10.1.2.3"), ip("255.255.255.255"), out partial).Count == 0, "dispositivos: respeta la máscara");
        Check(Devices.IsPrivate(ip("172.31.0.1")) && !Devices.IsPrivate(ip("172.32.0.1")) && !Devices.IsPrivate(ip("8.8.8.8")) && !Devices.IsPrivate(ip("::1")), "dispositivos: no busca en redes públicas");

        string packed = @"assets\fabricantes.gz".Replace('\\', Path.DirectorySeparatorChar);
        Dictionary<string, string> makers;
        using (var file = File.OpenRead(packed)) makers = Devices.ReadMakers(file);
        Check(makers.Count > 30000 && Devices.Maker("50:C7:BF:00:00:01", makers) == "TP-Link" && Devices.Maker("DA:A1:19:00:00:04", makers) == "Dirección privada" && Devices.Maker("", makers) == "", "dispositivos: reconoce fabricantes");

        Check(Devices.CleanName("portatil.home.", "1.2.3.4") == "portatil" && Devices.CleanName("192.168.1.5", "192.168.1.5") == "" && Devices.CleanName("Tele del salón", "") == "Tele del salón"
            && Devices.CleanName("a\u0007\u202Eb", "") == "ab" && Devices.CleanName(new string('x', 500), "").Length == 60 && Devices.CleanName(null, "") == "", "dispositivos: limpia los nombres");
        Check(Devices.FriendlyName("<root><friendlyName>TV &amp; m&#225;s</friendlyName></root>") == "TV & más" && Devices.FriendlyName("<a>") == "", "dispositivos: lee el nombre de televisores y altavoces");

        var query = Devices.NameQuery(ip("192.168.1.5"));
        var answer = query.ToList();
        answer[7] = 1;
        answer.AddRange(new byte[] { 0xC0, 12, 0, 12, 0, 1, 0, 0, 0, 9, 0, 13, 5, 108, 97, 112, 116, 111, 5, 108, 111, 99, 97, 108, 0 });
        Check(Devices.ReadAnswer(answer.ToArray()) == "lapto.local", "dispositivos: entiende la respuesta con el nombre");
        bool safe = Devices.ReadAnswer(query) == "" && Devices.ReadAnswer(new byte[0]) == "" && Devices.ReadAnswer(new byte[] { 0, 0, 0, 0, 0, 1, 0, 1, 0, 0, 0, 0, 0xC0, 12 }) == "";
        for (int cut = 0; cut < answer.Count; cut++) Devices.ReadAnswer(answer.Take(cut).ToArray());
        Check(safe, "dispositivos: no falla con respuestas mal formadas");

        string before = Devices.FilePath;
        Devices.FilePath = Path.Combine(sandbox, "red", "dispositivos.json");
        try
        {
            var scan = new DeviceScan { NetworkId = "casa" };
            scan.Devices.Add(new Device { Mac = "A", Address = "192.168.1.1", Router = true });
            scan.Devices.Add(new Device { Mac = "B", Address = "192.168.1.10", Name = "tele" });
            bool first;
            var day = new DateTime(2026, 5, 1);
            var list = Devices.Remember(scan, day, out first);
            Check(first && list.All(e => e.State == DeviceState.Present), "dispositivos: la primera búsqueda no da avisos");
            scan.Devices[1] = new Device { Mac = "C", Address = "192.168.1.9" };
            list = Devices.Remember(scan, day.AddDays(1), out first);
            Check(!first && list[0].State == DeviceState.New && list[0].Device.Mac == "C" && list.Last().State == DeviceState.Away && list.Last().Device.Name == "tele" && list.Last().Seen == "2026-05-01", "dispositivos: avisa del nuevo y recuerda el ausente");
            Check(Devices.Remember(scan, day.AddDays(2), out first)[0].State == DeviceState.New, "dispositivos: sigue siendo nuevo hasta que lo aceptas");
            Devices.AcceptAll("casa");
            list = Devices.Remember(scan, day.AddDays(60), out first);
            Check(list.Count == 2 && list.All(e => e.State == DeviceState.Present), "dispositivos: acepta el nuevo y oculta el que falta hace más de 30 días");
            scan.NetworkId = "trabajo";
            Devices.Remember(scan, day, out first);
            Check(first, "dispositivos: separa cada red");
            File.WriteAllText(Devices.FilePath, "{roto");
            Devices.Remember(scan, day, out first);
            Devices.Forget();
            Devices.Forget();
            Check(first && !File.Exists(Devices.FilePath), "dispositivos: aguanta un archivo estropeado y lo olvida todo");
        }
        finally { Devices.FilePath = before; }

        var network = LocalNetwork.Find();
        Console.WriteLine("        red de este equipo: " + network.Address + " / " + network.Mask + ", router " + network.Gateway + ", wifi " + network.Wifi + ", vpn " + network.Vpn);
        if (network.Address != null && Path.DirectorySeparatorChar == '\\') Console.WriteLine("        dirección física del router: " + (network.Gateway == null ? "" : Devices.Ask(network.Gateway, network.Address)));
        Check(network.Address == null || network.Mask != null, "dispositivos: encuentra la red de este equipo");
    }

    static List<StabilitySample> Samples(int count, Func<int, int> router, Func<int, int> internet)
    {
        return Enumerable.Range(0, count).Select(i => new StabilitySample { Router = router(i), Internet = internet(i) }).ToList();
    }

    static void TestStability()
    {
        var stats = ProbeStats.From(new[] { 10, 20, -1, -1, 10, -1, -1, -1, -1, 30 });
        Check(stats.Lost == 6 && stats.Cuts == 1 && stats.LongestCut == 4 && stats.Latency == 20 && stats.Jitter == 13, "estabilidad: cortes, latencia y variación");
        Check(ProbeStats.From(new int[0]).Lost == 0 && ProbeStats.From(new[] { -1 }).Silent, "estabilidad: series vacías");
        Func<List<StabilitySample>, bool, string> title = (samples, wifi) => Stability.Analyze(samples, wifi).Title;
        Func<int, int> good = i => 5, fine = i => 20;
        Check(Stability.Analyze(Samples(19, good, fine), true) == null, "estabilidad: no concluye con pocas medidas");
        Check(title(Samples(180, good, fine), true) == "Conexión estable" && title(Samples(180, i => i % 2 * 90, fine), true) == "Conexión estable" && title(Samples(180, i => -1, fine), true) == "Conexión estable", "estabilidad: un router lento con internet bien no es un fallo");
        Check(title(Samples(180, good, i => i > 100 && i < 110 ? -1 : 20), true) == "Falla tu operador" && title(Samples(180, good, i => 100), true) == "Tu operador va justo", "estabilidad: señala al operador");
        Func<int, int> cut = i => i > 100 && i < 110 ? -1 : 10;
        Check(title(Samples(180, cut, cut), true) == "Falla tu wifi" && title(Samples(180, cut, cut), false) == "Falla tu cable o tu router" && title(Samples(180, i => 30, i => 80), true) == "Tu wifi va justo" && title(Samples(180, i => 30, i => 80), false) == "Tu cable o tu router van justos", "estabilidad: señala la red de casa");
        Check(title(Samples(180, cut, i => i > 100 && i < 130 ? -1 : 20), true) == "Fallan tu wifi y tu operador", "estabilidad: distingue los dos fallos");
        Check(title(Samples(180, i => -1, i => -1), false) == "Sin conexión" && title(Samples(180, i => -1, cut), true) == "No se sabe dónde falla", "estabilidad: sin datos del router");
        var real = new List<StabilitySample>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Stability.RunAsync(LocalNetwork.Find().Gateway, 3, CancellationToken.None, real.Add).Wait();
        Console.WriteLine("        medidas en este equipo: " + string.Join(", ", real.Select(s => s.Router + "/" + s.Internet)));
        Check(real.Count == 3 && watch.ElapsedMilliseconds > 1500 && watch.ElapsedMilliseconds < 12000, "estabilidad: mide una vez por segundo");
    }

    static void TestSelfUpdate(string sandbox)
    {
        const string Good = "https://github.com/oscaja/netto/releases/download/v1.2.3/";
        Func<string, string, string, NettoRelease> read = (tag, exe, sums) => SelfUpdate.Parse("{\"tag_name\":\"" + tag + "\",\"body\":\"a\\r\\nb\\r\\n\\r\\n## Permisos\\r\\nc\",\"assets\":["
            + "{\"name\":\"Netto.exe\",\"browser_download_url\":\"" + exe + "\"},{\"name\":\"SHA256SUMS.txt\",\"browser_download_url\":\"" + sums + "\"}]}");
        var release = read("v1.2.3", Good + "Netto.exe", Good + "SHA256SUMS.txt");
        Check(release != null && release.Version == new Version(1, 2, 3) && release.Notes == "a\nb" && release.Exe.AbsoluteUri == Good + "Netto.exe", "actualizar Netto: lee la versión publicada");
        Check(read("v1.2", Good + "a", Good + "b") == null && read("v1.2.3-beta", Good + "a", Good + "b") == null && read("v1.2.3", "http://github.com/oscaja/netto/releases/download/x", Good + "b") == null
            && read("v1.2.3", "https://github.com.example/oscaja/netto/releases/download/x", Good + "b") == null && read("v1.2.3", Good + "a", "https://github.com/otro/netto/releases/download/x") == null
            && read("v1.2.3", Good + "../../../../../otro/x/Netto.exe", Good + "b") == null && SelfUpdate.Parse("{}") == null, "actualizar Netto: rechaza otros orígenes y versiones mal escritas");
        Check(SelfUpdate.IsNewer(new Version("0.10.0"), new Version("0.9.0.0")) && !SelfUpdate.IsNewer(new Version("0.9.0"), new Version("0.9.0.0")) && !SelfUpdate.IsNewer(new Version("0.8.9"), new Version("0.9.0.0")),
            "actualizar Netto: compara versiones");
        var abc = System.Text.Encoding.ASCII.GetBytes("abc");
        const string Hash = "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD";
        Check(SelfUpdate.Matches(abc, Hash + "  Netto.exe\r\n") && SelfUpdate.Matches(abc, Hash.ToLower() + "  Netto.exe") && !SelfUpdate.Matches(abc, Hash.Replace('B', 'C') + "  Netto.exe")
            && !SelfUpdate.Matches(abc, Hash + "  Otro.exe") && !SelfUpdate.Matches(abc, ""), "actualizar Netto: comprueba el archivo descargado");

        string dir = Path.Combine(sandbox, "netto"), exeFile = Path.Combine(dir, "Netto.exe"), fresh = exeFile + ".nueva", old = exeFile + ".anterior";
        Directory.CreateDirectory(dir);
        File.WriteAllText(exeFile, "vieja");
        File.WriteAllText(old, "más vieja");
        bool failed = false;
        try { SelfUpdate.Replace(exeFile, fresh); } catch (IOException) { failed = true; }
        Check(failed && File.ReadAllText(exeFile) == "vieja", "actualizar Netto: si falla, vuelve a la versión que había");
        // Un programa abierto se puede cambiar de nombre, pero no borrar.
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exeFile, true);
        File.WriteAllText(fresh, "nueva");
        using (var running = Process.Start(new ProcessStartInfo(exeFile, "-n 30 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true }))
        {
            try { SelfUpdate.Replace(exeFile, fresh); }
            finally { running.Kill(); running.WaitForExit(); }
        }
        SelfUpdate.RemoveOld(exeFile);
        Check(File.ReadAllText(exeFile) == "nueva" && !File.Exists(old) && !File.Exists(fresh), "actualizar Netto: se sustituye estando abierto y borra la anterior");
    }

    static void TestRegistry(string sandbox)
    {
        string exists = Make(Path.Combine(sandbox, @"reg\with space.exe"), 0);
        string gone = Path.Combine(sandbox, @"reg\gone app.exe");
        Check(RegistryCleaner.IsMissing(gone) && !RegistryCleaner.IsMissing(exists), "registro: distingue si el archivo existe");
        Check(!RegistryCleaner.IsMissing(@"\\servidor\x\a.exe") && !RegistryCleaner.IsMissing("a.exe") && !RegistryCleaner.IsMissing(@"%NADA%\a.exe")
            && !RegistryCleaner.IsMissing(null) && !RegistryCleaner.IsMissing(@"C:\Windows\no-existe.dll") && !RegistryCleaner.IsMissing(@"C:\*.exe"), "registro: ante la duda no da por perdido un archivo");
        Check(RegistryCleaner.MissingExe("\"" + gone + "\" /x") == gone && RegistryCleaner.MissingExe(gone + " /x") == gone
            && RegistryCleaner.MissingExe(exists + " /open " + gone) == null && RegistryCleaner.MissingExe("rundll32.exe x") == null, "registro: interpreta órdenes con y sin comillas");

        string basePath = @"Software\NettoTest-" + Guid.NewGuid().ToString("N");
        string backups = Path.Combine(sandbox, "copias");
        try
        {
            using (var k = Registry.CurrentUser.CreateSubKey(basePath + @"\Run"))
            {
                k.SetValue("roto", "\"" + gone + "\" /a");
                k.SetValue("bueno", "\"" + exists + "\"");
                k.SetValue("cambia", gone);
            }
            using (var k = Registry.CurrentUser.CreateSubKey(basePath + @"\Uninstall\Roto"))
            {
                k.SetValue("", "defecto");
                k.SetValue("DisplayName", "Programa «roto» \\ ñ");
                k.SetValue("UninstallString", gone);
                k.SetValue("exp", "%TEMP%\\x", RegistryValueKind.ExpandString);
                k.SetValue("multi", new[] { "uno", "dos" }, RegistryValueKind.MultiString);
                k.SetValue("dw", -2, RegistryValueKind.DWord);
                k.SetValue("qw", long.MaxValue - 5, RegistryValueKind.QWord);
                k.SetValue("bin", Enumerable.Range(0, 60).Select(i => (byte)i).ToArray(), RegistryValueKind.Binary);
                k.SetValue("vacio", new byte[0], RegistryValueKind.Binary);
                k.SetValue("lineas", "a\r\nb");
                k.SetValue("con \"comillas\" y \\", "x\"y\\z");
                using (var s = k.CreateSubKey("Sub")) s.SetValue("n", 7);
            }
            using (var k = Registry.CurrentUser.CreateSubKey(basePath + @"\Uninstall\SinDesinstalador"))
            {
                k.SetValue("UninstallString", gone);
                k.SetValue("InstallLocation", Path.GetDirectoryName(exists));
            }
            using (var k = Registry.CurrentUser.CreateSubKey(basePath + @"\Dlls"))
            {
                k.SetValue(gone, 1);
                k.SetValue(exists, 1);
            }
            string before = Dump(basePath);

            var items = new System.Collections.Generic.List<RegistryItem>();
            RegistryCleaner.ScanRun(items, RegistryHive.CurrentUser, basePath + @"\Run");
            RegistryCleaner.ScanUninstall(items, RegistryHive.CurrentUser, basePath + @"\Uninstall");
            RegistryCleaner.ScanSharedDlls(items, RegistryHive.CurrentUser, basePath + @"\Dlls");
            Check(items.Count == 4 && Dump(basePath) == before, "registro: el análisis encuentra lo huérfano y no cambia nada");

            bool failed = false;
            try { RegistryCleaner.Clean(items, Path.Combine(exists, "imposible")); } catch (IOException) { failed = true; }
            Check(failed && Dump(basePath) == before, "registro: si la copia falla no borra nada");

            using (var k = Registry.CurrentUser.OpenSubKey(basePath + @"\Run", true)) k.SetValue("cambia", exists);
            before = Dump(basePath);
            var result = RegistryCleaner.Clean(items, backups);
            string after = Dump(basePath);
            Check(result.Deleted.Count == 3 && result.Skipped == 1 && File.Exists(result.BackupFile), "registro: copia, borra y omite lo que ha cambiado");
            Check(after.Contains("bueno") && after.Contains("cambia") && after.Contains("SinDesinstalador") && !after.Contains("Programa")
                && !after.Contains("roto"), "registro: conserva lo que sigue en uso");
            Check(!RegistryCleaner.TouchesMachine(result.BackupFile) && RegistryCleaner.Restore(result.BackupFile) && Dump(basePath) == before,
                "registro: la copia restaura todo exactamente igual");
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(basePath, false); }
    }

    static void TestSystemTools()
    {
        string path = @"Software\NettoTest-" + Guid.NewGuid().ToString("N");
        try
        {
            var tweak = Tweak.FromRegistry("t", "", path, "a", "b");
            bool missing = tweak.Read();
            tweak.Write(false);
            bool off = tweak.Read();
            using (var k = Registry.CurrentUser.OpenSubKey(path, true)) k.SetValue("b", 1);
            bool partial = tweak.Read();
            tweak.Write(true);
            Check(missing && !off && partial && tweak.Read(), "ajustes: se apagan y se vuelven a encender");
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(path, false); }

        Check(!Computer.StartupAdvice(8).Warning && Computer.StartupAdvice(9).Warning && Computer.SpaceAdvice(14, 100).Warning && !Computer.SpaceAdvice(15, 100).Warning
            && Computer.MemoryAdvice(85, 1).Warning && Computer.UptimeAdvice(TimeSpan.FromDays(7)).Warning && !Computer.UptimeAdvice(TimeSpan.FromDays(6)).Warning,
            "diagnóstico: avisa solo cuando toca");
        Check(Computer.Uptime(TimeSpan.FromHours(25)) == "1 día" && Computer.Uptime(TimeSpan.FromMinutes(61)) == "1 h 1 min", "diagnóstico: tiempo encendido");
        var info = Computer.Describe();
        // El modelo queda fuera: el nombre del equipo puede coincidir con él (por ejemplo, SURFACE).
        string report = Computer.Report(info.Where(r => r.Name != "Equipo"));
        Check(info.Any(r => r.Name == "Windows") && info.Any(r => r.Name == "Procesador")
            && report.IndexOf(Environment.MachineName, StringComparison.OrdinalIgnoreCase) < 0, "equipo: lee los datos y no incluye el nombre del equipo");
        var tools = SystemTool.Maintenance();
        Check(tools.All(t => t.StartInfo().UseShellExecute && (t.StartInfo().Verb == "runas") == t.Admin && t.StartInfo().FileName.EndsWith("cmd.exe")),
            "herramientas: piden administrador solo cuando hace falta");
        var ready = Protection.RestorePoint(ProtectionState.On, "C:");
        var disabled = Protection.RestorePoint(ProtectionState.Off, "C:");
        Check(!ready.Command.Contains("Enable-") && ready.Warning == null && disabled.Command.Contains("Enable-ComputerRestore -Drive 'C:\\'; Checkpoint-Computer") && disabled.Warning.Contains("activará")
            && Protection.RestorePoint(ProtectionState.Blocked, "C:").Blocked != null, "restauración: avisa antes de activar la protección y respeta al administrador");
        Check(SystemTool.Shortcuts().Where(t => t.File.Contains(":\\")).All(t => File.Exists(t.File)), "herramientas: los accesos directos existen");
    }

    static void TestHealth()
    {
        Check(!Security.HealthAdvice("a", 0, "", "").Warning && Security.HealthAdvice("a", 2, "", "").Warning && Security.HealthAdvice("a", 1, "", "").Warning
            && !Security.HealthAdvice("a", -1, "", "").Warning && Security.HealthAdvice("a", -1, "", "").Value == "Desconocido", "seguridad: lo desconocido ni alarma ni se da por bueno");
        Check(Security.EncryptionAdvice("C:", 2, true).Warning && !Security.EncryptionAdvice("C:", 2, false).Warning && !Security.EncryptionAdvice("C:", 1, true).Warning
            && Security.EncryptionAdvice("C:", 5, false).Warning && Security.EncryptionAdvice("C:", null, true).Value == "Desconocido", "seguridad: cifrado");
        var day = new DateTime(2026, 12, 22);
        Check(Security.SupportAdvice(26100, "Professional", "", day).Warning && !Security.SupportAdvice(26100, "Enterprise", "", day).Warning
            && !Security.SupportAdvice(26300, "Core", "", day).Warning && Security.SupportAdvice(19045, "Core", "", day).Warning
            && !Security.SupportAdvice(19044, "EnterpriseS", "", day).Warning && !Security.SupportAdvice(26100, "Professional", "", new DateTime(2026, 10, 13)).Warning
            && !Security.SupportAdvice(99999, "Core", "", day).Warning, "seguridad: fin de soporte según edición");
        var security = Security.Check();
        Check(security.Count >= 9 && security.All(r => r.Name.Length > 0 && r.Value.Length > 0 && r.Detail.Length > 0), "seguridad: lee este equipo");

        Func<FailureKind, int, string, Failure> at = (k, minutes, s) => new Failure { Kind = k, Time = day.AddMinutes(minutes), Subject = s };
        var merged = Failures.MergeShutdowns(new List<Failure> { at(FailureKind.BlueScreen, 0, "0x18B") },
            new List<Failure> { at(FailureKind.BlueScreen, -1, "0x18B"), at(FailureKind.Shutdown, 60, ""), at(FailureKind.BlueScreen, 120, "0x9F") });
        Check(merged.Count == 3, "fallos: un pantallazo no se cuenta dos veces");
        var rows = Failures.Summarize(Enumerable.Range(0, 5).Select(i => at(FailureKind.Crash, i, i % 2 == 0 ? "A.exe" : "a.EXE"))
            .Concat(new[] { at(FailureKind.Hang, 9, "b.exe"), at(FailureKind.Shutdown, 9, ""), at(FailureKind.BlueScreen, 9, "0x18B") }));
        Check(rows.Count == 4 && rows[0].Name == "Pantallazo azul 0x18B" && rows[1].Value == "5 veces" && rows[1].Warning && !rows[2].Warning && !rows[3].Warning,
            "fallos: agrupa y avisa de lo grave o repetido");
        Check(Failures.ExplainStop("0x18B").StartsWith("SECURE_KERNEL_ERROR") && Failures.ExplainStop("0xFFFF").Contains("Microsoft") && Failures.ExplainStop("x").Length > 0
            && Failures.DiskName(@"\Device\Harddisk1\DR2") == "Disco 1", "fallos: explica los códigos");
        Check(Failures.Summarize(Failures.List()).All(r => r.Name.Length > 0 && r.Detail.Length > 0), "fallos: lee los registros de este equipo");

        Check(ReviewCheck.Combine(new[] { new InfoRow { Name = "x", Warning = true }, new InfoRow { Name = "y" } }, "").Detail == "x." && !ReviewCheck.Combine(new InfoRow[0], "").Warning
            && ReviewCheck.Pending(0, 2).Value == "Al día" && ReviewCheck.Pending(1, 0).Warning && !ReviewCheck.Cleanable(5).Warning && ReviewCheck.Cleanable(1L << 30).Warning,
            "revisión: resume cada apartado");
        string xaml = File.Exists(@"src\MainWindow.xaml") ? File.ReadAllText(@"src\MainWindow.xaml") : null;
        var cards = xaml == null ? new List<string>() : System.Text.RegularExpressions.Regex.Matches(xaml, "<Button[^>]* Tag=\"([^\"{]+)\"").Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value).ToList();
        Check(cards.Count == 13 && cards.All(c => xaml.Contains("Header=\"" + c + "\"")), "inicio de la app: cada botón lleva a una sección que existe");
        Check(xaml != null && ReviewCheck.List().All(c => xaml.Contains("Header=\"" + c.Section + "\"")), "revisión: cada apartado lleva a una sección que existe");
        Check(xaml != null && ReviewCheck.List().All(c => c.Start == null || xaml.Contains("x:Name=\"" + c.Start + "\" Content=\"Analizar\"")
            || System.Text.RegularExpressions.Regex.IsMatch(xaml, "x:Name=\"" + c.Start + "\" [^>]*Content=\"Buscar\"")), "revisión: el botón que empieza cada búsqueda existe");
        Check(ReviewCheck.Headline(0, 0) == "Todo en orden" && ReviewCheck.Headline(0, 2) == "Sin avisos" && ReviewCheck.Headline(1, 1) == "1 cosa que mirar"
            && ReviewCheck.Headline(3, 0) == "3 cosas que mirar", "revisión: la conclusión cuenta los avisos y no da por bueno lo que no se ha podido leer");
        var logo = new[] { "#7A7F8C", "#F2A93B", "#1F2229" };
        Check(xaml != null && System.Text.RegularExpressions.Regex.Matches(xaml, "#[0-9A-Fa-f]{6}").Cast<System.Text.RegularExpressions.Match>().All(m => Theme.Knows(m.Value) || logo.Contains(m.Value)),
            "modo oscuro: todos los colores de la ventana tienen pareja");
        Check(Theme.Xaml("Background=\"#FFFFFF\" Foreground=\"White\" Fill=\"#F2A93B\"", true) == "Background=\"#1A242B\" Foreground=\"#06262F\" Fill=\"#F2A93B\""
            && Theme.Xaml("\"#FFFFFF\"", false) == "\"#FFFFFF\"" && Theme.Color("#A33A00", true) == "#FFB38A" && Theme.Color("#A33A00", false) == "#A33A00", "modo oscuro: traduce los colores y respeta el logo");
    }

    static void TestTransfer(string root)
    {
        int skipped;
        var apps = Transfer.ReadApps("{\"Sources\":[{\"SourceDetails\":{\"Name\":\"winget\"},\"Packages\":[{\"PackageIdentifier\":\"Mozilla.Firefox\"},{\"PackageIdentifier\":\"mozilla.firefox\"},"
            + "{\"PackageIdentifier\":\"A.b\\\" --override x\"},{\"PackageIdentifier\":7},{}]},{\"SourceDetails\":{\"Name\":\"otro\"},\"Packages\":[{\"PackageIdentifier\":\"C.d\"}]}]}", out skipped);
        Check(apps.Count == 1 && apps[0].Id == "Mozilla.Firefox" && skipped == 4, "copia: descarta identificadores peligrosos, repetidos y de otros orígenes");
        int rejected = 0;
        foreach (string bad in new[] { "", "no es json", "[]", "{}", "{\"Sources\":3}" })
            try { Transfer.ReadApps(bad, out skipped); }
            catch (InvalidDataException) { rejected++; }
        Check(rejected == 5, "copia: rechaza archivos que no son una lista");

        string dir = Path.Combine(root, "copia");
        Directory.CreateDirectory(dir);
        string first = Transfer.NewFolder(dir, new DateTime(2026, 1, 2)), second = Transfer.NewFolder(dir, new DateTime(2026, 1, 2));
        Check(first.EndsWith("Netto-copia-2026-01-02") && second.EndsWith("-2") && Directory.Exists(second), "copia: nunca escribe sobre otra copia");
        bool none = Transfer.FindDrivers(first) == null;
        string package = Path.Combine(first, "drivers", "a.inf_1");
        Directory.CreateDirectory(package);
        File.WriteAllText(Path.Combine(package, "a.inf"), "");
        File.WriteAllText(Path.Combine(first, Transfer.ModelFile), "Marca X");
        string drivers = Path.Combine(first, "drivers");
        Check(none && Transfer.FindDrivers(first) == drivers && Transfer.FindDrivers(drivers) == drivers && Transfer.SavedModel(drivers) == "Marca X" && Transfer.SavedModel(second) == null,
            "copia: encuentra los controladores y su equipo");
        var info = Transfer.RestoreDrivers("D:\\");
        Check(info.Verb == "runas" && info.FileName.EndsWith("pnputil.exe") && File.Exists(info.FileName) && info.Arguments == "/add-driver \"D:\\*.inf\" /subdirs /install", "copia: orden de controladores");
        if (Winget.FindExe() != null)
        {
            string file = Path.Combine(dir, "a b.json");
            Winget.Export(file, CancellationToken.None);
            Transfer.ReadApps(File.ReadAllText(file), out skipped);
            Check(skipped == 0, "copia: lee lo que exporta winget");
        }

        string map = Path.Combine(root, "mapa"), sub = Path.Combine(map, "a", "b"), outside = Path.Combine(root, "mapa-fuera");
        Directory.CreateDirectory(sub);
        Directory.CreateDirectory(outside);
        File.WriteAllBytes(Path.Combine(map, "1"), new byte[10]);
        File.WriteAllBytes(Path.Combine(map, "a", "2"), new byte[200]);
        File.WriteAllBytes(Path.Combine(sub, "3"), new byte[3000]);
        File.WriteAllBytes(Path.Combine(outside, "4"), new byte[40000]);
        MakeJunction(Path.Combine(map, "enlace"), outside);
        var top = new DiskMap().Scan(map, CancellationToken.None);
        Check(top.Bytes == 3210 && top.Files == 3 && top.OwnBytes == 10 && top.Folders.Count == 1 && top.Folders[0].Bytes == 3200, "mapa: suma las carpetas y no sigue enlaces");
        Directory.Delete(Path.Combine(map, "enlace"));
        bool cancelled = false, missing = false;
        try { new DiskMap().Scan(map, new CancellationToken(true)); } catch (OperationCanceledException) { cancelled = true; }
        try { new DiskMap().Scan(Path.Combine(root, "no-existe"), CancellationToken.None); } catch (UnauthorizedAccessException) { missing = true; }
        Check(cancelled && missing, "mapa: se cancela y avisa si no puede leer");
    }

    static void TestRunningApp(string sandbox)
    {
        Check(Catalog.Create().Where(c => c.BlockingProcesses.Length > 0).All(c => c.AppName.Length > 2 && c.Name.EndsWith(" de " + c.AppName)), "programa abierto: cada navegador tiene su nombre");
        // Copia con nombre único: así no se cierra ningún programa del equipo.
        string name = "netto-prueba-" + Guid.NewGuid().ToString("N");
        string exe = Path.Combine(sandbox, name + ".exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exe);
        using (var p = Process.Start(new ProcessStartInfo(exe, "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true }))
        {
            bool open = RunningApp.IsOpen(name), closed = RunningApp.Close(name, 5);
            Check(open && closed && p.WaitForExit(2000) && !RunningApp.IsOpen(name), "programa abierto: termina lo que queda en segundo plano");
        }
    }

    /// <summary>Servidor local que envía o recibe a 20 Mbps por conexión, o rechaza las peticiones.</summary>
    static void ServeSpeed(System.Net.Sockets.TcpClient client)
    {
        try
        {
            using (client)
            using (var stream = client.GetStream())
            {
                client.ReceiveBufferSize = client.SendBufferSize = 65536;
                var head = new StringBuilder();
                while (!head.ToString().EndsWith("\r\n\r\n")) { int b = stream.ReadByte(); if (b < 0) return; head.Append((char)b); }
                bool post = head.ToString().StartsWith("POST"), refuse = head.ToString().Contains("/no/");
                string answer = refuse ? "429 Too Many Requests\r\nRetry-After: 3572\r\nContent-Length: 0" : "200 OK\r\nContent-Length: 90000000";
                var bytes = Encoding.ASCII.GetBytes("HTTP/1.1 " + answer + "\r\nConnection: close\r\n\r\n");
                if (refuse || !post) stream.Write(bytes, 0, bytes.Length);
                if (refuse) return;
                int length = post ? int.Parse(System.Text.RegularExpressions.Regex.Match(head.ToString(), @"Content-Length: (\d+)").Groups[1].Value) : 0;
                var block = new byte[25000];
                long moved = 0;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (clock.Elapsed.TotalSeconds < 10)
                {
                    if (post) { int read = stream.Read(block, 0, block.Length); if (read == 0) return; moved += read; }
                    else { stream.Write(block, 0, block.Length); moved += block.Length; }
                    if (post && moved >= length) { bytes = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"); stream.Write(bytes, 0, bytes.Length); return; }
                    double wait = moved / 2500000.0 - clock.Elapsed.TotalSeconds;
                    if (wait > 0) System.Threading.Thread.Sleep((int)(wait * 1000) + 1);
                }
            }
        }
        catch (IOException) { }
    }

    static void TestSpeed()
    {
        var duration = NetworkSpeed.Duration;
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var accept = new System.Threading.Thread(() =>
        {
            try { while (true) { var client = listener.AcceptTcpClient(); new System.Threading.Thread(() => ServeSpeed(client)) { IsBackground = true }.Start(); } }
            catch (System.Net.Sockets.SocketException) { }
        }) { IsBackground = true };
        accept.Start();
        try
        {
            string root = "http://127.0.0.1:" + ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            Func<string, SpeedServer> make = name => new SpeedServer { Name = name, Down = new Uri(root + "/" + name + "/d"), Up = new Uri(root + "/" + name + "/u") };
            NetworkSpeed.Duration = TimeSpan.FromSeconds(3);
            var none = System.Threading.CancellationToken.None;
            var servers = NetworkSpeed.Choose(new List<SpeedServer> { make("no"), make("si") }, none);
            Check(servers.Count == 1 && servers[0].Name == "si" && servers[0].Latency > 0, "velocidad: se salta los servidores que fallan");
            double down = NetworkSpeed.Measure(servers, false, none, null), up = NetworkSpeed.Measure(servers, true, none, null);
            Check(Math.Abs(down - 120) < 18, "velocidad: la bajada se ajusta a la real (120 Mbps, mide " + down.ToString("0") + ")");
            Check(Math.Abs(up - 120) < 18, "velocidad: la subida se ajusta a la real (120 Mbps, mide " + up.ToString("0") + ")");
            var list = NetworkSpeed.Parse("[{\"name\":\"A\",\"server\":\"//a.example/x\",\"dlURL\":\"d.php\",\"ulURL\":\"u.php\"},{\"name\":\"B\",\"server\":\"http://b.example\",\"dlURL\":\"d\",\"ulURL\":\"u\"},"
                + "{\"name\":\"C\",\"server\":\"https://c.example\",\"dlURL\":\"https://otro.example/d\",\"ulURL\":\"u\"},{\"name\":\"D\"}]");
            Check(list.Count == 1 && list[0].Down.AbsoluteUri == "https://a.example/x/d.php", "velocidad: solo admite servidores https bien descritos");
        }
        finally { listener.Stop(); NetworkSpeed.Duration = duration; }
    }

    static void TestExtras(string sandbox)
    {
        string real = History.FilePath;
        History.FilePath = Path.Combine(sandbox, @"historial\h.txt");
        try
        {
            bool empty = History.Read().Count == 0;
            History.Add("Uno", "a\tb\r\nc");
            History.Add("Dos", "ñ");
            var read = History.Read();
            Check(empty && read.Count == 2 && read[0].Section == "Dos" && read[0].Text == "ñ" && read[1].Text == "a b c", "historial: guarda y muestra primero lo último");
            File.WriteAllText(History.FilePath, string.Concat(Enumerable.Repeat("2026-01-01 00:00\tS\t" + new string('x', 80) + "\r\n", 6000)));
            History.Add("Fin", "último");
            Check(new FileInfo(History.FilePath).Length < 400000 && History.Read()[0].Section == "Fin", "historial: no crece sin límite");
            using (File.Open(History.FilePath, FileMode.Open, FileAccess.Read, FileShare.None)) History.Add("X", "bloqueado");
            History.Clear();
            Check(History.Read().Count == 0, "historial: no falla si está en uso, y se puede borrar");
        }
        finally { History.FilePath = real; }

        const string good = "Clipchamp.Clipchamp_4.8.10320.0_x64__yxz26nhyzhsrt";
        int refused = 0;
        foreach (string bad in new[] { null, "", "a'; calc; '", good + "'", good + "\n", "*", "Microsoft.*_1_x64__8wekyb3d8bbwe" })
            try { StoreApps.RemoveArguments(bad); }
            catch (ArgumentException) { refused++; }
        Check(StoreApps.IsValid(good) && refused == 7 && !Winget.IsValidId("A.b\n"), "preinstaladas: solo admite nombres de paquete exactos");
        Check(StoreApps.Packages("Netto.NoExiste_8wekyb3d8bbwe").Count == 0 && StoreApps.List().All(a => a.Family != null && a.Version.Length > 0), "preinstaladas: lee las de este equipo");

        Check(StartupExtras.TaskName("OneDrive Startup Task-S-1-12-1-166-12-30-40") == "OneDrive Startup Task" && StartupExtras.TaskName("G160.0{E2484D30-DBA0-4291-8825-CA2BD00F6BC3}") == "G160.0"
            && StartupExtras.TaskName("{E2484D30-DBA0-4291-8825-CA2BD00F6BC3}").Length == 38, "inicio: nombres de tareas legibles");
        Check(StartupExtras.ServiceExe("\"C:\\a b\\c.exe\" -x") == "C:\\a b\\c.exe" && StartupExtras.ServiceExe(@"C:\a b\c.exe -x") == @"C:\a b\c.exe" && StartupExtras.ServiceExe(@"\??\C:\d.exe") == @"C:\d.exe"
            && StartupExtras.ServiceExe("") == null, "inicio: encuentra el programa de cada servicio");
        Check(StartupExtras.Tasks().Concat(StartupExtras.ServiceList()).All(i => i.Name.Length > 0 && i.Change != null), "inicio: lee las tareas y servicios de este equipo");

        Func<bool, bool, bool, bool, bool, bool, string> why = (link, router, internet, dns, web, portal) =>
            NetworkTest.Conclusion(new NetworkState { Link = link, Router = router, Internet = internet, Dns = dns, Web = web, Portal = portal }).Value;
        Check(why(false, false, false, false, false, false) == "Sin conexión" && why(true, false, false, false, false, false) == "No responde el router"
            && why(true, true, false, false, false, false) == "Sin internet" && why(true, true, true, false, false, false) == "Falla el DNS"
            && why(true, true, true, true, false, false) == "Web bloqueada" && why(true, true, false, true, false, true) == "Falta iniciar sesión"
            && why(true, false, true, true, true, false) == "Todo funciona", "red: dice dónde está el fallo");
        Check(Math.Abs(NetworkSpeed.Mbps(12500000, 1) - 100) < 0.001 && NetworkSpeed.Mbps(5, 0) == 0 && NetworkSpeed.Text(99.6) == "100"
            && NetworkSpeed.Describe(3, 1).Contains("lenta") && NetworkSpeed.Describe(300, 1).Contains("subida es baja") && !NetworkSpeed.Describe(300, 50).Contains("subida es baja"), "velocidad: cálculo y explicación");
        bool cancelled = false;
        try { NetworkSpeed.Servers(new System.Threading.CancellationToken(true)); }
        catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled, "velocidad: se puede detener");
        Check(NetworkTest.Conclusion(new NetworkState { Link = true, Router = true, Web = true, RouterLost = 20 }).Warning, "red: avisa si la conexión es inestable");
    }

    static string Dump(string path)
    {
        using (var k = Registry.CurrentUser.OpenSubKey(path))
        {
            string text = "[" + path + "]\n";
            foreach (string n in k.GetValueNames().OrderBy(x => x, StringComparer.Ordinal))
            {
                object v = k.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                var many = v as Array;
                text += n + "|" + k.GetValueKind(n) + "|" + (many != null ? string.Join(",", many.Cast<object>()) : v) + "\n";
            }
            foreach (string s in k.GetSubKeyNames().OrderBy(x => x, StringComparer.Ordinal)) text += Dump(path + "\\" + s);
            return text;
        }
    }

    static void TestWingetErrors()
    {
        int mismatch = unchecked((int)0x8A15008E);
        Check(Winget.RetryIsUseless(mismatch) && !Winget.Succeeded(mismatch) && Winget.Describe(mismatch).Contains("desinstálalo"),
            "winget: explica el cambio de tipo de instalador");
        Check(!Winget.Summary(0, 2, 0).Contains("errores") && Winget.Summary(1, 0, 1).Contains("1 con errores"),
            "winget: el resumen separa errores de lo que hay que hacer a mano");
        int unsupported = unchecked((int)0x8A150114);
        Check(Winget.RetryIsUseless(unsupported) && Winget.Describe(unsupported).Contains("propio programa")
            && !Winget.RetryIsUseless(unchecked((int)0x8A150101)), "winget: explica cuándo el instalador no admite actualizar");
        var row = new UpdateRow(new AvailableUpdate { Name = "x", Id = "A.b" }) { RetryIsUseless = true };
        row.Selected = true;
        Check(!row.Selected, "winget: no deja repetir lo que exige reinstalar");
        if (Winget.FindExe() == null) return;
        string text = Winget.Describe(unchecked((int)0x8A150102));
        Check(!text.StartsWith("Error 0x") && text.Contains("8A150102"), "winget: describe códigos desconocidos");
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
