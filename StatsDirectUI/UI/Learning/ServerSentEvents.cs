using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace StatsDirect.UI.Learning;

/// <summary>One event of a text/event-stream response: its event name, empty when the stream gave none, and its data.</summary>
internal readonly record struct ServerSentEvent(string Name, string Data);

/// <summary>
/// Reads server-sent events as their bytes arrive. Lines are cut on bytes and decoded whole, so a character or an event that
/// the network split is never read in halves. An event counts only once its blank line has arrived: a stream that ends
/// inside an event gives nothing for it.
/// </summary>
internal sealed class ServerSentEventReader(Stream stream, long streamLimit, int eventLimit)
{
    private static readonly UTF8Encoding Strict = new(false, true);
    private readonly byte[] buffer = new byte[16_384];
    private readonly MemoryStream line = new();
    private readonly StringBuilder data = new();
    private string name = "";
    private bool hasData, afterCarriageReturn, first = true;
    private long total;
    private int eventBytes;

    /// <summary>
    /// Waits for the next bytes and returns the events that they completed, which can be none. Returns null at the end
    /// of the stream. Throws InvalidDataException for text that is not UTF-8 or is larger than the limits.
    /// </summary>
    internal async Task<List<ServerSentEvent>> ReadAsync(CancellationToken token)
    {
        int count = await stream.ReadAsync(buffer, token);
        if (count == 0) return null;
        total += count;
        if (total > streamLimit) throw new InvalidDataException();
        var events = new List<ServerSentEvent>();
        for (int i = 0; i < count; i++)
        {
            byte value = buffer[i];
            if (afterCarriageReturn)
            {
                afterCarriageReturn = false;
                if (value == (byte)'\n') continue;
            }
            if (value is (byte)'\r' or (byte)'\n')
            {
                afterCarriageReturn = value == (byte)'\r';
                EndLine(events);
                continue;
            }
            if (++eventBytes > eventLimit) throw new InvalidDataException();
            line.WriteByte(value);
        }
        return events;
    }

    private void EndLine(List<ServerSentEvent> events)
    {
        string text;
        try { text = Strict.GetString(line.GetBuffer(), 0, (int)line.Length); }
        catch (ArgumentException) { throw new InvalidDataException(); }
        line.SetLength(0);
        if (first)
        {
            first = false;
            if (text.StartsWith('\uFEFF')) text = text[1..];
        }
        if (text.Length == 0)
        {
            // A blank line ends an event. One without data is not an event.
            if (hasData) events.Add(new ServerSentEvent(name, data.ToString(0, data.Length - 1)));
            name = "";
            data.Clear();
            hasData = false;
            eventBytes = 0;
            return;
        }
        if (text[0] == ':') return;
        int colon = text.IndexOf(':');
        string field = colon < 0 ? text : text[..colon];
        string value = colon < 0 ? "" : text[(colon + 1)..];
        if (value.StartsWith(' ')) value = value[1..];
        if (field == "event") name = value;
        else if (field == "data")
        {
            data.Append(value).Append('\n');
            hasData = true;
        }
    }
}
