using System.Diagnostics;
using EPiServer;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.Web;
using Microsoft.Extensions.Logging;
using Neoteric.Barebone.Graph.Cms;
using Neoteric.Barebone.Graph.Documents;
using Neoteric.Barebone.Graph.Resources;
using Neoteric.Barebone.Graph.Schema;

namespace Neoteric.Barebone.Graph.Index;

/// <param name="Link">The item that changed.</param>
/// <param name="WithDescendants">Whether what is below it changed too, as when it is moved.</param>
/// <param name="IsPublic">Whether visitors can notice. A saved draft only matters to editors.</param>
/// <param name="IsOurs">Whether it happened on this server. That one tells the webhooks, so that they hear it once.</param>
internal sealed record Change(ContentReference Link, bool WithDescendants, bool IsPublic, bool IsOurs = true);

/// <summary>Keeps the current <see cref="Snapshot"/>. A query waits for changes that were made before it, so nobody sees old content right after saving.</summary>
internal sealed partial class GraphIndex(ContentSource source, TypeReader types, ILanguageBranchRepository languages, IContentLoader contentLoader, ResourceStore resources, VersionRoom room, WebhookSender webhooks, IPermanentLinkMapper permanentLinks, ILogger<GraphIndex> logger) : IDisposable
{
    private static readonly TimeSpan RebuildPause = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _gate = new(1);
    private readonly Lock _lock = new();
    private List<Change> _waiting = [];
    private List<Change>? _duringRebuild;
    private TypeMap? _types;
    private volatile Snapshot? _snapshot;
    private volatile bool _hasWork = true;
    private volatile bool _resourcesChanged;
    private volatile bool _isBuilding;
    private long _tryAgainAt;
    private bool _rebuildAgain;

    public ValueTask<Snapshot> Current(CancellationToken cancelled) => !_hasWork && _snapshot is { } snapshot ? ValueTask.FromResult(snapshot) : CatchUp(cancelled);

    /// <summary>Whether somebody has to hear of changes even if nobody asks anything.</summary>
    public bool HasWebhooks => _isBuilding || _snapshot is { Resources.Webhooks.Count: > 0 } || (_resourcesChanged && _snapshot is not null);

    public void Add(Change change)
    {
        lock (_lock)
        {
            _waiting.Add(change);
            _duringRebuild?.Add(change);
            _hasWork = true;
        }
    }

    public void ResourcesChanged()
    {
        lock (_lock)
        {
            _resourcesChanged = true;
            _hasWork = true;
        }
    }

    /// <summary>Reads the versions that are not published ahead of time, one by one, so that the first search of an editor is as fast as the next.</summary>
    public async Task ReadVersions(CancellationToken cancelled)
    {
        var snapshot = await Current(cancelled).ConfigureAwait(false);
        await Detached.Run(() =>
        {
            foreach (var entry in snapshot.Entries.TakeWhile(_ => !room.IsFull && !cancelled.IsCancellationRequested))
            {
                entry.ReadAll();
            }
            return true;
        }).ConfigureAwait(false);
        if (room.IsFull)
        {
            LogManyVersions();
        }
    }

