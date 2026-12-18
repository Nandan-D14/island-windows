using System.Management;

namespace Island;

// Called only when a visible system widget asks for metrics. Keep WMI off the UI thread.
static class WidgetTelemetry
{
    internal record Sample(double? DiskMiBs = null, double? GpuPct = null);
    static Sample _last = new();
    static long _next;
    static bool _running;

    public static Sample Latest()
    {
        if (!_running && Environment.TickCount64 >= _next)
        {
            _running = true;
            _ = RefreshAsync();
        }
        return _last;
    }

    static async Task RefreshAsync()
    {
        try
        {
            _last = await Task.Run(() => new Sample(
                Measure("SELECT DiskBytesPersec FROM Win32_PerfFormattedData_PerfDisk_PhysicalDisk WHERE Name='_Total'",
                    "DiskBytesPersec") / 1048576d,
                Measure("SELECT Name, UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine",
                    "UtilizationPercentage", gpu: true)));
        }
        finally
        {
            _next = Environment.TickCount64 + 3500;
            _running = false;
        }
    }

    static double? Measure(string query, string field, bool gpu = false)
    {
        try
        {
            using var search = new ManagementObjectSearcher(query);
            search.Options.Timeout = TimeSpan.FromSeconds(2);
            using var rows = search.Get();
            var engines = new Dictionary<string, double>();
            foreach (ManagementBaseObject row in rows)
            {
                using (row)
                {
                    if (row[field] == null) continue;
                    double value = Convert.ToDouble(row[field]);
                    if (!gpu) return value;
                    var name = row["Name"]?.ToString() ?? "";
                    int offset = name.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
                    if (offset < 0) continue;
                    // Engine counters are per process. Sum across processes, then show the busiest engine.
                    string id = name[offset..];
                    engines[id] = engines.GetValueOrDefault(id) + value;
                }
            }
            return engines.Count == 0 ? null : Math.Clamp(engines.Values.Max(), 0, 100);
        }
        catch (Exception) { return null; } // Optional counters depend on the driver and WMI service.
    }
}
