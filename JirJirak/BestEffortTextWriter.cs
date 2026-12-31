using System.Text;

namespace JirJirak;

// A broken console or log sink must never turn an HTTP result into a failure,
// or make the attempt to report a failure terminate the scheduler.
public sealed class BestEffortTextWriter(TextWriter inner) : TextWriter
{
    public override Encoding Encoding => inner.Encoding;

    public override void Write(char value)
    {
        try { inner.Write(value); }
        catch (Exception ex) when (IsOutputFailure(ex)) { }
    }

    public override void WriteLine(string? value)
    {
        try { inner.WriteLine(value); }
        catch (Exception ex) when (IsOutputFailure(ex)) { }
    }

    public override void Flush()
    {
        try { inner.Flush(); }
        catch (Exception ex) when (IsOutputFailure(ex)) { }
    }

    internal static bool IsOutputFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException;
}