    /// <summary>For changes to content types, languages and sites, which can touch everything. Queries get the old answers until the new ones are ready.</summary>
    public void Rebuild()
    {
        lock (_lock)
        {
            if (_snapshot is null)
            {
                // The first time, only what has been read already can be too old.
                _rebuildAgain |= _isBuilding;
                return;
            }
            if (_duringRebuild is not null)
            {
                _rebuildAgain = true;
                return;
            }
            _duringRebuild = [];
        }
        _ = Task.Run(async () =>
        {
            try
            {
                // Changes to content types come in bursts.
                await Task.Delay(TimeSpan.FromMilliseconds(200)).ConfigureAwait(false);
                var (map, snapshot) = await Detached.Run(() => Build(CancellationToken.None)).ConfigureAwait(false);
                await _gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    lock (_lock)
                    {
                        foreach (var entry in _snapshot?.Entries ?? [])
                        {
                            entry.Replaced();
                        }
                        (_types, _snapshot) = (map, snapshot);
                        // What was done in the meantime has to be done again, but not told again.
                        _waiting = [.. _duringRebuild.Except(_waiting).Select(change => change with { IsOurs = false }), .. _waiting];
                        // Those can have changed too in the meantime.
                        _hasWork = _resourcesChanged = true;
                    }
                }
                finally
                {
                    _gate.Release();
                }
            }
            catch (Exception problem)
            {
                LogRebuildFailed(problem);
                // Nobody will say again that the content types changed, so it is up to us not to forget.
                await Task.Delay(RebuildPause).ConfigureAwait(false);
                lock (_lock)
                {
                    _rebuildAgain = true;
                }
            }
            finally
            {
                bool again;
                lock (_lock)
                {
                    _duringRebuild = null;
                    (again, _rebuildAgain) = (_rebuildAgain, false);
                }
                if (again)
                {
                    Rebuild();
                }
            }
        });
    }

    public void Dispose() => _gate.Dispose();

    private async ValueTask<Snapshot> CatchUp(CancellationToken cancelled)
    {
        await _gate.WaitAsync(cancelled).ConfigureAwait(false);
        try
        {
            while (_snapshot is null || (_hasWork && Environment.TickCount64 >= _tryAgainAt))
            {
                List<Change> changes;
                bool readResources;
                lock (_lock)
                {
                    (changes, _waiting) = (_waiting, []);
                    (readResources, _resourcesChanged) = (_resourcesChanged, false);
                    _hasWork = false;
                }
                try
                {
                    if (_snapshot is not { } snapshot)
                    {
                        await BuildFirst().ConfigureAwait(false);
                    }
                    else
                    {
                        _snapshot = await Detached.Run(() => Update(snapshot, changes, readResources)).ConfigureAwait(false);
                    }
                }
                catch (Exception problem)
                {
                    lock (_lock)
                    {
                        _waiting.InsertRange(0, changes);
                        _resourcesChanged |= readResources;
                        _hasWork = true;
                    }
                    if (_snapshot is null)
                    {
                        throw;
                    }
                    // Most often the database is away for a moment. What was true a second ago is a better answer than none.
                    _tryAgainAt = Environment.TickCount64 + 1000;
                    LogUpdateFailed(problem);
                }
            }
            return _snapshot;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task BuildFirst()
    {
        lock (_lock)
        {
            _isBuilding = true;
        }
        var again = false;
        try
        {
            var (map, snapshot) = await Detached.Run(() => Build(CancellationToken.None)).ConfigureAwait(false);
            lock (_lock)
            {
                (_types, _snapshot) = (map, snapshot);
                again = _rebuildAgain;
            }
        }
        finally
        {
            lock (_lock)
            {
                (_isBuilding, _rebuildAgain) = (false, false);
            }
        }
        if (again)
        {
            Rebuild();
        }
    }

    private (TypeMap Types, Snapshot Snapshot) Build(CancellationToken cancelled)
    {
        var started = Stopwatch.GetTimestamp();
        var map = types.Read();
        var schema = SchemaBuilder.Build(map.Models, languages.ListEnabled().Select(language => language.Culture.Name));
        var entries = source.ReadAll(map, cancelled);
        var snapshot = new Snapshot(schema, entries, resources.Read());
        LogBuilt(entries.Count, map.Models.Count, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return (map, snapshot);
    }

    private Snapshot Update(Snapshot snapshot, List<Change> changes, bool readResources)
    {
        var entries = snapshot.Entries.ToDictionary(entry => entry.Link);
        var versions = source.Versions();
        var done = new HashSet<ContentReference>();
        var again = new HashSet<Entry>();
        var drafts = new HashSet<Entry>();
        var current = readResources ? resources.Read() : snapshot.Resources;
        var listeners = current.Webhooks;
        var told = new List<DocumentChange>();
        var isOurs = false;
        // Each item is read once. If visitors can notice one of the changes to it, that is how it has to be treated.
        var all = changes.Concat(changes.Where(change => change.WithDescendants).SelectMany(change => Below(change.Link).Select(descendant => change with { Link = descendant, IsPublic = true })));
        foreach (var change in all.GroupBy(change => change.Link.ToReferenceWithoutVersion()).OrderByDescending(group => group.Any(one => one.IsPublic)).ToList())
        {
            isOurs = change.Any(one => one.IsOurs);
            Renew(change.Key, change.Any(one => one.IsPublic));
        }
        isOurs = changes.Exists(change => change.IsOurs);
        foreach (var entry in again.Where(entry => !done.Contains(entry.Link)))
        {
            Read(entry.Link, isPublic: true);
        }
        foreach (var entry in drafts.Where(entry => !done.Contains(entry.Link) && !again.Contains(entry)))
        {
            // Nothing about the item itself is new, so there is nothing to tell.
            isOurs = false;
            Read(entry.Link, isPublic: false);
        }
        webhooks.Tell(listeners, told);
        return new Snapshot(snapshot.Schema, entries.Values, current);

        void Renew(ContentReference link, bool isPublic)
        {
            link = link.ToReferenceWithoutVersion();
            var before = entries.GetValueOrDefault(link);
            if (!done.Add(link))
            {
                return;
            }
            var after = Read(link, isPublic);
            if (((after ?? before)?.Key ?? permanentLinks.Find(link)?.Guid) is not { } key)
            {
                // Gone, and never in Graph by itself. It can still be shown inside something.
                again.UnionWith(snapshot.Unlisted.Where(unlisted => permanentLinks.Find(unlisted) is null).SelectMany(snapshot.Around));
                return;
            }
            if (after is null)
            {
                foreach (var owned in snapshot.OwnedBy(key))
                {
                    Renew(owned.Link, isPublic: true);
                }
            }
            // While something has never been published, its draft is what is shown inside others.
            if (isPublic || before is null || after is null || after.Published.Count == 0 || before.Address != after.Address)
            {
                again.UnionWith(snapshot.Around(key));
                drafts.UnionWith(snapshot.DraftsAround(key));
            }
            if (before?.Address != after?.Address || (before is null && after is null))
            {
                again.UnionWith(snapshot.LinkingTo(key));
                foreach (var descendant in before is null ? [] : Below(link))
                {
                    Renew(descendant, isPublic: true);
                }
            }
        }

        Entry? Read(ContentReference link, bool isPublic)
        {
            var before = entries.GetValueOrDefault(link);
            before?.Replaced();
            var entry = source.Read(link, _types!, versions);
            if (entry is null)
            {
                entries.Remove(link);
            }
            else
            {
                entries[link] = entry;
            }
            if (isOurs && listeners.Count > 0)
            {
                told.AddRange(Differences(before, entry, isPublic));
            }
            return entry;
        }
    }

    private static IEnumerable<DocumentChange> Differences(Entry? before, Entry? after, bool isPublic)
    {
        if (isPublic)
        {
            var now = (after?.Published ?? []).Select(document => document.Id).ToHashSet();
            return [.. (after?.Published ?? []).Select(document => new DocumentChange(document, false)), .. (before?.Published ?? []).Where(document => !now.Contains(document.Id)).Select(document => new DocumentChange(document, true))];
        }
        // The version that was just saved.
        return after?.All.Except(after.Published).MaxBy(document => (document.Root["_metadata"] as Node)?["lastModified"] as DateTime?) is { } draft ? [new DocumentChange(draft, false)] : [];
    }

    private IEnumerable<ContentReference> Below(ContentReference link)
    {
        try
        {
            return [.. contentLoader.GetDescendents(link)];
        }
        catch (ContentNotFoundException)
        {
            return [];
        }
    }

    [LoggerMessage(LogLevel.Information, "Graph is ready: {Items} items of {Types} types, read in {Milliseconds:0} ms.")]
    private partial void LogBuilt(int items, int types, double milliseconds);

    [LoggerMessage(LogLevel.Warning, "The site has more versions than Graph keeps in memory, so editors can find searching slow. Set ContentVersionSynchronizationMode to DraftAndPublishedOnly, or raise MaxVersionsInMemory.")]
    private partial void LogManyVersions();

    [LoggerMessage(LogLevel.Error, "Graph could not read what has changed. It answers with what it had, and tries again in a second.")]
    private partial void LogUpdateFailed(Exception problem);

    [LoggerMessage(LogLevel.Error, "Graph could not be updated after a change to the content types, languages or sites. It goes on with what it had.")]
    private partial void LogRebuildFailed(Exception problem);
}
