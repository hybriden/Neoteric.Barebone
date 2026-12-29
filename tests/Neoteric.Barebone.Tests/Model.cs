using System.Text.Json.Serialization;
using EPiServer.Core;
using EPiServer.DataAnnotations;
using EPiServer.SpecializedProperties;
using Neoteric.Barebone.Json;
using Neoteric.Barebone.TypeScript;

namespace Neoteric.Barebone.Tests;

// A small site. The assembly is scanned, so everything here takes part in every test.

public enum Theme
{
    Light,
    Dark
}

[ContentType]
public class ArticlePage : PageData
{
    public virtual string? Heading { get; set; }
    public virtual int SortOrder { get; set; }
    public virtual double? Rating { get; set; }
    public virtual Theme Theme { get; set; }
    public virtual XhtmlString? MainBody { get; set; }
    public virtual ContentReference? Related { get; set; }
    public virtual LinkItemCollection? Links { get; set; }
    public virtual IList<string>? Tags { get; set; }
    public virtual ContentArea? MainArea { get; set; }
    public virtual HeroBlock? Hero { get; set; }

    [PropsConverter(typeof(ImageMapper))]
    public virtual ContentReference? Image { get; set; }

    [JsonPropertyName("seoTitle")]
    public virtual string? MetaTitle { get; set; }

    [JsonIgnore]
    public virtual string? InternalNote { get; set; }

    [Ignore]
    public virtual string? NotStored { get; set; }

    public string Shout => (Heading ?? "").ToUpperInvariant();
}

[ContentType]
public class NewsPage : ArticlePage
{
    public override string? Heading
    {
        get => base.Heading ?? "No heading";
        set => base.Heading = value;
    }
}

/// <summary>A generic type with a converter of its own, which decides its TypeScript as well.</summary>
[PropsConverter(typeof(TextsConverter<>))]
public record Texts<TResources>(string Prefix);

public class TextsConverter<TResources> : PropsConverter<Texts<TResources>>
{
    public override void Write(PropsWriter writer, Texts<TResources> value, PropsScope scope)
    {
        writer.WriteStartObject();
        foreach (var property in typeof(TResources).GetProperties())
        {
            writer.WriteName(property.Name);
            writer.WriteString(value.Prefix + property.Name);
        }

        writer.WriteEndObject();
    }

    public override string TypeScript(TypeScriptTypes types) =>
        $"{{ {string.Join("; ", typeof(TResources).GetProperties().Select(property => $"{property.Name}: string"))} }}";
}

[ContentType]
public class PlainPage : PageData
{
    public virtual string? Heading { get; set; }
    public virtual ContentArea? MainArea { get; set; }
}

[ContentType]
public class HeroBlock : BlockData
{
    public virtual string? Title { get; set; }
    public virtual ContentArea? Nested { get; set; }
}

[ContentType]
public class SharedBlock : HeroBlock, IContent
{
    public ContentReference ContentLink { get; set; } = ContentReference.EmptyReference;
    public ContentReference ParentLink { get; set; } = ContentReference.EmptyReference;
    public string Name { get; set; } = "";
    public Guid ContentGuid { get; set; }
    public bool IsDeleted { get; set; }
}

[ContentType]
public class BrokenBlock : BlockData
{
    public virtual string Before { get; set; } = "before";
    public virtual IEnumerable<string> Fails => Enumerable.Range(0, 3).Select(i => i < 2 ? "partial" : throw new InvalidOperationException("Boom"));
    public virtual string After { get; set; } = "after";
}

public record Image(string? Src, string Alt);

public class ImageMapper : PropsMapper<ContentReference, Image>
{
    public override Image? Map(ContentReference value, PropsScope scope) => new(scope.UrlTo(value), "An image");
}

public record Stats(int WordCount, ContentReference? Source, Stats? Parent = null);

/// <summary>Stands in for a service that belongs to a request.</summary>
public class RequestState
{
    public int Extra { get; set; }
}

public class ArticleStats(RequestState request) : PropsExtension<ArticlePage, Stats>
{
    public override string Name => "stats";

    public override Stats? GetValue(ArticlePage content, PropsScope scope) =>
        new((content.Heading?.Length ?? 0) + request.Extra, content.Related);
}

public record Teaser(string? Title, string Kind);

public class ArticleTeaser : PageTeaser<ArticlePage, Teaser>
{
    public override Teaser Create(ArticlePage page, PropsScope scope) => new(page.Heading, "article");
}

public class NewsTeaser : PageTeaser<NewsPage, Teaser>
{
    public override Teaser Create(NewsPage page, PropsScope scope) => new(page.Heading, "news");
}

