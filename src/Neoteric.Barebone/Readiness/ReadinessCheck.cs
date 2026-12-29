using System.Security.Principal;
using System.Text.RegularExpressions;
using EPiServer;
using EPiServer.Core;
using EPiServer.Core.Html.StringParsing;
using EPiServer.Security;
using EPiServer.Web;
using EPiServer.Web.Routing;
using Neoteric.Barebone.Contracts;
using Neoteric.Barebone.Conversion;
using Neoteric.Barebone.TypeScript;

namespace Neoteric.Barebone.Readiness;

/// <summary>
/// Finds what will not follow along to a front end that gets its content from Optimizely Graph: it reads all of the content once, and
/// looks at the C# code of the site.
/// </summary>
internal sealed partial class ReadinessCheck(
    IContentRepository repository,
    IContentAccessEvaluator access,
    IPublishedStateAssessor publishedState,
    IContentAreaLoader areaLoader,
    IUrlResolver urls,
    BareboneOptions options,
    AssemblyScan scan,
    PropsContracts contracts,
    BuiltInConverters builtIn)
{
    private const int BatchSize = 100;

    private static readonly IPrincipal Anonymous = new GenericPrincipal(new GenericIdentity(""), []);

    private readonly ReadinessReport _report = new();

    // The pages and files that not everyone can see, by their parents.
    private readonly Dictionary<int, (int Parent, string Place)> _restricted = [];

    public ReadinessReport Run(CancellationToken cancellationToken = default)
    {
        foreach (var links in repository.GetDescendents(ContentReference.RootPage).Chunk(BatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var link in links)
                Check(link);
        }

        _report.Restricted.Total = _restricted.Count;
        foreach (var (parent, place) in _restricted.Values.Where(item => !_restricted.ContainsKey(item.Parent)))
            _report.Restricted.Add(place);

        CheckCode();
        return _report;
    }

    private void Check(ContentReference link)
    {
        var place = $"Content {link}";
        try
        {
            var versions = repository.GetLanguageBranches<IContent>(link).Where(content => !content.IsDeleted).ToList();
            if (versions is not [var content, ..])
                return;

            _report.Checked++;
            place = PlaceOf(content);

            // Nobody without an account can read a draft either, whatever its access rights are.
            if (content is PageData or IContentMedia && versions.Any(version => publishedState.IsPublished(version, PublishedStateCondition.None)) && !access.HasAccess(content, Anonymous, AccessLevel.Read))
                _restricted.Add(link.ID, (content.ParentLink?.ID ?? 0, place));

            if (IsForm(content.GetOriginalType()))
                _report.Forms.Add(place);

            foreach (var version in versions)
                CheckProperties(version, version is ILocale { Language.Name: { Length: > 0 } language } && versions.Count > 1 ? $"{place}, in {language}" : place, "");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // One that cannot be read should not hide the rest.
            _report.Failed.Add($"{place}: {exception.GetBaseException().Message.ReplaceLineEndings(" ")}");
        }
    }

    private void CheckProperties(IContentData content, string place, string path)
    {
        foreach (var property in content.Property.Where(property => !property.IsNull))
        {
            switch (property.Value)
            {
                case ContentArea area:
                    CheckArea(area, place, path + property.Name);
                    break;
                case XhtmlString text:
                    CheckText(text.Fragments, place, path + property.Name);
                    break;
                case BlockData block:
                    CheckProperties(block, place, $"{path}{property.Name}.");
                    break;
                case IEnumerable<BlockData> blocks:
                    foreach (var block in blocks)
                        CheckProperties(block, place, $"{path}{property.Name}.");
                    break;
                case IEnumerable<XhtmlString> texts:
                    foreach (var text in texts)
                        CheckText(text.Fragments, place, path + property.Name);
                    break;
            }
        }
    }

    private void CheckArea(ContentArea area, string place, string property)
    {
        foreach (var item in area.Items)
        {
            if (item.AllowedRoles?.Any() == true)
                _report.Audiences.Add($"{place}: {property}");

            // Shared content is looked at by itself. This is only here.
            if (ContentReference.IsNullOrEmpty(item.ContentLink) && areaLoader.LoadContent(item) is { } inline)
                CheckProperties(inline, place, property + ".");
        }
    }

    private void CheckText(StringFragmentCollection fragments, string place, string property)
    {
        foreach (var fragment in fragments)
        {
            switch (fragment)
            {
                case PersonalizedContentFragment part:
                    _report.Audiences.Add($"{place}: {property}");
                    CheckText(part.Fragments, place, property);
                    break;

                // CMS 13 takes it for ordinary text, and shows it to everyone, if the site has not added visitor groups.
                case StaticFragment markup when markup.InternalFormat.Contains(" data-groups=\"", StringComparison.Ordinal):
                    _report.Audiences.Add($"{place}: {property}");
                    break;
                case ContentFragment block:
                    _report.BlocksInText.Add($"{place}: {property}");
                    if (CmsBridge.IsForAudience(block))
                        _report.Audiences.Add($"{place}: {property}");

                    if (ContentReference.IsNullOrEmpty(block.ContentLink) && block.ContentGuid == Guid.Empty && block.GetContent() is { } inline)
                        CheckProperties(inline, place, property + ".");
                    break;
            }
        }
    }

    private void CheckCode()
    {
        var map = new GraphMap(contracts, contracts.WithoutConverters(builtIn, scan), scan);
        foreach (var type in scan.ContentTypes)
        {
            try
            {
                foreach (var gap in map.Gaps(type))
                    _report.Code.Add($"`{gap.Component}`: {(gap.Members is { } members ? string.Join(", ", members.Select(member => $"`{member}`")) : $"all of `{gap.Model!.Name}`")}");
            }
            catch (Exception exception)
            {
                // Barebone has something against the type, which does not make the rest less useful.
                _report.Failed.Add($"`{type.Name}`: {exception.GetBaseException().Message.ReplaceLineEndings(" ")}");
            }
        }

        if (scan.ContextType is { } context)
            _report.Code.Add($"Every page: `{context.Name}`");

        foreach (var type in options.Assemblies.SelectMany(assembly => assembly.GetTypes()).Where(type => type is { IsClass: true, IsAbstract: false } && type.IsAssignableTo(typeof(IRenderTemplate))).OrderBy(type => type.FullName, StringComparer.Ordinal))
            _report.Controllers.Add($"`{type.FullName}`");
    }

    /// <summary>Optimizely Forms is a package of its own, so its types are known by name.</summary>
    private static bool IsForm(Type? type)
    {
        for (; type is not null; type = type.BaseType)
        {
            if (type.FullName == "EPiServer.Forms.Implementation.Elements.FormContainerBlock")
                return true;
        }

        return false;
    }

    private string PlaceOf(IContent content)
    {
        var name = $"{MarkdownSyntax().Replace(content.Name, @"\$0")} ({content.GetOriginalType().Name}, {content.ContentLink.ID})";
        return content is PageData && urls.GetUrl(content.ContentLink) is { Length: > 0 } url ? $"[{name}]({url})" : name;
    }

    /// <summary>What an editor may have in a name without meaning anything by it.</summary>
    [GeneratedRegex(@"[\\`*_\[\]<>]")]
    private static partial Regex MarkdownSyntax();
}
