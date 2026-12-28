using EPiServer.Core;
using EPiServer.DataAnnotations;
using EPiServer.Framework.DataAnnotations;

namespace Company.Site.Content;

[ContentType(DisplayName = "Image", GUID = "7d0c1a52-3f0e-4b57-9f0b-6a4d6a3c1e04")]
[MediaDescriptor(ExtensionString = "jpg,jpeg,png,gif,webp,avif")]
public class ImageFile : ImageData;
