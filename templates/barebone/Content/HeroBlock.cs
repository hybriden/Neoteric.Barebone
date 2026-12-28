using System.ComponentModel.DataAnnotations;
using EPiServer.Core;
using EPiServer.DataAnnotations;
using EPiServer.Web;

namespace Company.Site.Content;

[ContentType(DisplayName = "Hero", GUID = "7d0c1a52-3f0e-4b57-9f0b-6a4d6a3c1e03")]
public class HeroBlock : BlockData
{
    [Display(Order = 10)]
    public virtual string? Heading { get; set; }

    [Display(Order = 20)]
    [UIHint(UIHint.Textarea)]
    public virtual string? Text { get; set; }

    [Display(Order = 30)]
    [UIHint(UIHint.Image)]
    public virtual ContentReference? Image { get; set; }
}
