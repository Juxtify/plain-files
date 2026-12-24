using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

[assembly: AssemblyTitle("Plain Files")]
[assembly: AssemblyProduct("Plain Files")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace PlainFiles
{
    public static class Theme
    {
        public static bool Dark { get; private set; }

        private static string SettingsFile
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Plain Files", "theme.txt"); }
        }

        public static void Load()
        {
            bool dark = false;
            try { dark = File.Exists(SettingsFile) && File.ReadAllText(SettingsFile).Trim() == "dark"; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            Apply(dark);
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile));
                File.WriteAllText(SettingsFile, Dark ? "dark" : "light");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static void Apply(bool dark)
        {
            Dark = dark;
            Set("Side", dark ? "#252526" : "#F8F9FA");
            Set("Pane", dark ? "#1E1E1E" : "#FFFFFF");
            Set("Line", dark ? "#3A3A3D" : "#E2E8F0");
            Set("Text", dark ? "#D4D4D4" : "#1E293B");
            Set("Muted", dark ? "#9A9A9E" : "#64748B");
            Set("Hover", dark ? "#2F2F32" : "#EEF2F6");
            Set("Selected", dark ? "#37414C" : "#DCE8F5");
            Set("SelectedLine", dark ? "#4E5D6E" : "#B6CCE4");
            Set("Accent", dark ? "#6F9CC4" : "#3B6E9E");
            Set("Scroll", dark ? "#4A4A4E" : "#C5CDD8");
            Set("Warn", dark ? "#D9A066" : "#9A4D0B");
        }

        private static void Set(string key, string color)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            Application.Current.Resources[key] = brush;
        }
    }

    public static class Program
    {
        public static T LoadXaml<T>(string name)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                return (T)XamlReader.Load(stream);
        }

        /// <summary>Usage: PlainFiles.exe [folder]. --shot file.png [--dark] [--select name] [--tidy] renders the window to an image and exits.</summary>
        [STAThread]
        public static void Main(string[] args)
        {
            // Background results must come back to this thread, even before the message loop starts.
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var app = new Application();
            app.DispatcherUnhandledException += OnError;
            app.Resources.MergedDictionaries.Add(LoadXaml<ResourceDictionary>("Theme.xaml"));
            Theme.Load();

            string folder = null, shot = null, select = null, search = null;
            bool tidy = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--shot" && i + 1 < args.Length) shot = args[++i];
                else if (args[i] == "--select" && i + 1 < args.Length) select = args[++i];
                else if (args[i] == "--search" && i + 1 < args.Length) search = args[++i];
                else if (args[i] == "--dark") Theme.Apply(true);
                else if (args[i] == "--light") Theme.Apply(false);
                else if (args[i] == "--tidy") tidy = true;
                else if (Directory.Exists(args[i])) folder = Path.GetFullPath(args[i]);
            }

            var main = new MainController(folder);
            if (shot != null) Snapshot(main, Path.GetFullPath(shot), select, search, tidy);
            app.Run(main.Window);
        }

        private static void Snapshot(MainController main, string file, string select, string search, bool tidy)
        {
            var window = main.Window;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -4000;
            window.ShowInTaskbar = false;
            var timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(2);
            int step = 0;
            Window shown = window;
            timer.Tick += (s, e) =>
            {
                if (step == 0)
                {
                    if (select != null) main.SelectByName(select);
                    if (search != null) main.SetSearch(search);
                    if (tidy) { shown = main.BuildTidyWindow(); shown.WindowStartupLocation = WindowStartupLocation.Manual; shown.Left = -4000; shown.Show(); }
                }
                else
                {
                    var content = (FrameworkElement)shown.Content;
                    var visual = new DrawingVisual();
                    var size = new Size(content.ActualWidth, content.ActualHeight);
                    using (var dc = visual.RenderOpen())
                    {
                        dc.DrawRectangle((Brush)Application.Current.Resources["Pane"], null, new Rect(size));
                        dc.DrawRectangle(new VisualBrush(content), null, new Rect(size));
                    }
                    var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(visual);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(bitmap));
                    using (var output = File.Create(file)) png.Save(output);
                    timer.Stop();
                    Application.Current.Shutdown();
                }
                step++;
            };
            timer.Start();
        }

        private static void OnError(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;
            MessageBox.Show("Something went wrong:\n\n" + e.Exception.Message, "Plain Files", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
