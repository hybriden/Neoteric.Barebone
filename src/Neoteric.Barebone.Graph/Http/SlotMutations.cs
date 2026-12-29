using System.Buffers;
using System.Text.Json;
using Neoteric.Barebone.Graph.Language;

namespace Neoteric.Barebone.Graph.Http;

/// <summary>
/// "Smooth Rebuild" in the CMS sends all content to a second place in Graph and changes over to it when everything is there.
/// Here the content is read again next to what is in use, and changed over by itself, so it is enough to say that each step is done.
/// </summary>
internal static class SlotMutations
{
    public const string Start = "deployNewAccountVersion";

    private static readonly string[] Known = [Start, "useNewAccountVersion", "useOldAccountVersion", "abandonSlot"];

    /// <summary>The steps that are asked for, by the name they are to have in the answer. Null when it is something else.</summary>
    public static IReadOnlyList<FieldSelection>? Read(Question question)
    {
        if (!question.Query.Contains("mutation", StringComparison.Ordinal))
        {
            return null;
        }
        return Parser.Parse(question.Query).Operations is [{ Kind: OperationKind.Mutation } operation] && operation.Selections.Items.All(item => item is FieldSelection field && Known.Contains(field.Name))
            ? [.. operation.Selections.Items.Cast<FieldSelection>()]
            : null;
    }

    public static ReadOnlyMemory<byte> Done(IReadOnlyList<FieldSelection> steps)
    {
        var output = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("data");
            foreach (var step in steps)
            {
                writer.WriteString(step.Key, "done");
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return output.WrittenMemory;
    }
}
