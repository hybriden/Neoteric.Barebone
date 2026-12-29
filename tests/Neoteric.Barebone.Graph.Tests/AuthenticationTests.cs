using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Neoteric.Barebone.Graph.Http;
using Neoteric.Barebone.Graph.Search;

namespace Neoteric.Barebone.Graph.Tests;

public sealed class AuthenticationTests
{
    private const string AppKey = "the-app";
    private static readonly byte[] SecretBytes = Encoding.UTF8.GetBytes("made up for this test only");
    private static readonly string Secret = Convert.ToBase64String(SecretBytes);
    private static readonly byte[] Body = "{\"query\":\"{ a }\"}"u8.ToArray();

    private readonly Authentication _authentication = new(new BareboneGraphOptions { AppKey = AppKey, Secret = Secret, SingleKey = "the-public-key" });

    [Fact]
    public void The_public_key_works_in_the_header_and_in_the_address()
    {
        Assert.Same(Reader.Public, Read("epi-single the-public-key"));
        Assert.Same(Reader.Public, Read("", "?auth=the-public-key"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("epi-single")]
    [InlineData("epi-single wrong")]
    [InlineData("Basic wrong")]
    [InlineData("Basic dGhlLWFwcDp3cm9uZw==")]
    [InlineData("Bearer a.b.c")]
    [InlineData("epi-hmac the-app:1:n:c2ln")]
    [InlineData("Other the-public-key")]
    public void Anything_else_does_not(string header) => Assert.Null(Read(header));

    /// <summary>A site that has not been given keys must not take empty ones for the right ones.</summary>
    [Theory]
    [InlineData("epi-single ")]
    [InlineData("Basic Og==")]
    [InlineData("epi-hmac :1:n:")]
    public void Without_keys_nobody_gets_in(string header) => Assert.Null(new Authentication(new BareboneGraphOptions()).Read(Request(header), Body));

    /// <summary>Spaces are valid base 64 for nothing at all, and anybody can sign with nothing.</summary>
    [Fact]
    public void A_secret_of_spaces_signs_nothing()
    {
        var authentication = new Authentication(new BareboneGraphOptions { AppKey = AppKey, Secret = "  ", SingleKey = " " });
        var token = $"{Base64Url.EncodeToString("{\"alg\":\"HS256\"}"u8)}.{Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"{{\"exp\":{DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds()},\"aud\":\"graph\"}}"))}";
        Assert.Null(authentication.Read(Request($"Bearer {token}.{Base64Url.EncodeToString(HMACSHA256.HashData(Array.Empty<byte>(), Encoding.UTF8.GetBytes(token)))}"), Body));
        Assert.Null(authentication.Read(Request("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{AppKey}:  "))), Body));
    }

    [Fact]
    public void Knows_the_app_key_before_reading_the_body()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Assert.True(_authentication.HasAppKey(Request(Sign(now))));
        Assert.False(_authentication.HasAppKey(Request($"epi-hmac other:{now}:n:c2ln")));
        Assert.False(_authentication.HasAppKey(Request("epi-single the-public-key")));
        Assert.False(_authentication.HasAppKey(Request("")));
    }

    [Fact]
    public void The_app_key_and_secret_see_drafts() => Assert.True(Read("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{AppKey}:{Secret}")))!.SeesDrafts);

    [Fact]
    public void A_signature_covers_the_body_the_address_and_the_time()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Assert.True(Read(Sign(now))!.SeesDrafts);
        Assert.Null(_authentication.Read(Request(Sign(now)), "{}"u8));
        Assert.Null(Read(Sign(now), "?cache=false"));
        Assert.Null(Read(Sign(now - (10 * 60 * 1000))));
    }

    [Fact]
    public void A_preview_token_has_the_rights_of_its_roles_until_it_expires()
    {
        var reader = Read("Bearer " + Token("HS256", DateTimeOffset.UtcNow.AddMinutes(5)));
        Assert.True(reader!.SeesDrafts);
        Assert.Contains("Editors", reader.Roles!);
        Assert.Null(Read("Bearer " + Token("HS256", DateTimeOffset.UtcNow.AddMinutes(-1))));
        Assert.Null(Read("Bearer " + Token("none", DateTimeOffset.UtcNow.AddMinutes(5))));
    }

    private Reader? Read(string header, string query = "") => _authentication.Read(Request(header, query), Body);

    private static HttpRequest Request(string header, string query = "")
    {
        var request = new DefaultHttpContext().Request;
        (request.Method, request.Path, request.QueryString) = ("POST", "/content/v2", new QueryString(query));
        request.Headers.Authorization = header;
        return request;
    }

    private static string Sign(long time)
    {
#pragma warning disable CA5351 // The protocol wants it.
        var hash = Convert.ToBase64String(MD5.HashData(Body));
#pragma warning restore CA5351
        var signature = HMACSHA256.HashData(SecretBytes, Encoding.UTF8.GetBytes($"{AppKey}POST/content/v2{time}nonce{hash}"));
        return $"epi-hmac {AppKey}:{time}:nonce:{Convert.ToBase64String(signature)}";
    }

    private static string Token(string algorithm, DateTimeOffset expires)
    {
        var content = $"{Encode($$"""{"alg":"{{algorithm}}","typ":"JWT"}""")}.{Encode($$"""{"aud":"graph","role":["Editors"],"exp":{{expires.ToUnixTimeSeconds()}}}""")}";
        return $"{content}.{Base64Url.EncodeToString(HMACSHA256.HashData(SecretBytes, Encoding.UTF8.GetBytes(content)))}";

        static string Encode(string text) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(text));
    }
}