/// <summary>Has a name that means something else in TypeScript, and props that are hard to get right.</summary>
[ContentType]
public class Record : BlockData
{
    public virtual string NeverFilledIn { get; set; } = "";
    public virtual LocalPart Local { get; set; } = new();
    public virtual string? Key { get; set; }
    public string Computed => "";
    public IDictionary<string, int> Map => new Dictionary<string, int>();
    public Box<Point>.Lid Lid => new(new(1, 2));
    public ListOfItself? Itself => null;
    public Point[,]? Grid => null;
}

[ContentType]
public class LocalPart : BlockData;

public record struct Point(int X, int Y);

public class ListOfItself : List<ListOfItself>;

#pragma warning disable CA1000, CA1034, CA1724 // As others may have them
public record Box<T>(T Content)
{
    public record Lid(T Under);
}

[ContentType]
public class OfferBlock : BlockData
{
    public virtual string? Heading { get; set; }
    public virtual int Price { get; set; }
    public virtual ContentReference? Target { get; set; }

    [JsonIgnore]
    public virtual string? InternalNote { get; set; }

    public virtual Uri? NothingConvertsThis { get; set; }
}

[ContentType]
public class SpecialOfferBlock : OfferBlock;

[ContentType]
public class LastOfferBlock : OfferBlock;

public record Offer(string? Title, string PriceText, ContentReference? Target, IEnumerable<string> Details);

public class OfferModel(RequestState request) : PropsModel<OfferBlock, Offer>
{
    public override Offer Create(OfferBlock block, PropsScope scope) => block.Heading switch
    {
        "throws" => throw new InvalidOperationException("No offer"),
        "null" => null!,
        "partial" => new(block.Heading, "", null, Enumerable.Range(0, 2).Select(i => i == 0 ? "a" : throw new InvalidOperationException("Boom"))),
        _ => new(block.Heading, $"kr {block.Price + request.Extra}", block.Target, [])
    };
}

public record LastOffer(string Left);

public class LastOfferModel : PropsModel<LastOfferBlock, LastOffer>
{
    public override LastOffer Create(LastOfferBlock block, PropsScope scope) => new("1 left");
}

public class OfferCampaign : PropsExtension<OfferBlock, string>
{
    public override string Name => "campaign";

    public override string GetValue(OfferBlock content, PropsScope scope) => "Summer";
}

[ContentType]
public class OfferPage : PageData
{
    public virtual IList<OfferBlock>? Offers { get; set; }
}

[ContentType]
public class SharedOfferBlock : OfferBlock, IContent
{
    public ContentReference ContentLink { get; set; } = ContentReference.EmptyReference;
    public ContentReference ParentLink { get; set; } = ContentReference.EmptyReference;
    public string Name { get; set; } = "";
    public Guid ContentGuid { get; set; }
    public bool IsDeleted { get; set; }
}

[ContentType]
public class EventPage : PageData
{
    public virtual string? Heading { get; set; }
    public virtual ContentArea? MainArea { get; set; }
}

public record EventInfo(string? Title, ContentArea? Area, string Locale);

public class EventModel : PropsModel<EventPage, EventInfo>
{
    public override EventInfo Create(EventPage page, PropsScope scope) => new(page.Heading, page.MainArea, "from the model");
}

public record MenuItem(string Text, IReadOnlyList<MenuItem> Children);

public record SiteContext(string SiteName, IReadOnlyList<MenuItem> Menu, IReadOnlyDictionary<string, string> Texts);

public class SiteContextSource : PageContext<SiteContext>
{
    public static AsyncLocal<bool> Fail { get; } = new();

    public override ValueTask<SiteContext?> CreateAsync(PageData page, CancellationToken cancellationToken) =>
        Fail.Value
            ? throw new InvalidOperationException("No settings")
            : new(new SiteContext("Site", [new("Home", [new("Child", [])])], new Dictionary<string, string> { ["readMore"] = "Les mer" }));
}

[ContentType]
public class NestingBlock : BlockData
{
    public virtual string? Heading { get; set; }
    public virtual SharedBlock? Inner { get; set; }
    public virtual IList<NestingBlock>? List { get; set; }
}

[ContentType]
public class NestingPage : PageData
{
    public virtual string? Heading { get; set; }
    public virtual NestingBlock? Outer { get; set; }
    public virtual OfferBlock? Offer { get; set; }
    public virtual ContentArea? Area { get; set; }
}

/// <summary>A base class somebody forgot to make abstract. The CMS does not know it.</summary>
public class NotAContentType : BlockData
{
    public virtual string? Heading { get; set; }
}

[ContentType]
public class OddPage : PageData
{
    public virtual NotAContentType? Odd { get; set; }
}
