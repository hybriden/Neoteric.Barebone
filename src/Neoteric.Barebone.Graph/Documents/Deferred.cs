using System.Collections.Concurrent;
using Neoteric.Barebone.Graph.Search;

namespace Neoteric.Barebone.Graph.Documents;

/// <summary>Thrown by what reads a value when that cannot be done right now, but perhaps later.</summary>
internal sealed class NotAvailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A value that is read from somewhere else the first time somebody asks for it. It is null when that fails, and tried again later.</summary>
internal sealed class Deferred(Func<object?> read)
{
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(1);

    private readonly Lock _lock = new();
    private Func<object?>? _read = read;
    private object? _value;
    private long _tryAgainAt;

    public object? Value
    {
        get
        {
            try
            {
                return Get();
            }
            catch (NotAvailableException)
            {
                return null;
            }
        }
    }

    /// <summary>Like <see cref="Value"/>, but says so when the value is not available.</summary>
    public object? Get()
    {
        lock (_lock)
        {
            if (_read is null)
            {
                return _value;
            }
            if (Environment.TickCount64 < _tryAgainAt)
            {
                throw new NotAvailableException("The value could not be read a moment ago.");
            }
            try
            {
                _value = _read();
                _read = null;
                return _value;
            }
            catch (NotAvailableException)
            {
                _tryAgainAt = Environment.TickCount64 + (long)Pause.TotalMilliseconds;
                throw;
            }
        }
    }
}

/// <summary>A value with parts that not everyone may see, such as text with a block in it that is not published.</summary>
/// <param name="guards">Who may see each of those parts.</param>
/// <param name="make">Makes the value. Gets which of the parts to include, in the same order.</param>
internal sealed class Guarded(IReadOnlyList<Visibility> guards, Func<bool[], object?> make)
{
    private const int MaxKept = 16;

    private readonly ConcurrentDictionary<string, object?> _made = new(StringComparer.Ordinal);

    /// <summary>The value for a reader, or without any of the guarded parts when there is none.</summary>
    public object? For(Reader? reader)
    {
        bool[] isOpen = [.. guards.Select(guard => reader?.CanSee(guard) == true)];
        var key = string.Concat(isOpen.Select(open => open ? '1' : '0'));
        if (!_made.TryGetValue(key, out var value))
        {
            value = make(isOpen);
            if (_made.Count < MaxKept)
            {
                _made.TryAdd(key, value);
            }
        }
        return value;
    }
}
