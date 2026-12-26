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
