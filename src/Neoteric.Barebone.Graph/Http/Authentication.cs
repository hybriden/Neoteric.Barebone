using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Neoteric.Barebone.Graph.Documents;
using Neoteric.Barebone.Graph.Search;

namespace Neoteric.Barebone.Graph.Http;

/// <summary>Finds out who is asking. Understands every way the Graph service lets clients in.</summary>
internal sealed class Authentication(BareboneGraphOptions options)
{
    /// <summary>How far the clock of the caller may be off.</summary>
    private static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);

    /// <summary>Null when the caller did not say who they are, or it is not true.</summary>
    public Reader? Read(HttpRequest request, ReadOnlySpan<byte> body)
    {
        var header = request.Headers.Authorization.ToString();
        var space = header.IndexOf(' ', StringComparison.Ordinal);
        var (scheme, value) = space < 0 ? (header, "") : (header[..space].ToLowerInvariant(), header[(space + 1)..].Trim());
        return scheme switch
        {
            "epi-single" => IsSingleKey(value) ? Reader.Public : null,
            "basic" => IsBasic(value) ? Trusted(request) : null,
            "epi-hmac" => IsSigned(value, request, body) ? Trusted(request) : null,
            "bearer" => Token(value),
            "" => request.Query["auth"].ToString() is { Length: > 0 } key && IsSingleKey(key) ? Reader.Public : null,
            _ => null,
        };
    }

    /// <summary>Whether the caller has the app key and secret, as far as that can be told without the body. A signature has to be checked later.</summary>
    public bool HasAppKey(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        return header.StartsWith("epi-hmac ", StringComparison.OrdinalIgnoreCase) ? IsRecent(header["epi-hmac ".Length..].Trim().Split(':'))
            : header.StartsWith("basic ", StringComparison.OrdinalIgnoreCase) && IsBasic(header["basic ".Length..].Trim());
    }

    private bool IsSingleKey(string key) => !string.IsNullOrWhiteSpace(options.SingleKey) && Same(key, options.SingleKey);

    private bool IsBasic(string value)
    {
        if (string.IsNullOrWhiteSpace(options.AppKey) || string.IsNullOrWhiteSpace(options.Secret))
        {
            return false;
        }
        return Decode(value) is { } bytes && Same(Encoding.UTF8.GetString(bytes), $"{options.AppKey}:{options.Secret}");
    }

    /// <summary><c>key:time:nonce:signature</c>, where the signature covers all of it, the address and the body.</summary>
    private bool IsSigned(string value, HttpRequest request, ReadOnlySpan<byte> body)
    {
        var parts = value.Split(':');
        if (!IsRecent(parts) || Secret() is not { } secret)
        {
            return false;
        }
        // Not our choice: this is how the protocol does it. The signature itself is SHA-256.
#pragma warning disable CA5351
        var hash = Convert.ToBase64String(MD5.HashData(body));
#pragma warning restore CA5351
        // The caller signed the address as it was sent, before anything decoded it.
        var target = request.HttpContext.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestFeature>()?.RawTarget is { Length: > 0 } raw && raw[0] == '/' ? raw : $"{request.PathBase}{request.Path}{request.QueryString}";
        var signature = HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes($"{parts[0]}{request.Method}{target}{parts[1]}{parts[2]}{hash}"));
        return Decode(parts[3]) is { } given && CryptographicOperations.FixedTimeEquals(given, signature);
    }

    private bool IsRecent(string[] parts) => parts.Length == 4 && !string.IsNullOrWhiteSpace(options.AppKey) && Same(parts[0], options.AppKey)
        && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var time) && Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - (double)time) <= Tolerance.TotalMilliseconds;

    /// <summary>The token the CMS gives to a preview.</summary>
    private Reader? Token(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 3 || Secret() is not { } secret || Base64UrlDecode(parts[2]) is not { } signature || Base64UrlDecode(parts[0]) is not { } header || Base64UrlDecode(parts[1]) is not { } payload
            || !CryptographicOperations.FixedTimeEquals(signature, HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes($"{parts[0]}.{parts[1]}"))))
        {
            return null;
        }
        try
        {
            using var head = JsonDocument.Parse(header);
            using var claims = JsonDocument.Parse(payload);
            var root = claims.RootElement;
            if (Text(head.RootElement, "alg") != "HS256" || !root.TryGetProperty("exp", out var expires) || !expires.TryGetInt64(out var seconds) || seconds < DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                || (root.TryGetProperty("nbf", out var from) && from.TryGetInt64(out var start) && start > DateTimeOffset.UtcNow.Add(Tolerance).ToUnixTimeSeconds())
                || !Values(root, "aud").Contains("graph") || (Text(root, "appKey") is { } key && key != options.AppKey))
            {
                return null;
            }
            var roles = Values(root, "role").Append(Visibility.Everyone).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return new Reader { SeesDrafts = true, SeesExpired = true, Roles = roles, User = Text(root, "sub") };
        }
        catch (Exception problem) when (problem is JsonException or InvalidOperationException)
        {
            return null;
        }

        static string? Text(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        static IReadOnlyList<string> Values(JsonElement element, string name) => element.TryGetProperty(name, out var value)
            ? value.ValueKind == JsonValueKind.Array ? [.. value.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!)] : value.ValueKind == JsonValueKind.String ? [value.GetString()!] : []
            : [];
    }

    /// <summary>Someone with the secret can ask on behalf of a visitor, and then sees what that visitor may see.</summary>
    private static Reader Trusted(HttpRequest request)
    {
        var user = Uri.UnescapeDataString(request.Headers["cg-username"].ToString());
        var roles = request.Headers["cg-roles"].ToString().Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seesDeleted = IsOn("cg-include-deleted");
        var seesExpired = IsOn("cg-include-expired");
        if (user.Length == 0 && roles.Count == 0)
        {
            return seesDeleted || seesExpired ? new Reader { SeesDrafts = true, SeesDeleted = seesDeleted, SeesExpired = seesExpired } : Reader.Trusted;
        }
        return new Reader { SeesDrafts = true, SeesDeleted = seesDeleted, SeesExpired = seesExpired, User = user, Roles = roles };

        bool IsOn(string name) => request.Headers[name].ToString().Equals("true", StringComparison.OrdinalIgnoreCase);
    }

    private byte[]? Secret() => Decode(options.Secret ?? "") is { Length: > 0 } secret ? secret : null;

    private static byte[]? Decode(string base64)
    {
        var bytes = new byte[base64.Length];
        return Convert.TryFromBase64String(base64, bytes, out var length) ? bytes[..length] : null;
    }

    private static byte[]? Base64UrlDecode(string text) => Base64Url.IsValid(text) ? Base64Url.DecodeFromChars(text) : null;

    /// <summary>Takes as long for a wrong key as for the right one, so that the time says nothing.</summary>
    private static bool Same(string given, string expected) => CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(given)), SHA256.HashData(Encoding.UTF8.GetBytes(expected)));
}
