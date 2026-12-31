using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace JirJirak;

public enum WorkerRequestOutcome { Completed, Deferred, Busy, Failed, ProtocolFailure, TimedOut, Cancelled }

public static class WorkerRequest
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal static bool IsReminderEndpoint(Uri endpoint)
    {
        var path = endpoint.AbsolutePath.TrimEnd('/');
        return path.EndsWith("/Reminders/Remind", StringComparison.OrdinalIgnoreCase) ||
               path.Equals("/SendExamReminders", StringComparison.OrdinalIgnoreCase) ||
               path.Equals("/SendCourseMeetingReminders", StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<WorkerRequestOutcome> SendAsync(HttpClient client, Uri endpoint, string? token,
        TimeSpan timeout, bool reminderContract, CancellationToken cancellationToken,
        TextWriter? output = null, TextWriter? errors = null, Action<int>? receivedStatus = null)
    {
        output = new BestEffortTextWriter(output ?? Console.Out);
        errors = new BestEffortTextWriter(errors ?? Console.Error);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            // Preserve the existing absence-worker header; reminder operations currently
            // use the original endpoint contract and do not require this credential.
            if (!string.IsNullOrEmpty(token)) request.Headers.Add("X-Absence-Worker-Token", token);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            receivedStatus?.Invoke((int)response.StatusCode);
            output.WriteLine($"{DateTimeOffset.UtcNow:O} {endpoint} returned {(int)response.StatusCode}.");

            // The same deadline covers headers AND the complete bounded JSON body.
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
            using var buffer = new MemoryStream();
            var bytes = new byte[4096];
            var truncated = false;
            while (true)
            {
                var read = await stream.ReadAsync(bytes, deadline.Token);
                if (read == 0) break;
                if (buffer.Length + read > 65536)
                {
                    buffer.Write(bytes, 0, (int)(65536 - buffer.Length));
                    truncated = true;
                    break;
                }
                buffer.Write(bytes, 0, read);
            }
            var body = buffer.ToArray();
            var responseText = System.Text.Encoding.UTF8.GetString(body);
            if (!string.IsNullOrEmpty(token)) responseText = responseText.Replace(token, "[redacted-token]");
            output.WriteLine("Response body: " + responseText + (truncated ? " [truncated at 64 KiB]" : ""));
            if (!reminderContract) return response.IsSuccessStatusCode ? WorkerRequestOutcome.Completed : WorkerRequestOutcome.Failed;
            if (truncated) throw new JsonException("Reminder response exceeds contract size.");
            output.WriteLine($"Response body metadata: mediaType={response.Content.Headers.ContentType?.MediaType ?? "(none)"}, bytes={body.Length}.");
            if (response.StatusCode == HttpStatusCode.OK &&
                (body.AsSpan().SequenceEqual("ok"u8) || body.AsSpan().SequenceEqual("\"ok\""u8)))
            {
                errors.WriteLine("Reminder endpoint returned the legacy 'ok' response without reminder counters.");
                return WorkerRequestOutcome.ProtocolFailure;
            }
            if (response.StatusCode == HttpStatusCode.InternalServerError && body.AsSpan().SequenceEqual("SMS reminder run failed."u8))
            {
                errors.WriteLine("Reminder response body: SMS reminder run failed.");
                return WorkerRequestOutcome.Failed;
            }
            var result = JsonSerializer.Deserialize<ReminderResponse>(body, JsonOptions);
            if (result?.ExecutionId == null)
            {
                var run = JsonSerializer.Deserialize<ReminderRunResponse>(body, JsonOptions);
                if (run == null) throw new JsonException("Reminder run response is missing.");

                if (!response.IsSuccessStatusCode || run.ProviderFailures > 0 || run.SmsFailed > 0)
                    return WorkerRequestOutcome.Failed;

                return run.LockAcquired ? WorkerRequestOutcome.Completed : WorkerRequestOutcome.Busy;
            }
            if (result.Success == null || result.Errors == null || result.Summary == null || result.HttpStatusCode != (int)response.StatusCode)
                throw new JsonException("Reminder response contract is invalid.");
            if (result.Summary.SmsMessagesSubmitted is null or < 0 || result.Summary.SuccessfulBatchSubmissions is null or < 0 ||
                result.Summary.FailedBatchSubmissions is null or < 0 || result.Summary.UnknownBatchOutcomes is null or < 0)
                throw new JsonException("Reminder counters are missing or invalid.");
            output.WriteLine($"Reminder execution {result.ExecutionId}: success={result.Success}, incomplete={result.Incomplete}, submitted={result.Summary.SmsMessagesSubmitted}, batchesAccepted={result.Summary.SuccessfulBatchSubmissions}, batchesFailed={result.Summary.FailedBatchSubmissions}, batchesUnknown={result.Summary.UnknownBatchOutcomes}, errorGroups={result.Errors.Count}.");
            if (response.StatusCode == HttpStatusCode.OK && result.Success == true && !result.Incomplete &&
                result.Errors.Count == 0 && result.Summary.FailedBatchSubmissions == 0 && result.Summary.UnknownBatchOutcomes == 0)
                return WorkerRequestOutcome.Completed;
            if (response.StatusCode == HttpStatusCode.Accepted && result.Success == false && result.Incomplete)
                return WorkerRequestOutcome.Deferred;
            if (response.StatusCode == HttpStatusCode.Conflict && result.Success == false && result.Incomplete)
                return WorkerRequestOutcome.Busy;
            if (response.StatusCode is HttpStatusCode.BadGateway or HttpStatusCode.InternalServerError or HttpStatusCode.ServiceUnavailable && result.Success == false)
            {
                errors.WriteLine("Reminder execution is incomplete. Reconciliation errors require operator review; accepted recipients must not be forced to resend.");
                return WorkerRequestOutcome.Failed;
            }
            throw new JsonException("HTTP status and reminder result disagree.");
        }
        catch (OperationCanceledException)
        {
            errors.WriteLine("Worker request cancelled or timed out; server-side submission outcome is unknown. Retry only through the normal endpoint schedule.");
            return cancellationToken.IsCancellationRequested ? WorkerRequestOutcome.Cancelled : WorkerRequestOutcome.TimedOut;
        }
        catch (JsonException)
        {
            errors.WriteLine("Endpoint response exceeded the size limit or failed JSON/HTTP contract validation; inspect the logged HTTP status and body.");
            return WorkerRequestOutcome.ProtocolFailure;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            errors.WriteLine($"Worker request failed with {ex.GetType().Name}; submission outcome may be unknown.");
            return WorkerRequestOutcome.Failed;
        }
    }

    private sealed class ReminderResponse
    {
        public Guid? ExecutionId { get; set; }
        public bool? Success { get; set; }
        public bool Incomplete { get; set; }
        public int? HttpStatusCode { get; set; }
        public Dictionary<string, int>? Errors { get; set; }
        public Counts? Summary { get; set; }
    }

    // The controller's flat response exposes aggregate diagnostics only.
    private sealed class ReminderRunResponse
    {
        [JsonRequired] public DateTimeOffset ExecutedAtUtc { get; set; }
        [JsonRequired] public int UpcomingExamsFound { get; set; }
        [JsonRequired] public int UpcomingClassesFound { get; set; }
        [JsonRequired] public int Exam24HourEligible { get; set; }
        [JsonRequired] public int Exam1HourEligible { get; set; }
        [JsonRequired] public int Class1HourEligible { get; set; }
        [JsonRequired] public int StudentsIdentified { get; set; }
        [JsonRequired] public int SmsAttempted { get; set; }
        [JsonRequired] public int SmsAccepted { get; set; }
        [JsonRequired] public int SmsFailed { get; set; }
        [JsonRequired] public int MeetingsMarkedReminded { get; set; }
        [JsonRequired] public int MeetingsWithoutStudents { get; set; }
        [JsonRequired] public int InvalidPhoneNumbersSkipped { get; set; }
        [JsonRequired] public int ProviderFailures { get; set; }
        [JsonRequired] public bool LockAcquired { get; set; }
    }
    private sealed class Counts
    {
        public int? SmsMessagesSubmitted { get; set; }
        public int? SuccessfulBatchSubmissions { get; set; }
        public int? FailedBatchSubmissions { get; set; }
        public int? UnknownBatchOutcomes { get; set; }
    }
}
