using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using ArtCore.Notepad.Core;
using Microsoft.Win32;

namespace ArtCore.Notepad
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Crash(e.ExceptionObject as Exception);
            try { return new App().Start(args); }
            catch (Exception ex) { Crash(ex); return 2; }
        }

        public static void Crash(Exception? ex)
        {
            try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "artcore_notepad_crash.txt"), DateTime.Now + " " + AppInfo.Version + " " + ex + Environment.NewLine); }
            catch (Exception) { }
        }
    }

    sealed class App : Application
    {
        public static Settings Settings { get; private set; } = new Settings();
        public static bool SelfTestMode;
        static MainWindow? _window;
        static Mutex? _mutex;

        public int Start(string[] argv)
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            DispatcherUnhandledException += (s, e) =>
            {
                Program.Crash(e.Exception);
                if (SelfTestMode) return;
                e.Handled = true;       // the texts are more important than the mistake: go on, say what happened
                _window?.Info(Loc.T("app.error", e.Exception.Message));
            };
            var args = argv.ToList();
            bool self = args.Remove("--selftest");
            bool quick = args.Remove("--starttest");
            SelfTest.OnlyWindow = args.Remove("--part35");
            SelfTest.Only39 = args.Remove("--part39");
            SelfTest.Only40 = args.Remove("--part40");
            SelfTest.Only41 = args.Remove("--part41");
            string? shots = null;
            int si = args.IndexOf("--screenshot");
            if (si >= 0 && si + 1 < args.Count) { shots = args[si + 1]; args.RemoveRange(si, 2); }
            SelfTestMode = self || quick || shots != null;
            if (SelfTestMode)
            {
                var dir = Path.Combine(Path.GetTempPath(), "artcore_notepad_selftest_data");
                try { if (!quick && Directory.Exists(dir)) Directory.Delete(dir, true); } catch (IOException) { }
                AppPaths.Override(dir);
            }
            else if (!SingleInstance.First(args, Dispatcher, a => _window?.FromOutside(a))) return 0;
            if (!SelfTestMode) _mutex = new Mutex(false, "ArtCoreNotepadMutex");      // setup.iss closes the program before updating

            Settings = Settings.Load();
            if (Settings.Language.Length == 0)
                Settings.Language = SelfTestMode || "ru uk be bg".Contains(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) ? "ru" : "en";
            Loc.SetLanguage(Settings.Language);
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            Native.DarkApp();
            Themes();
            Ui.LoadStyles();
            _window = new MainWindow();
            MainWindow = _window;
            _window.Show();
            if (SelfTestMode) Dispatcher.BeginInvoke(new Action(() => SelfTest.Run(_window, shots, quick)));
            else _window.Started(args);
            return Run();
        }

        public static void Themes()
        {
            ThemeDef.LoadAll(AppPaths.ThemesDir, AppPaths.UserThemesDir);
            Ui.SetTheme(ThemeDef.Pick(Settings.Theme, SystemDark()));
        }

        public static bool SystemDark()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
            }
            catch (Exception) { return false; }
        }
    }

    /// <summary>One window for the user: a second start hands its files over to the first one.</summary>
    static class SingleInstance
    {
        static Mutex? _first;

        public static bool First(List<string> args, Dispatcher ui, Action<List<string>> got)
        {
            // a portable copy and an installed one have different data, so they are different programs
            var id = WindowsIdentity.GetCurrent().User?.Value + "_" + (uint)AppPaths.DataDir.ToLowerInvariant().Aggregate(17, (h, c) => unchecked(h * 31 + c));
            var name = "ArtCoreNotepad_" + id;
            _first = new Mutex(true, @"Local\" + name, out bool created);
            // file names are completed here: the first copy has another current folder
            var full = args.Select(a => a.StartsWith("-") ? a : FullPath(a)).ToList();
            if (!created && Send(name, full)) return false;
            new Thread(() => Listen(name, ui, got)) { IsBackground = true, Name = "single instance" }.Start();
            for (int i = 0; i < args.Count; i++) args[i] = full[i];
            return true;
        }

        static string FullPath(string p)
        {
            try { return Path.GetFullPath(p); } catch (Exception) { return p; }
        }

        static bool Send(string name, List<string> args)
        {
            try
            {
                using (var p = new NamedPipeClientStream(".", name, PipeDirection.Out))
                {
                    p.Connect(3000);
                    foreach (var other in Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName)) Native.AllowSetForegroundWindow(other.Id);
                    var b = Encoding.UTF8.GetBytes(string.Join("\n", args));
                    p.Write(b, 0, b.Length);
                    return true;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is TimeoutException || ex is UnauthorizedAccessException) { return false; }
        }

        static void Listen(string name, Dispatcher ui, Action<List<string>> got)
        {
            while (true)
            {
                try
                {
                    using (var p = new NamedPipeServerStream(name, PipeDirection.In, 1))
                    {
                        p.WaitForConnection();
                        using (var r = new StreamReader(p, Encoding.UTF8))
                        {
                            var a = r.ReadToEnd().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                            ui.BeginInvoke(new Action(() => got(a)));
                        }
                    }
                }
                catch (IOException) { Thread.Sleep(500); }
            }
        }
    }

    static class Updater
    {
        static WebClient Client()
        {
            var c = new WebClient { Encoding = Encoding.UTF8 };
            c.Headers[HttpRequestHeader.UserAgent] = "ArtCoreNotepad/" + AppInfo.Version;
            return c;
        }

        /// <summary>Null = this is the newest version.</summary>
        public static Task<UpdateInfo?> Check() => Task.Run(() =>
        {
            using (var c = Client())
            {
                c.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                try { return Updates.FromReleaseJson(c.DownloadString(Updates.Api), AppInfo.Version); }
                catch (WebException ex) when ((ex.Response as HttpWebResponse)?.StatusCode == HttpStatusCode.NotFound) { return null; }     // no releases yet
            }
        });

        public static async Task<string> Download(UpdateInfo u, Action<int> progress)
        {
            var path = Path.Combine(Path.GetTempPath(), "ArtCoreNotepad-Setup-" + string.Join(".", Updates.Parse(u.Version)) + ".exe");
            using (var c = Client())
            {
                c.DownloadProgressChanged += (s, e) => progress(e.ProgressPercentage);
                await c.DownloadFileTaskAsync(new Uri(u.Url), path);
            }
            if (u.Size > 0 && new FileInfo(path).Length != u.Size) { File.Delete(path); throw new IOException(Loc.T("update.incomplete")); }
            return path;
        }

        /// <summary>Starts the installer a moment after the program has gone; setup.iss starts the program again.</summary>
        public static void Install(string path) =>
            Process.Start(new ProcessStartInfo("cmd.exe", "/d /s /c \"ping -n 3 127.0.0.1 >nul & start \"\" \"" + path + "\" /SILENT /SP- /NOCANCEL /CLOSEAPPLICATIONS\"")
                { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
    }
}
