using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace JirJirak;

public sealed class EndpointLogWriter(string root, Uri endpoint, Func<DateTimeOffset>? clock = null) : TextWriter
{
    public override Encoding Encoding => Encoding.UTF8;
    public string? LastError { get; private set; }
    private static readonly TimeZoneInfo Iran = TimeZoneInfo.FindSystemTimeZoneById("Iran Standard Time");
    public static string LogPath(string root, Uri endpoint, DateTimeOffset instant)
    {
        var date = TimeZoneInfo.ConvertTime(instant, Iran).DateTime;
        var calendar = new PersianCalendar();
        var project = endpoint.IdnHost;
        if (!endpoint.IsDefaultPort) project += "_port_" + endpoint.Port;
        if (endpoint.Scheme != Uri.UriSchemeHttps) project += "_" + endpoint.Scheme;
        var path = endpoint.AbsolutePath.TrimEnd('/');
        var name = project + path.Replace("/", "__");
        // A literal double underscore must not impersonate a path separator.
        if (path.Contains("__", StringComparison.Ordinal))
            name += "_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint.AbsoluteUri)))[..8];
        return Path.Combine(root, SafeSegment(name), calendar.GetYear(date).ToString("0000"),
            calendar.GetMonth(date).ToString("00"), calendar.GetDayOfMonth(date).ToString("00") + ".txt");
    }

    private static string SafeSegment(string value)
    {
        var safe = new string(value.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_').ToArray()).TrimEnd('.');
        var basename = safe.Split('.')[0];
        var reserved = basename.Equals("CON", StringComparison.OrdinalIgnoreCase) ||
            basename.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
            basename.Equals("AUX", StringComparison.OrdinalIgnoreCase) ||
            basename.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
            System.Text.RegularExpressions.Regex.IsMatch(basename, "^(COM|LPT)[1-9]$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (safe == value && safe.Length is > 0 and <= 120 && !reserved) return safe;
        if (safe.Length > 120) safe = safe[..120];
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..8];
        return "_" + safe + "_" + hash;
    }

    public override void WriteLine(string? value)
    {
        try
        {
            var path = LogPath(root, endpoint, clock?.Invoke() ?? DateTimeOffset.UtcNow);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, value + Environment.NewLine, Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (LastError == null) Console.Error.WriteLine($"Cannot write endpoint log ({ex.GetType().Name}): {endpoint}");
            LastError = ex.GetType().Name;
        }
    }
}
