
using System.Text.Json;

class MainClass
{
    private const double DefaultDuration = 10;

    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    public static async Task Main()
    {
        using var shutdown = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; shutdown.Cancel(); };
        var configPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");

        using var client = new HttpClient(
            new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

        Console.WriteLine($"Reading configuration from {configPath}");

        var targets = new Dictionary<string, TargetState>();

        while (!shutdown.IsCancellationRequested)
        {
            var settings = await ReadSettings(configPath);

            if (settings != null)
            {
                var activeTargets = new HashSet<string>();

                foreach (var target in settings.Targets ?? [])
                {
                    if (target?.Enabled != true)
                        continue;

                    if (!Uri.TryCreate(
                            target.Url?.Trim(),
                            UriKind.Absolute,
                            out var endpoint) ||
                        (endpoint.Scheme != Uri.UriSchemeHttp &&
                         endpoint.Scheme != Uri.UriSchemeHttps) ||
                        string.IsNullOrEmpty(endpoint.Host) ||
                        endpoint.UserInfo.Length != 0 ||
                        endpoint.Query.Length != 0 ||
                        endpoint.Fragment.Length != 0)
                    {
                        Console.Error.WriteLine(
                            "Invalid target URL. Expected an absolute HTTP(S) URL without credentials, query or fragment.");
                        continue;
                    }

                    if (!string.IsNullOrEmpty(target.Token) &&
                        ((!endpoint.IsLoopback &&
                          endpoint.Scheme != Uri.UriSchemeHttps) ||
                         target.Token.Any(c =>
                             !char.IsAsciiLetterOrDigit(c) &&
                             c != '-' && c != '_')))
                    {
                        Console.Error.WriteLine(
                            $"Invalid or insecure worker credential configuration for {endpoint}.");
                        continue;
                    }

                    var duration = target.Duration ?? DefaultDuration;
                    if (target.ResponseContract is not (null or "reminders-v2"))
                    {
                        Console.Error.WriteLine($"Unknown response contract for {endpoint}; target is disabled until corrected.");
                        continue;
                    }
                    var requestTimeout = target.RequestTimeoutSeconds ?? 30;
                    if (!double.IsFinite(requestTimeout) || requestTimeout <= 0 || requestTimeout > 3600)
                    {
                        Console.Error.WriteLine($"Invalid request timeout for {endpoint}; target is disabled until corrected.");
                        continue;
                    }

                    if (!double.IsFinite(duration) ||
                        duration < 0.001 ||
                        duration > 1440)
                    {
                        Console.Error.WriteLine(
                            $"Invalid duration for {endpoint}. Using {DefaultDuration} minutes.");

                        duration = DefaultDuration;
                    }

                    var key = endpoint.AbsoluteUri;
                    var reminderContract = target.ResponseContract == "reminders-v2" || JirJirak.WorkerRequest.IsReminderEndpoint(endpoint);

                    activeTargets.Add(key);

                    if (!targets.ContainsKey(key))
                    {
                        targets[key] = new TargetState
                        {
                            Endpoint = endpoint,
                            Token = target.Token,
                            Duration = duration,
                            RequestTimeoutSeconds = requestTimeout,
                            ReminderContract = reminderContract,
                            NextExecution = DateTimeOffset.UtcNow
                        };
                    }
                    else
                    {
                        var state = targets[key];

                        if (state.Duration != duration ||
                            state.Token != target.Token || state.RequestTimeoutSeconds != requestTimeout ||
                            state.ReminderContract != reminderContract)
                        {
                            state.Duration = duration;
                            state.Token = target.Token;
                            state.RequestTimeoutSeconds = requestTimeout;
                            state.ReminderContract = reminderContract;
                            state.NextExecution = DateTimeOffset.UtcNow;
                        }
                    }
                }

                foreach (var key in targets.Keys
                             .Where(x => !activeTargets.Contains(x))
                             .ToList())
                {
                    targets.Remove(key);
                }
            }

            var now = DateTimeOffset.UtcNow;

            foreach (var state in targets.Values.ToList())
            {
                if (now < state.NextExecution)
                    continue;

                var outcome = await JirJirak.WorkerRequest.SendAsync(client, state.Endpoint, state.Token,
                    TimeSpan.FromSeconds(state.RequestTimeoutSeconds), state.ReminderContract, shutdown.Token);
                Console.WriteLine($"Worker result: {outcome}. Next attempt follows the configured schedule; no immediate or parallel retry.");
                Console.WriteLine();

                state.NextExecution = DateTimeOffset.UtcNow
                    .AddMinutes(state.Duration);
            }

            try { await Task.Delay(TimeSpan.FromSeconds(5), shutdown.Token); }
            catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { break; }
        }
    }

    private static async Task<WorkerSettings?> ReadSettings(string path)
    {
        try
        {
            await using var stream = File.OpenRead(path);

            var settings =
                await JsonSerializer.DeserializeAsync<WorkerSettings>(
                    stream, JsonOptions);

            if (settings?.Targets == null)
                throw new JsonException("Targets are required.");

            return settings;
        }
        catch (Exception ex) when (
            ex is IOException or
            UnauthorizedAccessException or
            JsonException)
        {
            Console.Error.WriteLine(
                $"Cannot read configuration ({ex.GetType().Name}). Configuration is checked again on the next scheduler tick.");

            return null;
        }
    }

    private sealed record WorkerSettings(List<Target?>? Targets);

    private sealed record Target(
        string? Url,
        double? Duration,
        bool Enabled,
        string? Token,
        double? RequestTimeoutSeconds,
        string? ResponseContract);

    private sealed class TargetState
    {
        public required Uri Endpoint { get; init; }
        public string? Token { get; set; }
        public double Duration { get; set; }
        public double RequestTimeoutSeconds { get; set; }
        public bool ReminderContract { get; set; }
        public DateTimeOffset NextExecution { get; set; }
    }
}
