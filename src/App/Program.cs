using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// Версію змінюйте тут і в app.manifest: build.ps1 перевіряє, що вони збігаються.
[assembly: System.Reflection.AssemblyVersion("1.5.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.5.0.0")]
[assembly: System.Reflection.AssemblyTitle("PeripheralBattery")]
[assembly: System.Reflection.AssemblyDescription("Заряд підключених пристроїв на панелі завдань Windows")]

sealed class AppOptions
{
    public bool Background, Demo;
    public string SettingsFile;
}

static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var ukrainian = CultureInfo.GetCultureInfo("uk-UA");
        Thread.CurrentThread.CurrentCulture = ukrainian;
        Thread.CurrentThread.CurrentUICulture = ukrainian;
        bool scanOnly = args.Length == 2 && args[0] == "--scan";
        if (!WindowsCompatibility.HasFramework48())
        {
            const string message = "Щоб запустити програму, установіть .NET Framework 4.8 або новішу версію.";
            if (scanOnly) File.WriteAllText(args[1], message);
            else MessageBox.Show(message, "Заряд пристроїв", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Environment.ExitCode = 1;
            return;
        }
        if (scanOnly)
        {
            Environment.ExitCode = WriteScan(args[1]);
            return;
        }

        var options = new AppOptions { Demo = args.Contains("--demo") };
        options.Background = args.Contains("--background") || (!options.Demo && LoginStartup.IsStartupActivation());
        // Демо-режим не торкається справжніх налаштувань і може працювати поруч з основним екземпляром.
        options.SettingsFile = options.Demo
            ? Path.Combine(Path.GetTempPath(), "PeripheralBattery.Demo", "settings.xml")
            : WindowsCompatibility.SettingsFile();

        using (var instance = new SingleInstance(options.Demo ? "PeripheralBattery.Demo" : "PeripheralBattery"))
        {
            if (!instance.IsFirst)
            {
                if (!options.Background) instance.RequestShow();
                return;
            }
            AppLog.Start(Path.GetDirectoryName(options.SettingsFile));
            // Застосунок працює у фоні, тож помилка в одному обробнику не має закривати віджет: записуємо її й працюємо далі.
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e) { AppLog.Write("Інтерфейс", e.Exception); };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                AppLog.Write("Аварійне завершення: " + e.ExceptionObject);
            };
            TaskScheduler.UnobservedTaskException += delegate(object sender, UnobservedTaskExceptionEventArgs e)
            {
                AppLog.Write("Фонове завдання", e.Exception);
                e.SetObserved();
            };

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (options.Demo)
            {
                try { File.Delete(options.SettingsFile); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            var window = new BatteryWindow(options);
            instance.OnShowRequested(window.ShowFromAnotherInstance);
            Application.Run(window);
        }
    }

    private static int WriteScan(string file)
    {
        try
        {
            var scan = Hardware.Scan().GetAwaiter().GetResult();
            var rows = scan.Readings.Select(row => string.Join("\t", row.Name, row.Connection,
                (row.Level.HasValue ? row.PercentText : row.Status) +
                (row.Charging == true ? " · Заряджається" : row.Charging == false ? " · Не заряджається" : "")));
            if (scan.StatusMessage != null) rows = rows.Concat(new[] { scan.StatusMessage });
            File.WriteAllLines(file, rows);
            return 0;
        }
        catch (Exception error)
        {
            File.WriteAllText(file, error.ToString());
            return 1;
        }
    }
}
