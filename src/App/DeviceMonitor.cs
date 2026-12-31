using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

sealed class ScanReport
{
    public readonly bool Failed;
    public readonly string StatusMessage;

    public ScanReport(bool failed, string statusMessage)
    {
        Failed = failed;
        StatusMessage = statusMessage;
    }
}

// Вирішує, коли опитувати пристрої, і тримає останні показники. Нічого не знає про вікна.
// Усі методи й події працюють у потоці, з якого викликано Start (потік інтерфейсу).
sealed class DeviceMonitor : IDisposable
{
    // Приймачі, що засинають разом із пристроєм: їх опитуємо частіше, доки заряд не з’явиться.
    private static readonly string[] SleepingReceivers = { "3151:402D", "03F0:06BE", "03F0:02CC" };
    private readonly Func<Task<ScanResult>> scan;
    private readonly Func<ISet<string>, IEnumerable<Reading>> probe;
    private readonly LastCharge lastCharge = new LastCharge();
    private readonly System.Windows.Forms.Timer periodic = new System.Windows.Forms.Timer { Interval = 30000 };
    private readonly System.Windows.Forms.Timer receiverProbe = new System.Windows.Forms.Timer { Interval = 3500 };
    private readonly System.Windows.Forms.Timer debounce = new System.Windows.Forms.Timer { Interval = 350 };
    private SynchronizationContext context;
    private IDisposable connections;
    private IList<Reading> readings = new Reading[0];
    private bool scanning, probing, pending, disposed;
    private Task refreshWork, probeWork;

    public event Action ScanStarted;
    public event Action<ScanReport> ScanCompleted;

    public DeviceMonitor(Func<Task<ScanResult>> scan, Func<ISet<string>, IEnumerable<Reading>> probe)
    {
        this.scan = scan;
        this.probe = probe;
        periodic.Tick += delegate { Refresh(); };
        receiverProbe.Tick += delegate { ProbeSleepingReceivers(); };
        debounce.Tick += delegate { debounce.Stop(); Refresh(); };
    }

    public IList<Reading> Readings { get { return readings; } }
    public bool FirstScanCompleted { get; private set; }

    public void Start(Func<Action, IDisposable> watchConnections)
    {
        context = SynchronizationContext.Current;
        periodic.Start();
        if (probe != null) receiverProbe.Start();
        if (watchConnections != null) connections = watchConnections(RefreshSoon);
        Refresh();
    }

    public void Refresh()
    {
        if (disposed) return;
        if (scanning || probing) { pending = true; return; }
        refreshWork = Scan();
    }

    // Кілька сповіщень про підключення поспіль зливаються в одне опитування. Можна викликати з будь-якого потоку.
    public void RefreshSoon()
    {
        if (disposed) return;
        if (context != null && SynchronizationContext.Current != context)
        {
            context.Post(delegate { RefreshSoon(); }, null);
            return;
        }
        debounce.Stop();
        debounce.Start();
    }

    public async Task<IList<Reading>> RefreshAndWait()
    {
        if (probing && probeWork != null) await probeWork;
        if (!scanning) Refresh();
        if (refreshWork != null) await refreshWork;
        return readings;
    }

    private async Task Scan()
    {
        scanning = true;
        if (ScanStarted != null) ScanStarted();
        ScanReport report;
        try
        {
            var result = await scan();
            if (disposed) return;
            readings = lastCharge.Merge(result.Readings, DateTimeOffset.Now);
            report = new ScanReport(false, result.StatusMessage);
        }
        catch (Exception error)
        {
            if (disposed) return;
            AppLog.Write("Опитування пристроїв", error);
            readings = readings.Select(reading => reading.WithoutFreshTelemetry()).ToList();
            report = new ScanReport(true, null);
        }
        finally { scanning = false; }
        FirstScanCompleted = true;
        // Помилка в обробнику не має губитися в завданні, яке ніхто не очікує, і не має зупиняти наступні опитування.
        try { if (ScanCompleted != null) ScanCompleted(report); }
        catch (Exception error) { AppLog.Write("Показ результатів опитування", error); }
        RefreshIfPending();
    }

    private void ProbeSleepingReceivers()
    {
        if (scanning || probing || disposed) return;
        var candidates = new HashSet<string>(readings.Where(reading =>
                (reading.IsStale || !reading.Level.HasValue) && SleepingReceivers.Contains(reading.ProductCode))
            .Select(reading => reading.Id), StringComparer.OrdinalIgnoreCase);
        if (candidates.Count == 0) return;
        var receivers = new HashSet<string>(candidates.Select(id => id.EndsWith(":keyboard", StringComparison.OrdinalIgnoreCase)
            ? id.Substring(0, id.Length - ":keyboard".Length) : id), StringComparer.OrdinalIgnoreCase);
        probeWork = Probe(candidates, receivers);
    }

    private async Task Probe(HashSet<string> candidates, HashSet<string> receivers)
    {
        probing = true;
        try
        {
            var found = await Task.Run(() => probe(receivers).ToList());
            if (!disposed && found.Any(reading => candidates.Contains(reading.Id) && reading.Level.HasValue)) pending = true;
        }
        catch (System.ComponentModel.Win32Exception) { } // Наступне опитування повторить спробу.
        finally { probing = false; RefreshIfPending(); }
    }

    private void RefreshIfPending()
    {
        if (disposed || !pending) return;
        pending = false;
        Refresh();
    }

    public void Dispose()
    {
        disposed = true;
        periodic.Dispose();
        receiverProbe.Dispose();
        debounce.Dispose();
        if (connections != null) connections.Dispose();
    }
}
