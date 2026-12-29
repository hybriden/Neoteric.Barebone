using System.Collections.Concurrent;

namespace Neoteric.Barebone.Graph.Index;

/// <summary>Answers that were given before. They belong to one <see cref="Snapshot"/>, so they are gone as soon as any content changes.</summary>
internal sealed class AnswerCache
{
    private const long MaxBytes = 64 * 1024 * 1024;

    private readonly ConcurrentDictionary<string, (byte[] Answer, DateTime Until)> _answers = new(StringComparer.Ordinal);
    private long _bytes;

    public byte[]? Get(string question) => _answers.TryGetValue(question, out var known) && known.Until > DateTime.UtcNow ? known.Answer : null;

    public void Add(string question, byte[] answer, DateTime until)
    {
        var size = answer.Length + (question.Length * 2L);
        if (size > MaxBytes / 16)
        {
            return;
        }
        if (Interlocked.Add(ref _bytes, size) > MaxBytes)
        {
            _answers.Clear();
            Interlocked.Exchange(ref _bytes, size);
        }
        _answers[question] = (answer, until);
    }
}
