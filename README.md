# 🦗 JirJirak

**A lightweight .NET worker that keeps your HTTP endpoints alive and running on schedule.**

جیرجیرک یک برنامه سبک و مستقل مبتنی بر .NET است که درخواست‌های HTTP را به‌صورت زمان‌بندی‌شده به Endpointهای مشخص ارسال می‌کند.

## ✨ قابلیت‌ها

- **اجرای زمان‌بندی‌شده:** تعیین فاصله اجرای مستقل برای هر Endpoint.
- **چندین Endpoint:** مدیریت هم‌زمان چند مقصد مختلف.
- **بارگذاری مجدد تنظیمات:** خواندن مجدد `appsettings.json` در حین اجرا، بدون نیاز به Restart.
- **فعال‌سازی و غیرفعال‌سازی:** کنترل اجرای هر Endpoint از طریق تنظیمات.
- **احراز هویت اختیاری:** پشتیبانی از Token اختصاصی برای هر درخواست.
- **مدیریت خطا:** ثبت خطاهای ارتباطی و تلاش مجدد در نوبت بعدی اجرا.
- **پشتیبانی از HTTP و HTTPS:** امکان ارسال درخواست به هر دو پروتکل.

## ⚙️ Configuration

تنظیمات برنامه از طریق فایل `appsettings.json` انجام می‌شود.

نمونه:

```json
{
  "targets": [
    {
      "url": "https://example.com/api/worker",
      "duration": 10,
      "enabled": true,
      "token": "your-secret-token"
    },
    {
      "url": "https://example.com/api/another-task",
      "duration": 30,
      "enabled": true,
      "token": null
    }
  ]
}
```

### Configuration properties

| Property | Description |
|---|---|
| `url` | آدرس Endpoint موردنظر |
| `duration` | فاصله اجرای درخواست بر حسب دقیقه |
| `enabled` | فعال یا غیرفعال بودن Endpoint |
| `token` | Token اختیاری برای احراز هویت |
| `requestTimeoutSeconds` | Whole request deadline, including reminder JSON body; defaults to 30 seconds. |
| `responseContract` | Use `reminders-v2` for reminder JSON monitoring at a custom path. Monitoring is automatic for `/Reminders/Remind`, `/SendExamReminders`, and `/SendCourseMeetingReminders`. |

اگر `duration` مشخص نشده باشد، مقدار پیش‌فرض ۱۰ دقیقه در نظر گرفته می‌شود.

The scheduler checks every five seconds and awaits each request fully. The next
attempt is scheduled from completion plus `duration` minutes. There are no immediate
or parallel retries inside one process. Multiple copies and server processing after
a timeout still require endpoint-side locking and recipient tracking.

For the reminder endpoint use the disabled example in
`JirJirak/appsettings.example.json`; merge it into the private deployed configuration
without replacing unrelated targets. The inspected local configuration is untracked,
has all targets disabled, and does not establish what production runs. The worker
loads the file beside its executable; it does not select a separate development or
production settings file automatically.

Reminder monitoring reads up to 64 KiB under the same request timeout. For the
Lameie controller, logs include the lock status, eligibility, recipient, and SMS
submission counters. For the v2 format, logs include the execution ID and batch
counters. Unexpected bodies are identified by their media type and byte count.
The worker checks the HTTP status and JSON fields before reporting the outcome.
Provider acceptance and handset delivery are distinct. Ctrl+C cancels in-flight
reads and delay.

Configure the web execution budget below the verified hosting/proxy deadline, and
that deadline below this target's request timeout. Hosting deadlines cannot be
deduced from the worker. Unconfirmed provider capabilities must stay disabled.

Run intercepted HTTP contract tests with:

```powershell
dotnet run --project tests/ReminderContractVerification
```

## 🚀 Getting Started

1. مخزن را Clone کنید.
2. فایل `appsettings.json` را در کنار فایل اجرایی قرار دهید.
3. Endpointهای موردنظر را در تنظیمات تعریف کنید.
4. برنامه را اجرا کنید.

```bash
dotnet run
```

## 🔐 Security

- Tokenها را در مخزن عمومی GitHub قرار ندهید.
- برای Endpointهای غیرمحلی که از Token استفاده می‌کنند، HTTPS الزامی است.
- از Tokenهای امن و اختصاصی استفاده کنید.

## 🛠️ Technologies

- C#
- .NET
- HttpClient
- System.Text.Json
- Async / Await

---

**JirJirak 🦗**

*Small cricket. Big responsibilities.*


## Endpoint logs and console status

Every completed HTTP response is written below `Logs` beside the executable, including
ordinary endpoint bodies and reminder responses with new or unknown JSON fields.
The worker no longer reconstructs a smaller JSON object before logging it.

Example layout (one flat endpoint folder, with URL path separators replaced by `__`):

```text
Logs/
  lameieonline.com__Reminders__Remind/
    1405/10/04.txt
  dev.lameieonline.com__Reminders__Remind/
    1405/10/04.txt
  test.com/
    1405/10/04.txt
  test.com__1405/
    1405/10/04.txt
```

There is no `_logs` boundary directory. Each endpoint has a single folder directly
under `Logs`, so numeric URL segments cannot mix with date folders. Literal `__`
in a URL path gets a hash suffix to distinguish it from a replaced separator.

Year/month/day use the Persian calendar and the Iran time zone; files rotate at
midnight in Iran. Development URLs have separate project folders. Ordinary HTTPS
URLs have no scheme prefix or hash. Non-default ports and HTTP use suffixes to
remain distinct; only unsafe/reserved or shortened path components receive hashes.
Existing logs stay in their previous folders; new writes use this layout. Each request records its
UTC start, endpoint, timeout, HTTP status, response body, outcome, duration, and next
scheduled execution. Request records have prominent separator lines, START/END
headers, and blank space between records. Empty/no-work responses remain in the file, not in the live
console. Bodies are limited to 64 KiB under the request deadline. Oversized responses
log the first 64 KiB with a truncation marker. Ordinary endpoints retain their HTTP
outcome; truncated reminder JSON reports a protocol failure.
The configured worker token is redacted from bodies. Log directory/write failures
are reported and do not crash the scheduler, even if the diagnostic console is also
unavailable. Closed or unavailable console/log writers cannot change a request's
HTTP, timeout, or cancellation outcome. File logging failures still appear as
`LOG WRITE FAILED` in service status when the console is available.

Iran time uses the host's Windows or IANA time-zone data. If both are missing or
invalid, logging and the dashboard fall back to UTC+03:30, Iran's year-round offset
since 2023. This fallback does not reproduce historical daylight-saving rules.

The interactive console refreshes every second, showing each enabled endpoint,
Running/Waiting state, last request start, live/last duration, interval, last result
and HTTP status, and next execution. Console times are in Iran time. When output is
redirected, one compact completion line is emitted per request rather than a dashboard.
Scheduling stays sequential, with no immediate retry. Ctrl+C cancels the request and
stops the dashboard. No production endpoint is used by the verification harness:

```powershell
dotnet run --project tests/ReminderContractVerification
```

For Kavenegar failure reasons, deploy the corresponding Lameie Web changes as well:
`providerFailureDetails` includes meeting ID, reminder type, batch number, recipient
count, provider HTTP status when available, transport error, and sanitized provider
status/reason. JirJirak alone cannot recover fields the server does not return.
