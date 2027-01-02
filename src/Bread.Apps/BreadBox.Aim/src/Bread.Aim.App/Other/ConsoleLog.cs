using System.IO;
using System.Text;

namespace Bread.Aim.Other;

/// <summary>
///     In-memory console log ring used by the Logs page. Everything written through
///     <see cref="Console.Out" /> (redirected at startup) lands here.
/// </summary>
public static class ConsoleLog
{
    private const int MaxLines = 2000;
    private static readonly object Gate = new();
    private static readonly LinkedList<string> Lines = new();

    public static event Action<string>? LineAdded;

    public static string Snapshot()
    {
        lock (Gate)
        {
            var sb = new StringBuilder();
            foreach (var line in Lines)
                sb.AppendLine(line);
            return sb.ToString();
        }
    }

    public static void Append(string? line)
    {
        line ??= string.Empty;
        lock (Gate)
        {
            Lines.AddLast(line);
            while (Lines.Count > MaxLines)
                Lines.RemoveFirst();
        }
        try { LineAdded?.Invoke(line); } catch { /* UI subscriber */ }
    }

    public static void Clear()
    {
        lock (Gate) Lines.Clear();
    }

    public sealed class Writer : TextWriter
    {
        private readonly StringBuilder _buffer = new();

        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value)
        {
            if (value == '\r') return;
            if (value == '\n') { FlushLine(); return; }
            _buffer.Append(value);
        }

        public override void Write(string? value)
        {
            if (string.IsNullOrEmpty(value)) return;
            foreach (var c in value) Write(c);
        }

        private void FlushLine()
        {
            var line = _buffer.ToString();
            _buffer.Clear();
            Append(line);
        }

        public override void Flush()
        {
            if (_buffer.Length > 0) FlushLine();
            base.Flush();
        }
    }
}
