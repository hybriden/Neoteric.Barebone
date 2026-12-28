using EPiServer.DataAnnotations;
using EPiServer.VisualBuilder;

namespace Company.Site.Content;

/// <summary>A page that editors lay out themselves in Visual Builder.</summary>
[ContentType(DisplayName = "Experience", GUID = "7d0c1a52-3f0e-4b57-9f0b-6a4d6a3c1e05")]
public class ExperiencePage : ExperienceData;

/// <summary>A part of an experience, with rows and columns for blocks.</summary>
[ContentType(DisplayName = "Section", GUID = "7d0c1a52-3f0e-4b57-9f0b-6a4d6a3c1e06")]
public class Section : SectionData;
