using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;

namespace Netto
{
    public class CategoryRow : INotifyPropertyChanged
    {
        public readonly Category Category;
        readonly bool allowed;
        bool selected, busy;
        string note;
        ScanResult scan;

        public CategoryRow(Category category, bool isAdmin)
        {
            Category = category;
            allowed = isAdmin || !category.NeedsAdmin;
            selected = allowed && category.SelectedByDefault;
            note = category.Description;
        }

        public event PropertyChangedEventHandler PropertyChanged;
        void Changed(string name)
        {
            if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(name));
        }

        public string Name { get { return Category.Name; } }
        public bool Allowed { get { return allowed; } }
        public bool CanSelect { get { return allowed && !busy; } }
        public bool Selected { get { return selected; } set { selected = value; Changed("Selected"); } }
        public bool Busy { set { busy = value; Changed("CanSelect"); Changed("HasFiles"); } }
        public string Note { get { return note; } set { note = value; Changed("Note"); } }
        public bool HasFiles { get { return !busy && scan != null && scan.Files.Count > 0; } }
        public string SizeText { get { return scan == null ? "" : Format.Bytes(scan.Bytes); } }
        public ScanResult Scan
        {
            get { return scan; }
            set { scan = value; Changed("SizeText"); Changed("HasFiles"); }
        }
    }

    /// <summary>Colores del tema para lo que se pinta desde el código.</summary>
    static class Paints
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        public static Brush Make(string light)
        {
            var brush = (Brush)new BrushConverter().ConvertFromString(Theme.Color(light));
            brush.Freeze();
            return brush;
        }

        /// <summary>Barra de título oscura. Las versiones de Windows 10 que no la conocen la dejan clara.</summary>
        public static void DarkTitle(Window window)
        {
            int on = 1;
            DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, 20, ref on, sizeof(int));
        }
    }

    public class MainController
    {
        public readonly Window Window;
        readonly List<CategoryRow> rows;
        readonly TextBlock status, diskText;
        readonly ProgressBar diskBar;
        readonly Button scanButton, cleanButton, cancelButton;
        CancellationTokenSource cancel;

        public MainController()
        {
            using (var xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml"))
            using (var reader = new StreamReader(xaml))
                Window = (Window)XamlReader.Parse(Theme.Xaml(reader.ReadToEnd(), Theme.Dark));
            // En un portátil con la pantalla ampliada la ventana no cabía y el título quedaba fuera.
            Window.Width = Math.Min(Window.Width, SystemParameters.WorkArea.Width);
            Window.Height = Math.Min(Window.Height, SystemParameters.WorkArea.Height);
            if (Theme.Dark) Window.SourceInitialized += (s, e) => Paints.DarkTitle(Window);

            status = Find<TextBlock>("StatusText");
            diskText = Find<TextBlock>("DiskText");
            diskBar = Find<ProgressBar>("DiskBar");
            scanButton = Find<Button>("ScanButton");
            cleanButton = Find<Button>("CleanButton");
            cancelButton = Find<Button>("CancelButton");

            Find<TextBlock>("VersionText").Text = "Versión " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            bool admin = Safety.IsAdmin();
            rows = Catalog.Create().Select(c => new CategoryRow(c, admin)).ToList();
            foreach (var row in rows)
                row.PropertyChanged += (s, e) => { if (e.PropertyName == "Selected") UpdateCleanButton(); };
            Find<ItemsControl>("UserList").ItemsSource = rows.Where(r => !r.Category.NeedsAdmin).ToList();
            Find<ItemsControl>("SystemList").ItemsSource = rows.Where(r => r.Category.NeedsAdmin).ToList();

            var adminButton = Find<Button>("AdminButton");
            adminButton.Visibility = admin ? Visibility.Collapsed : Visibility.Visible;
            adminButton.Click += (s, e) => RestartAsAdmin();

            scanButton.Click += async (s, e) => await ScanAsync();
            cleanButton.Click += async (s, e) => await CleanAsync();
            cancelButton.Click += (s, e) => { if (cancel != null) cancel.Cancel(); };
            Window.AddHandler(Button.ClickEvent, new RoutedEventHandler(OnAnyClick));
            Window.Closing += (s, e) => { if (cancel != null) cancel.Cancel(); };
            new FilePage(Window, "Big", false, UpdateDisk);
            new FilePage(Window, "Dup", true, UpdateDisk);
            new StartupPage(Window, admin);
            new ProgramsPage(Window);
            new UpdatesPage(Window);
            new TransferPage(Window, new InstallPage(Window));
            new MapPage(Window);
            new RegistryPage(Window, admin);
            var home = new HomePage(Window);
            new HomeStatus(Window, home, new ReviewPage(Window, home));
            new ChecksPage(Window, "Sec", Security.Check, "Todo en orden.", new ProcessStartInfo("windowsdefender:") { UseShellExecute = true });
            new ChecksPage(Window, "Fal", () => Failures.Summarize(Failures.List()), "Nada grave ni repetido en los últimos " + Failures.Days + " días.",
                new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "perfmon.exe"), "/rel") { UseShellExecute = true });
            var network = new ChecksPage(Window, "Red", NetworkTest.Check, "La conexión funciona.", new ProcessStartInfo("ms-settings:network") { UseShellExecute = true });
            new HomeNetwork(Window, network, new NetworkSpeedPage(Window));
            new StabilityPage(Window);
            new DevicePage(Window);
            new WifiPage(Window);
            new ExtrasPage(Window);
            new HistoryPage(Window);
            new SpeedPage(Window);
            new ToolsPage(Window);
            new ComputerPage(Window);
            new WindowsPage(Window, admin, RestartAsAdmin);
            new SelfUpdatePage(Window, home, () => cancel != null);
            UpdateDisk();
        }

        T Find<T>(string name) where T : class { return (T)Window.FindName(name); }

        void OnAnyClick(object sender, RoutedEventArgs e)
        {
            var button = e.OriginalSource as Button;
            var row = button == null ? null : button.Tag as CategoryRow;
            if (row != null && row.HasFiles) ShowFiles(row);
        }

        void SetBusy(bool busy)
        {
            foreach (var row in rows) row.Busy = busy;
            scanButton.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
            cancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            UpdateCleanButton();
            if (busy) cleanButton.Visibility = Visibility.Collapsed;
        }

        IEnumerable<CategoryRow> Ready()
        {
            return rows.Where(r => r.Selected && r.Allowed && r.Scan != null && r.Scan.Count > 0);
        }

        void UpdateCleanButton()
        {
            bool scanned = rows.Any(r => r.Scan != null);
            long bytes = Ready().Sum(r => r.Scan.Bytes);
            cleanButton.Visibility = scanned && cancel == null ? Visibility.Visible : Visibility.Collapsed;
            cleanButton.IsEnabled = Ready().Any();
            cleanButton.Content = Ready().Any() ? "Liberar " + Format.Bytes(bytes) : "Limpiar";
            scanButton.Style = (Style)Window.FindResource(scanned ? "Plain" : "Primary");
            scanButton.Content = scanned ? "Volver a analizar" : "Analizar";
        }

        async Task ScanAsync()
        {
            cancel = new CancellationTokenSource();
            var token = cancel.Token;
            foreach (var row in rows) { row.Scan = null; row.Note = row.Category.Description; }
            SetBusy(true);
            string message;
            try
            {
                foreach (var row in rows.Where(r => r.Allowed))
                {
                    status.Text = "Analizando: " + row.Name + "…";
                    var category = row.Category;
                    row.Scan = await Task.Run(() => Cleaner.Scan(category, token), token);
                }
                message = "Se han encontrado " + Format.Bytes(rows.Where(r => r.Scan != null).Sum(r => r.Scan.Bytes))
                    + ". Marca lo que quieras borrar.";
            }
            catch (OperationCanceledException) { message = "Análisis cancelado."; }
            catch (Exception ex) { message = "El análisis ha fallado: " + ex.Message; }
            cancel = null;
            SetBusy(false);
            status.Text = message;
        }

        async Task CleanAsync()
        {
            var chosen = Ready().ToList();
            if (chosen.Count == 0) return;
            if (Winget.Busy) { status.Text = "Espera a que termine la instalación en marcha."; return; }
            string question = "Se van a borrar definitivamente " + Format.Bytes(chosen.Sum(r => r.Scan.Bytes)) + " de:\n\n"
                + string.Join("\n", chosen.Select(r => "•  " + r.Name + " (" + r.SizeText + ")"))
                + "\n\nNo se puede deshacer. ¿Continuar?";
            if (MessageBox.Show(Window, question, "Netto", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) != MessageBoxResult.Yes) return;

            // Los navegadores abiertos tienen sus archivos en uso: se pregunta si Netto puede cerrarlos.
            var open = chosen.Where(r => r.Category.BlockingProcesses.Any(RunningApp.IsOpen)).ToList();
            bool close = false;
            if (open.Count > 0)
            {
                var names = open.Select(r => r.Category.AppName).Distinct().ToList();
                bool one = names.Count == 1;
                var answer = MessageBox.Show(Window, (one ? names[0] + " está abierto" : string.Join(" y ", names) + " están abiertos") + " o en segundo plano. Hay que "
                    + (one ? "cerrarlo" : "cerrarlos") + " para limpiar:\n\n" + string.Join("\n", open.Select(r => "•  " + r.Name))
                    + "\n\nGuarda antes lo que tengas a medias: puede que las pestañas no se vuelvan a abrir solas.\n\n¿Quieres que Netto " + (one ? "lo" : "los") + " cierre?\n\n"
                    + "Sí: " + (one ? "cerrarlo" : "cerrarlos") + " y limpiar todo.\nNo: " + (one ? "dejarlo abierto" : "dejarlos abiertos") + " y limpiar lo demás.\nCancelar: no limpiar nada.",
                    "Netto", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes && answer != MessageBoxResult.No) { status.Text = "Limpieza cancelada. No se ha borrado nada."; return; }
                close = answer == MessageBoxResult.Yes;
            }

            cancel = new CancellationTokenSource();
            var token = cancel.Token;
            SetBusy(true);
            long freed = 0, skipped = 0;
            var cleaned = new List<string>();
            int blocked = 0;
            string error = null;
            try
            {
                if (close)
                {
                    foreach (var app in open.GroupBy(r => r.Category.AppName))
                    {
                        if (token.IsCancellationRequested) break;
                        status.Text = "Cerrando " + app.Key + "…";
                        foreach (string process in app.SelectMany(r => r.Category.BlockingProcesses).Distinct())
                            await Task.Run(() => RunningApp.Close(process, 15));
                    }
                    // Al cerrarse cambian sus archivos: se vuelve a medir para no saltárselos.
                    foreach (var row in open)
                    {
                        if (token.IsCancellationRequested) break;
                        var category = row.Category;
                        row.Scan = await Task.Run(() => Cleaner.Scan(category, CancellationToken.None));
                    }
                }
                foreach (var row in chosen)
                {
                    if (token.IsCancellationRequested) break;
                    status.Text = "Limpiando: " + row.Name + "…";
                    var category = row.Category;
                    var scan = row.Scan;
                    var result = await Task.Run(() => Cleaner.Clean(category, scan, token, null));
                    freed += result.Bytes;
                    if (result.Bytes > 0) cleaned.Add(row.Name);
                    skipped += result.Skipped;
                    if (result.Blocked != null) { blocked++; row.Note = result.Blocked; }
                    else row.Note = "Liberados " + Format.Bytes(result.Bytes)
                        + (result.Skipped > 0 ? ". " + result.Skipped.ToString("N0") + " archivos omitidos: en uso, sin permiso o modificados." : ".");
                    row.Scan = await Task.Run(() => Cleaner.Scan(category, CancellationToken.None));
                }
            }
            catch (Exception ex) { error = ex.Message; }
            if (freed > 0) History.Add("Limpieza", "Liberados " + Format.Bytes(freed) + ": " + string.Join(", ", cleaned) + ".");
            bool cancelled = token.IsCancellationRequested;
            cancel = null;
            SetBusy(false);
            UpdateDisk();
            status.Text = (error != null ? "La limpieza se ha interrumpido: " + error + " " : cancelled ? "Limpieza cancelada. " : "")
                + "Liberados " + Format.Bytes(freed) + "."
                + (skipped > 0 ? " Omitidos " + skipped.ToString("N0") + " archivos." : "")
                + (blocked > 0 ? " Categorías omitidas: " + blocked + "." : "");
        }

        void ShowFiles(CategoryRow row)
        {
            var list = new ListBox
            {
                BorderThickness = new Thickness(0),
                ItemsSource = row.Scan.Files.OrderByDescending(f => f.Size)
                    .Select(f => Format.Bytes(f.Size).PadLeft(9) + "   " + f.Path).ToList(),
                FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 12,
                Background = Paints.Make("#FFFFFF"), Foreground = Paints.Make("#17212B")
            };
            var files = new Window
            {
                Title = row.Name + ": " + row.Scan.Count.ToString("N0") + " archivos, " + row.SizeText,
                Owner = Window, Width = 900, Height = 520, Content = list,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false
            };
            if (Theme.Dark) files.SourceInitialized += (s, e) => Paints.DarkTitle(files);
            files.ShowDialog();
        }

        void UpdateDisk()
        {
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                diskText.Text = Format.Bytes(drive.AvailableFreeSpace) + " libres de " + Format.Bytes(drive.TotalSize)
                    + " en " + drive.Name.TrimEnd('\\');
                diskBar.Value = 1 - (double)drive.AvailableFreeSpace / drive.TotalSize;
            }
            catch (IOException) { diskText.Text = ""; }
        }

        void RestartAsAdmin()
        {
            if (cancel != null || Winget.Busy) return;
            try
            {
                Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location) { UseShellExecute = true, Verb = "runas" });
                Window.Close();
            }
            catch (Win32Exception) { status.Text = "No se ha concedido el permiso de administrador."; }
        }
    }

    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == WindowsExtra.Switch) return WindowsExtra.RunElevated(args);
            var app = new Application();
            app.DispatcherUnhandledException += (s, e) =>
            {
                MessageBox.Show("Error inesperado: " + e.Exception.Message, "Netto", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
                app.Shutdown(1);
            };
            return app.Run(new MainController().Window);
        }
    }
}
