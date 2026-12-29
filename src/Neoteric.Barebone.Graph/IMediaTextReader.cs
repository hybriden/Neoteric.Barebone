namespace Neoteric.Barebone.Graph;

/// <summary>Gets the text out of a kind of file, so that Graph can search in it. Register one for PDF files, for example. Text, HTML and Office files work without.</summary>
public interface IMediaTextReader
{
    /// <summary>The text in the file, or null when this reader does not know the type.</summary>
    string? Read(Stream file, string mimeType);
}
