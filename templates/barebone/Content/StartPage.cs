using System.ComponentModel.DataAnnotations;
using EPiServer.Core;
using EPiServer.DataAnnotations;

namespace Company.Site.Content;

[ContentType(DisplayName = "Start page", GUID = "7d0c1a52-3f0e-4b57-9f0b-6a4d6a3c1e01")]
public class StartPage : PageData
{
    [Display(Order = 10)]
    public virtual string? Heading { get; set; }

    [Display(Order = 20)]
    public virtual ContentArea? MainArea { get; set; }
}
