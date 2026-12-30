using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OptScalerNR.Launcher
{
    public static class Program
    {
        public static DateTime StartedUtc { get; private set; }
        static ImageSource _windowIcon;
        static ImageSource _titleIcon;
        static bool _iconLoaded;

        static string ReadProductVersion()
        {
            var asm = Assembly.GetExecutingAssembly();
            var infoAttr = (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
                asm, typeof(AssemblyInformationalVersionAttribute));
            if (infoAttr != null && !string.IsNullOrWhiteSpace(infoAttr.InformationalVersion))
                return infoAttr.InformationalVersion.Trim();
            var ver = asm.GetName().Version;
            return ver != null ? ver.ToString() : "0.0.0";
        }

        static void EnableLongPaths()
        {
            try
            {
                AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
                AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
            }
            catch { }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            EnableLongPaths();
            StartedUtc = DateTime.UtcNow;
            if (args != null && args.Length == 1 &&
                (string.Equals(args[0], "--version", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(args[0], "-V", StringComparison.Ordinal)))
            {
                Console.WriteLine("RedOtter " + ReadProductVersion());
                return 0;
            }
            if (LauncherUpdateManager.TryMigrateLegacyExeName(args)) return 0;
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            var window = MainController.Create(args);
            window.Loaded += delegate { LauncherUpdateManager.ConfirmLauncherStarted(); };
            app.MainWindow = window;
            window.Show();
            return app.Run();
        }

        public static Stream OpenXaml(string name)
        {
            var asm = Assembly.GetExecutingAssembly();
            var resourceName = "OptScalerNR.Launcher." + name;
            var stream = asm.GetManifestResourceStream(resourceName);
            if (stream != null) return stream;
            stream = asm.GetManifestResourceStream(resourceName + ".gz");
            if (stream == null)
                throw new FileNotFoundException("Missing embedded XAML " + name);
            return new GZipStream(stream, CompressionMode.Decompress);
        }

        public static ImageSource LoadWindowIcon()
        {
            EnsureIconsLoaded();
            return _windowIcon;
        }

        public static ImageSource LoadTitleIcon()
        {
            EnsureIconsLoaded();
            return _titleIcon;
        }

        static void EnsureIconsLoaded()
        {
            if (_iconLoaded) return;
            _iconLoaded = true;
            var asm = Assembly.GetExecutingAssembly();
            using (var res = asm.GetManifestResourceStream("OptScalerNR.Launcher.app.ico"))
            {
                if (res == null) return;
                var ms = new MemoryStream();
                res.CopyTo(ms);
                ms.Position = 0;
                var decoder = new IconBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                if (decoder.Frames == null || decoder.Frames.Count == 0) return;
                BitmapFrame best = decoder.Frames[0];
                foreach (var frame in decoder.Frames)
                {
                    if (frame.CanFreeze) frame.Freeze();
                    if (frame.PixelWidth > best.PixelWidth) best = frame;
                }
                _windowIcon = decoder.Frames[0];
                _titleIcon = best;
            }
        }
    }
}
