using System.Collections.Generic;
using System.Text;

namespace OpenTee.Input;

/// <summary>
/// Pulls complete top-level JSON objects out of a TCP byte stream. Open Connect and the E6 route define no framing,
/// so messages can arrive split across reads, glued together, or separated by newlines. Brace depth is tracked
/// outside of strings (with escape handling) to find each object's end.
/// </summary>
public sealed class JsonStreamSplitter
{
    private readonly StringBuilder _buf = new();
    private int _depth;
    private bool _inString;
    private bool _escape;
    private int _start = -1;
    private int _scanned;

    /// <summary>Largest message accepted before the buffer is dropped as garbage.</summary>
    public int MaxMessageChars { get; init; } = 1 << 20;

    public IEnumerable<string> Push(string chunk)
    {
        _buf.Append(chunk);
        var output = new List<string>();
        for (int i = _scanned; i < _buf.Length; i++)
        {
            char c = _buf[i];
            if (_inString)
            {
                if (_escape) _escape = false;
                else if (c == '\\') _escape = true;
                else if (c == '"') _inString = false;
                continue;
            }
            switch (c)
            {
                case '"':
                    if (_depth > 0) _inString = true;
                    break;
                case '{':
                    if (_depth == 0) _start = i;
                    _depth++;
                    break;
                case '}':
                    if (_depth > 0)
                    {
                        _depth--;
                        if (_depth == 0 && _start >= 0)
                        {
                            output.Add(_buf.ToString(_start, i - _start + 1));
                            _start = -1;
                        }
                    }
                    break;
            }
        }

        // Drop everything already consumed.
        if (_depth == 0)
        {
            _buf.Clear();
            _scanned = 0;
        }
        else
        {
            if (_start > 0)
            {
                _buf.Remove(0, _start);
                _start = 0;
            }
            _scanned = _buf.Length;
            if (_buf.Length > MaxMessageChars) Reset();
        }
        return output;
    }

    public void Reset()
    {
        _buf.Clear();
        _depth = 0;
        _inString = false;
        _escape = false;
        _start = -1;
        _scanned = 0;
    }
}
