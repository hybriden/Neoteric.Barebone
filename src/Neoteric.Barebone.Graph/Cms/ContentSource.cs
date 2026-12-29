using System.Data.Common;
using System.Globalization;
using EPiServer;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.Security;
using Microsoft.Extensions.Logging;
using Neoteric.Barebone.Graph.Documents;
using Neoteric.Barebone.Graph.Index;

namespace Neoteric.Barebone.Graph.Cms;

/// <summary>Reads content from the CMS and makes entries of it.</summary>
internal sealed partial class ContentSource(IContentLoader contentLoader, IContentVersionRepository versionRepository, IContentLanguageSettingsHandler languageSettings, DocumentMapper mapper, VersionRoom room, BareboneGraphOptions options, ILogger<ContentSource> logger)
{
    public Versions Versions() => new(versionRepository);

    /// <summary>The whole site.</summary>
    public IReadOnlyList<Entry> ReadAll(TypeMap types, CancellationToken cancelled)
    {
        if (!IndexersHaveAccess())
        {
            LogNoIndexers(SearchIndexerRole.RoleName);
        }
        var links = contentLoader.GetDescendents(ContentReference.RootPage).Select(link => link.ToReferenceWithoutVersion()).Distinct().ToList();
        var versions = Versions().LoadAll();
        var entries = new Entry?[links.Count];
        Detached.ForEach(links, (i, link) => entries[i] = Read(link, types, versions), cancelled);
        // Two providers can give the same item.
        return [.. entries.OfType<Entry>().DistinctBy(entry => entry.Key)];
    }

    /// <summary>One item. Null when it is gone, or not part of Graph.</summary>
    public Entry? Read(ContentReference link, TypeMap types, Versions versions)
    {
        try
        {
            if (!contentLoader.TryGet<IContent>(link, [LanguageLoaderOption.MasterLanguage()], out var master) || types.Find(master.ContentTypeID) is null || DocumentMapper.IsSystemFolder(master.ContentGuid) || (ContentRules.IsHiddenFromIndexers(master) && IndexersHaveAccess()))
            {
                return null;
            }
            var parent = contentLoader.TryGet<IContent>(master.ParentLink, [LanguageLoaderOption.MasterLanguage()], out var found) ? found : null;
            if (parent is ContentAssetFolder folder && !contentLoader.TryGet<IContent>(folder.ContentOwnerID, [LanguageLoaderOption.MasterLanguage()], out _))
            {
                // Left behind by a page that has been deleted. A job in the CMS removes it later.
                return null;
            }
            var published = Published(link, master, types, versions).ToList();
            return new Entry(
                link,
                master.ContentGuid,
                parent?.ContentGuid.ToString("N"),
                (parent as ContentAssetFolder)?.ContentOwnerID.ToString("N"),
                published,
                () => Others(link, published, types),
                room);
        }
        catch (Exception problem) when (IsAboutTheItem(problem))
        {
            // Better a site without this one page than no site at all.
            LogFailed(problem, link);
            return null;
        }
    }

    /// <summary>In a database made by CMS 13 the role can read everything from the start. One that was made by CMS 12 does not have it, and there it cannot mean anything that an item does not have it either.</summary>
    private bool IndexersHaveAccess() => contentLoader.TryGet<IContent>(ContentReference.RootPage, out var root) && !ContentRules.IsHiddenFromIndexers(root);

    private IEnumerable<Document> Published(ContentReference link, IContent master, TypeMap types, Versions versions)
    {
        var languages = master is ILocalizable { ExistingLanguages: { } existing } && existing.Any() ? existing : [CultureInfo.InvariantCulture];
        var known = versions.Published(link);
        var byLanguage = new Dictionary<string, (IContent Content, ContentVersion? Version)>(StringComparer.OrdinalIgnoreCase);
        foreach (var language in languages)
        {
            if (!contentLoader.TryGet<IContent>(link, [LanguageLoaderOption.Specific(language)], out var content) || !DocumentMapper.IsPublished(content))
            {
                continue;
            }
            var version = known.FirstOrDefault(version => string.IsNullOrEmpty(version.Variation) && (version.LanguageBranch ?? "").Equals(language.Name, StringComparison.OrdinalIgnoreCase))
                ?? (known.Count > 0 ? null : versions.All(link) is [var first, ..] ? first : null);
            byLanguage[language.Name] = (content, version);
            if (mapper.Map(content, version, null, types, versions) is { } document)
            {
                yield return document;
            }
        }

        foreach (var version in known.Where(version => !string.IsNullOrEmpty(version.Variation)))
        {
            if (contentLoader.TryGet<IContent>(version.ContentLink, out var variation) && mapper.Map(variation, version, null, types, versions) is { } document)
            {
                yield return document;
            }
        }

        foreach (var setting in languageSettings.Get(link).Where(setting => setting.LanguageBranchFallback is not null && !byLanguage.ContainsKey(setting.LanguageBranch)).DistinctBy(setting => setting.LanguageBranch, StringComparer.OrdinalIgnoreCase))
        {
            var fallback = setting.LanguageBranchFallback.FirstOrDefault(byLanguage.ContainsKey);
            if (fallback is not null && byLanguage[fallback] is var (content, version) && mapper.Map(content, version, setting.LanguageBranch, types, versions) is { } document)
            {
                yield return document;
            }
        }
    }

    private List<Document> Others(ContentReference link, List<Document> published, TypeMap types)
    {
        if (options.ContentVersionSynchronizationMode == GraphVersions.PublishedOnly)
        {
            return [];
        }
        var known = published.Select(document => document.Version).ToHashSet();
        var versions = Versions();
        var others = new List<Document>();
        foreach (var version in versions.All(link).Where(version => !known.Contains(version.ContentLink.WorkID) && (options.ContentVersionSynchronizationMode == GraphVersions.All || version.Status != VersionStatus.PreviouslyPublished)))
        {
            try
            {
                if (contentLoader.TryGet<IContent>(version.ContentLink, out var content) && mapper.Map(content, version, null, types, versions) is { } document)
                {
                    others.Add(document);
                }
            }
            catch (Exception problem) when (IsAboutTheItem(problem))
            {
                LogFailed(problem, version.ContentLink);
            }
        }
        return others;
    }

    /// <summary>When the database is away, the item is not to blame. Then everything is read again later, or the item would be missing until somebody changes it.</summary>
    private static bool IsAboutTheItem(Exception problem)
    {
        for (var inner = problem; inner is not null; inner = inner.InnerException)
        {
            if (inner is DbException or TimeoutException or OperationCanceledException)
            {
                return false;
            }
        }
        return true;
    }

    [LoggerMessage(LogLevel.Warning, "The role {Role} has no access to the root page, so it is not used to decide what is in Graph. The Graph service does use it: give it read access before you switch, or the service gets no content.")]
    private partial void LogNoIndexers(string role);

    [LoggerMessage(LogLevel.Error, "Graph leaves out {Content}, because it could not be read.")]
    private partial void LogFailed(Exception problem, ContentReference content);
}
