using Neoteric.Barebone.Graph.Language;

namespace Neoteric.Barebone.Graph.Search;

/// <summary>How much one query may ask for. A variable can be used any number of times, so the size of the request says little.</summary>
internal sealed class Budget(CancellationToken cancelled)
{
    private const int MaxConditions = 5000;
    private const int MaxWords = 5000;
    private const int MaxFuzzyWords = 100;
    private const int MaxTextLength = 20_000;

    private int _conditions;
    private int _words;
    private int _fuzzyWords;

    public CancellationToken Cancelled { get; } = cancelled;

    /// <summary>Called for each condition. A long list of values counts as more than one.</summary>
    public void Condition(int values = 0)
    {
        Cancelled.ThrowIfCancellationRequested();
        _conditions += 1 + (values / 100);
        if (_conditions > MaxConditions)
        {
            throw new GraphQueryException($"The query is too complex. It has more than {MaxConditions} conditions.", GraphError.BadInput);
        }
    }

    /// <summary>Called for each text that is searched for.</summary>
    public void Text(string text, bool fuzzy)
    {
        Cancelled.ThrowIfCancellationRequested();
        if (text.Length > MaxTextLength)
        {
            throw new GraphQueryException($"The text to search for is longer than {MaxTextLength} characters.", GraphError.BadInput);
        }
        var count = Words.Split(text).Count();
        _words += count;
        _fuzzyWords += fuzzy ? count : 0;
        if (_words > MaxWords || _fuzzyWords > MaxFuzzyWords)
        {
            throw new GraphQueryException($"The query searches for more than {MaxWords} words, or for more than {MaxFuzzyWords} with 'fuzzy'.", GraphError.BadInput);
        }
    }
}
