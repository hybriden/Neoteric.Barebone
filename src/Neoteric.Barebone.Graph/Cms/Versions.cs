using System.Collections.Concurrent;
using EPiServer.Core;
using EPiServer.DataAbstraction;

namespace Neoteric.Barebone.Graph.Cms;

/// <summary>Which version of an item is the published one. Remembered for as long as one update of the index takes.</summary>
internal sealed class Versions(IContentVersionRepository repository)
{
    private readonly ConcurrentDictionary<ContentReference, IReadOnlyList<ContentVersion>> _published = new();
    private bool _knowsAll;

    /// <summary>Gets all of them in one go, for when the whole site is read.</summary>
    public Versions LoadAll()
    {
        const int PageSize = 5000;
        var all = new List<ContentVersion>();
        while (true)
        {
            var page = repository.List(new VersionFilter { Statuses = [VersionStatus.Published], IncludeTotalCount = false }, all.Count, PageSize, out _).ToList();
            all.AddRange(page);
            if (page.Count < PageSize)
            {
                break;
            }
        }
        foreach (var versions in all.GroupBy(version => version.ContentLink.ToReferenceWithoutVersion()))
        {
            _published[versions.Key] = [.. versions.DistinctBy(version => version.ContentLink.WorkID)];
        }
        _knowsAll = true;
        return this;
    }

    public IReadOnlyList<ContentVersion> Published(ContentReference link)
    {
        link = link.ToReferenceWithoutVersion();
        // Folders have versions as well, but those are never published.
        return _published.TryGetValue(link, out var versions) ? versions : _knowsAll ? [] : _published.GetOrAdd(link, key => [.. repository.ListPublished(key)]);
    }

    public IReadOnlyList<ContentVersion> All(ContentReference link) => [.. repository.List(link.ToReferenceWithoutVersion())];
}
