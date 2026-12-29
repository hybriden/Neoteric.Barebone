using Neoteric.Barebone.Graph.Documents;

namespace Neoteric.Barebone.Graph.Search;

/// <summary>Whoever is asking, and what they may see.</summary>
internal sealed class Reader
{
    /// <summary>Someone with the public key: only what everyone may read, and only what is published now.</summary>
    public static Reader Public { get; } = new() { Roles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Visibility.Everyone } };

    /// <summary>Someone with the secret key: everything, drafts too.</summary>
    public static Reader Trusted { get; } = new() { SeesDrafts = true };

    /// <summary>Null means that access rights do not matter.</summary>
    public IReadOnlySet<string>? Roles { get; init; }

    public string? User { get; init; }

    public bool SeesDrafts { get; init; }

    public bool SeesDeleted { get; init; }

    public bool SeesExpired { get; init; }

    public bool CanSee(Node node) => node.Visibility is null || CanSee(node.Visibility);

    public bool CanSee(Visibility item) =>
        (SeesDrafts || item.IsPublished)
        && (SeesDeleted || !item.IsDeleted)
        && (SeesExpired || item.Expires is not { } expires || expires > DateTime.UtcNow)
        && (Roles is null || (User is not null && item.Users.Contains(User)) || item.Roles.Overlaps(Roles));
}
