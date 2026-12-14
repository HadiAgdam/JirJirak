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

