using System.Text.Json;
using Neoteric.Barebone.Graph.Schema;

namespace Neoteric.Barebone.Graph.Http;

/// <summary>Describes the types the way <c>/api/content/v3/types</c> does. The Content Manager of the CMS reads it.</summary>
internal static class TypeDescriptions
{
    public static void Write(Utf8JsonWriter writer, IReadOnlyList<TypeModel> models, IEnumerable<string> languages)
    {
        writer.WriteStartObject();
        writer.WriteString("id", "default");
        writer.WriteString("label", "Default");
        writer.WriteStartArray("languages");
        foreach (var language in languages)
        {
            writer.WriteStringValue(language);
        }
        writer.WriteEndArray();
        foreach (var (group, isContent) in new[] { ("contentTypes", true), ("propertyTypes", false) })
        {
            writer.WriteStartObject(group);
            foreach (var model in models.Where(model => model.IsContent == isContent))
            {
                Write(writer, model);
            }
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
    }

    private static void Write(Utf8JsonWriter writer, TypeModel model)
    {
        writer.WriteStartObject(model.Name);
        writer.WriteBoolean("abstract", model.IsAbstract);
        if (model.IsContent)
        {
            writer.WriteStartArray("contentType");
            foreach (var parent in model.Parents)
            {
                writer.WriteStringValue(parent);
            }
            writer.WriteEndArray();
        }
        writer.WriteStartObject("properties");
        foreach (var property in model.Properties)
        {
            writer.WriteStartObject(property.Name);
            writer.WriteString("type", property.IsList ? $"[{property.Type}]" : property.Type);
            writer.WriteBoolean("searchable", property.Indexing == Indexing.Searchable);
            writer.WriteBoolean("index", property.Indexing != Indexing.ReadOnly);
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
        writer.WriteEndObject();
    }
}
