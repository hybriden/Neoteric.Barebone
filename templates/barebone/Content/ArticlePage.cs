using System.ComponentModel.DataAnnotations;
using EPiServer.Core;
using EPiServer.DataAnnotations;
using EPiServer.Web;
using Neoteric.Barebone;

namespace Company.Site.Content;

[ContentType(DisplayName = "Article", GUID = "7d0c1a52-3f0e-4b57-9f0b-6a4d6a3c1e02")]
public class ArticlePage : PageData
{
    [Display(Order = 10)]
    public virtual string? Heading { get; set; }

    [Display(Order = 20)]
    [UIHint(UIHint.Textarea)]
    public virtual string? MainIntro { get; set; }

    [Display(Order = 30)]
    [UIHint(UIHint.Image)]
    public virtual ContentReference? Image { get; set; }

    [Display(Order = 40)]
    public virtual XhtmlString? MainBody { get; set; }

    [Display(Order = 50)]
    public virtual ContentArea? MainArea { get; set; }
}

/// <summary>What an article looks like in a content area. Its component is ArticleTeaser.tsx.</summary>
public class ArticleTeaser : PageTeaser<ArticlePage, ArticleTeaser.Model>
{
    public record Model(string? Heading, string? Intro, string? Image, string? Url);

    public override Model Create(ArticlePage page, PropsScope scope) =>
        new(page.Heading ?? page.Name, page.MainIntro, scope.UrlTo(page.Image), scope.UrlTo(page.ContentLink));
}
