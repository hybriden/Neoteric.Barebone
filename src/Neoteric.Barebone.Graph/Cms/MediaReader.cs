using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Text;
using EPiServer.Core;
using EPiServer.Framework.Blobs;
using Microsoft.Extensions.Logging;
using Neoteric.Barebone.Graph.Documents;
using Neoteric.Barebone.Graph.Search;

namespace Neoteric.Barebone.Graph.Cms;

/// <summary>Finds out what is in a file, when somebody asks.</summary>
internal sealed partial class MediaReader(IEnumerable<IMediaTextReader> readers, ILogger<MediaReader> logger)
{
    /// <summary>More text than this is a data file rather than something to search in.</summary>
    private const int MaxText = 2_000_000;

    private const int HeaderSize = 64 * 1024;

    public long? Size(IContentMedia media) => Read(media, stream =>
    {
        if (stream.CanSeek)
        {
            return stream.Length;
        }
        var buffer = new byte[81920];
        var size = 0L;
        for (var read = stream.Read(buffer); read > 0; read = stream.Read(buffer))
        {
            size += read;
        }
        return (long?)size;
    });

    /// <summary>The size of a picture, from the first bytes of the file.</summary>
    public (int Width, int Height)? Dimensions(IContentMedia media) => Read(media, stream =>
    {
        var header = new byte[HeaderSize];
        return ImageHeader.Read(header.AsSpan(0, stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false)));
    });

    /// <summary>The text of a document, for searching in it.</summary>
    public string? Text(IContentMedia media)
    {
        var type = media.MimeType ?? "";
        return Read(media, stream =>
        {
            var text = readers.Select(reader => reader.Read(stream, type)).FirstOrDefault(text => text is not null) ?? BuiltIn(stream, type);
            return text?.Length > MaxText ? text[..MaxText] : text;
        });
    }

    private static string? BuiltIn(Stream stream, string type)
    {
        if (type.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
        {
            return Html.ToText(All(stream));
        }
        if (type is "text/plain" or "text/markdown" or "text/csv")
        {
            return All(stream);
        }
        // The Office formats are zip files with XML in them.
        var parts = type switch
        {
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document" => "word/document",
            "application/vnd.openxmlformats-officedocument.presentationml.presentation" => "ppt/slides/slide",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" => "xl/sharedStrings",
            _ => null,
        };
        if (parts is null)
        {
            return null;
        }
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        var text = new StringBuilder();
        foreach (var entry in archive.Entries.Where(entry => entry.FullName.StartsWith(parts, StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)).OrderBy(entry => entry.FullName.Length).ThenBy(entry => entry.FullName, StringComparer.Ordinal))
        {
            using var content = entry.Open();
            OfficeText(All(content), text);
            if (text.Length > MaxText)
            {
                break;
            }
        }
        return text.ToString().Trim();
    }

    /// <summary>Words can be split over several tags. Only the end of a paragraph or a cell separates them.</summary>
    private static void OfficeText(string xml, StringBuilder text)
    {
        foreach (var token in HtmlTokens.Read(xml))
        {
            if (token.Kind == HtmlTokenKind.Text)
            {
                text.Append(WebUtility.HtmlDecode(token.Text));
            }
            else if (token is { Kind: HtmlTokenKind.Close, Name: "w:p" or "a:p" or "si" } or { Name: "w:tab" or "w:br" or "a:br" })
            {
                text.Append(' ');
            }
        }
    }

    private static string All(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var buffer = new char[MaxText + 1];
        return new string(buffer, 0, reader.ReadBlock(buffer));
    }

    private T? Read<T>(IContentMedia media, Func<Stream, T?> read)
    {
        try
        {
            if (media.BinaryData is not Blob blob)
            {
                return default;
            }
            using var stream = blob.OpenRead();
            return read(stream);
        }
        catch (Exception problem) when (problem is FileNotFoundException or DirectoryNotFoundException or InvalidDataException or NotSupportedException or ArgumentException)
        {
            // It will not be any better the next time.
            LogUnreadable(problem, media.Name);
            return default;
        }
        catch (Exception problem)
        {
            // The storage can be anywhere, and be away for a moment.
            LogUnreadable(problem, media.Name);
            throw new NotAvailableException($"The file '{media.Name}' could not be read.", problem);
        }
    }

    [LoggerMessage(LogLevel.Warning, "The file '{Name}' could not be read, so Graph shows it without its size and text.")]
    private partial void LogUnreadable(Exception problem, string name);
}

/// <summary>Finds the width and height in the header of the common image formats.</summary>
internal static class ImageHeader
{
    public static (int Width, int Height)? Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 30)
        {
            return null;
        }
        if (bytes[1..].StartsWith("PNG"u8))
        {
            return (BinaryPrimitives.ReadInt32BigEndian(bytes[16..]), BinaryPrimitives.ReadInt32BigEndian(bytes[20..]));
        }
        if (bytes.StartsWith("GIF8"u8))
        {
            return (BinaryPrimitives.ReadUInt16LittleEndian(bytes[6..]), BinaryPrimitives.ReadUInt16LittleEndian(bytes[8..]));
        }
        if (bytes.StartsWith("BM"u8))
        {
            return (BinaryPrimitives.ReadInt32LittleEndian(bytes[18..]), Math.Abs(BinaryPrimitives.ReadInt32LittleEndian(bytes[22..])));
        }
        if (bytes.StartsWith("RIFF"u8) && bytes[8..].StartsWith("WEBP"u8))
        {
            return Webp(bytes);
        }
        return bytes[0] == 0xFF && bytes[1] == 0xD8 ? Jpeg(bytes) : null;
    }

    private static (int Width, int Height)? Webp(ReadOnlySpan<byte> bytes)
    {
        var format = bytes[12..16];
        if (format.SequenceEqual("VP8X"u8))
        {
            return (1 + (bytes[24] | (bytes[25] << 8) | (bytes[26] << 16)), 1 + (bytes[27] | (bytes[28] << 8) | (bytes[29] << 16)));
        }
        if (format.SequenceEqual("VP8L"u8))
        {
            var bits = BinaryPrimitives.ReadUInt32LittleEndian(bytes[21..]);
            return ((int)(bits & 0x3FFF) + 1, (int)((bits >> 14) & 0x3FFF) + 1);
        }
        return format.SequenceEqual("VP8 "u8) ? (BinaryPrimitives.ReadUInt16LittleEndian(bytes[26..]) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(bytes[28..]) & 0x3FFF) : null;
    }

    /// <summary>Goes from marker to marker until the one that starts the picture itself.</summary>
    private static (int Width, int Height)? Jpeg(ReadOnlySpan<byte> bytes)
    {
        var position = 2;
        while (position + 9 < bytes.Length)
        {
            if (bytes[position] != 0xFF)
            {
                return null;
            }
            var marker = bytes[position + 1];
            if (marker == 0xFF)
            {
                position++;
                continue;
            }
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                return (BinaryPrimitives.ReadUInt16BigEndian(bytes[(position + 7)..]), BinaryPrimitives.ReadUInt16BigEndian(bytes[(position + 5)..]));
            }
            position += 2 + BinaryPrimitives.ReadUInt16BigEndian(bytes[(position + 2)..]);
        }
        return null;
    }
}
