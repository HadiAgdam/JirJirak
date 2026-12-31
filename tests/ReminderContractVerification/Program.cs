using JirJirak;
using System.Net;
using System.Text;

var root = Path.Combine(Path.GetTempPath(), "JirJirakLogs_" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var endpoint = new Uri("https://example.invalid/Reminders/Remind");
    var time = DateTimeOffset.Parse("2026-12-25T06:49:24Z");
    var path = EndpointLogWriter.LogPath(root, endpoint, time);
    Check(path == Path.Combine(root, "example.invalid__Reminders__Remind", "1405", "10", "04.txt"), "readable project and endpoint folders without scheme or hash");
    Check(path.EndsWith(Path.Combine("1405", "10", "04.txt")), "Iran Persian-calendar daily path");
    Check(EndpointLogWriter.LogPath(root, endpoint, DateTimeOffset.Parse("2026-12-25T20:30:00Z")).EndsWith(Path.Combine("1405", "10", "05.txt")), "rotation at midnight Iran");
    Check(path != EndpointLogWriter.LogPath(root, new Uri("https://dev.example.invalid/Reminders/Remind"), time), "development has separate logs");
    Check(path != EndpointLogWriter.LogPath(root, new Uri("https://example.invalid/Reminders_Remind"), time), "sanitized URLs cannot collide");
    var rootEndpoint = new Uri("https://test.com");
    var numericEndpoint = new Uri("https://test.com/1405/");
    Check(EndpointLogWriter.LogPath(root, rootEndpoint, time) == Path.Combine(root, "test.com", "1405", "10", "04.txt"), "root endpoint has its own flat folder");
    Check(EndpointLogWriter.LogPath(root, numericEndpoint, time) == Path.Combine(root, "test.com__1405", "1405", "10", "04.txt"), "numeric endpoint stays outside date hierarchy");
    Check(EndpointLogWriter.LogPath(root, new Uri("https://test.com/a/b"), time) != EndpointLogWriter.LogPath(root, new Uri("https://test.com/a__b"), time), "literal double underscores do not collide with URL separators");
    var boundaryUrls = new[] { rootEndpoint, numericEndpoint, new Uri("https://test.com/_logs/"), new Uri("https://test.com/_LOGS/"), new Uri("https://test.com/_logs/1405/10/04.txt/") };
    foreach (var url in boundaryUrls)
    {
        using var boundaryLog = new EndpointLogWriter(root, url, () => time);
        boundaryLog.WriteLine("boundary test");
        Check(boundaryLog.LastError == null, "endpoint cannot collide with date files: " + url.AbsolutePath);
    }
    using var log = new EndpointLogWriter(root, endpoint, () => time);
    var body = """
    {"executedAtUtc":"2026-12-25T06:49:24Z","upcomingExamsFound":1,"upcomingClassesFound":0,"exam24HourEligible":1,"exam1HourEligible":0,"class1HourEligible":0,"studentsIdentified":200,"smsAttempted":200,"smsAccepted":0,"smsFailed":200,"meetingsMarkedReminded":0,"meetingsWithoutStudents":0,"invalidPhoneNumbersSkipped":0,"providerFailures":1,"lockAcquired":true,"smsOutcomeUnknown":0,"providerFailureDetails":[{"providerResponse":"418 provider reason","futureField":"keep-me"}]}
    """;
    using var client = new HttpClient(new FakeHandler(HttpStatusCode.BadGateway, body));
    var result = await WorkerRequest.SendAsync(client, endpoint, null, TimeSpan.FromSeconds(2), true, default, log, log);
    Check(result == WorkerRequestOutcome.Failed, "HTTP 502 remains failed");
    var text = File.ReadAllText(path);
    Check(text.Contains(body) && text.Contains("keep-me"), "full response preserves provider reasons and unknown fields");
    using var otherClient = new HttpClient(new FakeHandler(HttpStatusCode.OK, "ordinary endpoint body secret-token"));
    await WorkerRequest.SendAsync(otherClient, endpoint, "secret-token", TimeSpan.FromSeconds(2), false, default, log, log);
    text = File.ReadAllText(path);
    Check(text.Contains(body) && text.Contains("ordinary endpoint body [redacted-token]") && !text.Contains("secret-token"), "all endpoints append bodies and redact configured token");
    using var slow = new HttpClient(new FakeHandler(HttpStatusCode.OK, "", true));
    result = await WorkerRequest.SendAsync(slow, endpoint, null, TimeSpan.FromMilliseconds(20), false, default, log, log);
    Check(result == WorkerRequestOutcome.TimedOut && File.ReadAllText(path).Contains("timed out"), "timeout recorded without retry");
    using var oversized = new HttpClient(new FakeHandler(HttpStatusCode.OK, new string('x', 65537)));
    result = await WorkerRequest.SendAsync(oversized, endpoint, null, TimeSpan.FromSeconds(2), false, default, log, log);
    Check(result == WorkerRequestOutcome.Completed && File.ReadAllText(path).Contains("[truncated at 64 KiB]"), "ordinary oversized body is bounded without changing HTTP success");
    result = await WorkerRequest.SendAsync(oversized, endpoint, null, TimeSpan.FromSeconds(2), true, default, log, log);
    Check(result == WorkerRequestOutcome.ProtocolFailure, "oversized reminder JSON is not treated as success");
    var blocker = Path.Combine(root, "file"); File.WriteAllText(blocker, "blocker");
    using var brokenLog = new EndpointLogWriter(blocker, endpoint, () => time);
    brokenLog.WriteLine("test");
    Check(brokenLog.LastError != null, "disk errors reported without crashing scheduler");
    var originalError = Console.Error;
    try
    {
        Console.SetError(new BrokenWriter());
        using var unavailableLog = new EndpointLogWriter(blocker, endpoint, () => time);
        unavailableLog.WriteLine("must survive both disk and console failure");
        Check(unavailableLog.LastError != null, "disk failure survives an unavailable diagnostic console");
    }
    finally { Console.SetError(originalError); }

    using var healthy = new HttpClient(new FakeHandler(HttpStatusCode.OK, "done"));
    result = await WorkerRequest.SendAsync(healthy, endpoint, null, TimeSpan.FromSeconds(2), false,
        default, new BrokenWriter(), new BrokenWriter());
    Check(result == WorkerRequestOutcome.Completed, "logging failure cannot change a successful request or crash it");
    foreach (var failure in new Exception[] { new IOException(), new UnauthorizedAccessException(),
        new ObjectDisposedException("console"), new InvalidOperationException(), new NotSupportedException() })
    {
        result = await WorkerRequest.SendAsync(healthy, endpoint, null, TimeSpan.FromSeconds(2), false,
            default, new BrokenWriter(failure), new BrokenWriter(failure));
        Check(result == WorkerRequestOutcome.Completed, "unavailable output is isolated: " + failure.GetType().Name);
    }

    result = await WorkerRequest.SendAsync(slow, endpoint, null, TimeSpan.FromMilliseconds(20), false,
        default, new BrokenWriter(), new BrokenWriter());
    Check(result == WorkerRequestOutcome.TimedOut, "unavailable diagnostics preserve timeout outcome");
    using var cancelled = new CancellationTokenSource();
    cancelled.Cancel();
    result = await WorkerRequest.SendAsync(slow, endpoint, null, TimeSpan.FromSeconds(2), false,
        cancelled.Token, new BrokenWriter(), new BrokenWriter());
    Check(result == WorkerRequestOutcome.Cancelled, "unavailable diagnostics preserve shutdown cancellation");

    using var slowBody = new HttpClient(new BodyHandler(new SlowBodyStream()));
    result = await WorkerRequest.SendAsync(slowBody, endpoint, null, TimeSpan.FromMilliseconds(20), false,
        default, log, log);
    Check(result == WorkerRequestOutcome.TimedOut, "deadline also bounds a stalled response body");
    using var failedBody = new HttpClient(new BodyHandler(new FailedBodyStream()));
    result = await WorkerRequest.SendAsync(failedBody, endpoint, null, TimeSpan.FromSeconds(2), false,
        default, new BrokenWriter(), new BrokenWriter());
    Check(result == WorkerRequestOutcome.Failed, "broken response stream survives unavailable diagnostics");
    result = await WorkerRequest.SendAsync(healthy, endpoint, null, TimeSpan.FromSeconds(2), false, default, log, log);
    Check(result == WorkerRequestOutcome.Completed, "later requests still succeed after output, timeout and transport failures");

    var lookups = new List<string>();
    var fallback = IranTime.Resolve(id => { lookups.Add(id); throw new TimeZoneNotFoundException(); });
    Check(lookups.SequenceEqual(new[] { "Iran Standard Time", "Asia/Tehran" }) &&
        TimeZoneInfo.ConvertTime(time, fallback).Offset == TimeSpan.FromMinutes(210),
        "missing zone data falls back to current Iran offset after trying both identifiers");
    var corruptFallback = IranTime.Resolve(_ => throw new InvalidTimeZoneException());
    Check(corruptFallback.BaseUtcOffset == TimeSpan.FromMinutes(210), "corrupt zone data cannot crash logging");
    var iana = IranTime.Resolve(id => id == "Asia/Tehran" ? fallback : throw new TimeZoneNotFoundException());
    Check(ReferenceEquals(iana, fallback), "IANA time zone used when Windows identifier is unavailable");
}
finally { Directory.Delete(root, true); }

static void Check(bool condition, string label)
{
    if (!condition) throw new Exception(label);
    Console.WriteLine("PASS: " + label);
}
sealed class FakeHandler(HttpStatusCode status, string body, bool slow = false) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (slow) await Task.Delay(TimeSpan.FromSeconds(5), token);
        return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}

sealed class BrokenWriter(Exception? failure = null) : TextWriter
{
    public override Encoding Encoding => Encoding.UTF8;
    public override void WriteLine(string? value) => throw failure ?? new IOException("Console pipe closed");
}

sealed class BodyHandler(Stream body) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) });
}

class FailedBodyStream : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => throw new NotSupportedException();
    public override int Read(byte[] buffer, int offset, int count) => throw new IOException("Response connection closed");
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

sealed class SlowBodyStream : FailedBodyStream
{
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        return 0;
    }
}
