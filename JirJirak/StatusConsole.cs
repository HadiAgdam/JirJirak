using System.Collections.Concurrent;

namespace JirJirak;

public sealed record ServiceStatus(string State, DateTimeOffset? LastRequest, double? DurationSeconds,
    DateTimeOffset? NextRequest, double IntervalMinutes, string Result);

public sealed class StatusConsole
{
    private readonly ConcurrentDictionary<string, ServiceStatus> services = new();
    public void Set(string url, ServiceStatus status) => services[url] = status;
    public void Remove(string url) => services.TryRemove(url, out _);
    public async Task RunAsync(CancellationToken cancellation)
    {
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                if (!Console.IsOutputRedirected)
                {
                    try
                    {
                        Console.Clear();
                        Console.WriteLine("JirJirak | " + FormatTime(DateTimeOffset.UtcNow) + " Iran | Ctrl+C to stop");
                        Console.WriteLine("Responses: " + Path.Combine(AppContext.BaseDirectory, "Logs"));
                        foreach (var item in services.OrderBy(x => x.Key))
                        {
                            var s = item.Value;
                            var elapsed = s.State == "Running" && s.LastRequest.HasValue
                                ? (DateTimeOffset.UtcNow - s.LastRequest.Value).TotalSeconds : s.DurationSeconds;
                            Console.WriteLine($"\n{item.Key}\n  {s.State} | Last: {FormatTime(s.LastRequest)} | Duration: {elapsed?.ToString("F2") ?? "-"}s | Every: {s.IntervalMinutes}m\n  Result: {s.Result} | Next: {FormatTime(s.NextRequest)}");
                        }
                    }
                    catch (Exception ex) when (BestEffortTextWriter.IsOutputFailure(ex)) { }
                }
                await Task.Delay(1000, cancellation);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    }
    private static string FormatTime(DateTimeOffset? time) => time.HasValue
        ? TimeZoneInfo.ConvertTime(time.Value, IranTime.Zone).ToString("yyyy-MM-dd HH:mm:ss") : "-";
}
