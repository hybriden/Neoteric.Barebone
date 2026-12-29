using System.Globalization;
using System.Text;

namespace Neoteric.Barebone.Readiness;

/// <summary>What the check found, and what to do about it.</summary>
internal sealed class ReadinessReport
{
    /// <summary>More examples than this do not help anyone.</summary>
    private const int MaxPlaces = 50;

    public int Checked { get; set; }

    public Finding Audiences { get; } = new(
        "Audiences",
        "Graph gives everyone the same content, so a front end cannot tell which audience (visitor group) a visitor belongs to. Decide for each whether it is still needed. If it is, let the front end choose, or keep the page in the CMS site.");

    public Finding Forms { get; } = new(
        "Forms",
        "The front end can show a form from Optimizely Forms, but has to receive the answers itself. Plan where they go, or keep pages with forms in the CMS site for now.");

    public Finding Restricted { get; } = new(
        "Restricted pages and files",
        "Not everyone can read these. The front end only gets what everyone can read, so it needs a way to sign in and ask as that user. Only the topmost in each part of the tree is listed.");

    public Finding BlocksInText { get; } = new(
        "Blocks in rich text",
        "Barebone turns these into components, but Graph only has the text around them. Move the block to a content area, or split the text in two.");

    public Finding Code { get; } = new(
        "Props that only C# makes",
        "Extensions, converters, models, teasers and the page context. Each becomes a function in the front end, or a field you add to Graph.");

    public Finding Controllers { get; } = new(
        "Controllers and view components of your own",
        "These render content, and what they do has to be done in a component.");

    public Finding Failed { get; } = new("Content that could not be read", "Look at these before you upgrade or move.");

    private IEnumerable<Finding> All => [Audiences, Forms, Restricted, BlocksInText, Code, Controllers, Failed];

    public string ToMarkdown()
    {
        var found = All.Where(finding => finding.Total > 0).ToList();
        var output = new StringBuilder("# What it takes to move to Graph\n\n");
        output.Append(CultureInfo.InvariantCulture, $"Barebone looked at {Checked} pages, blocks and files, and at the code of the site.\n\n");
        if (found.Count == 0)
            output.Append("It found nothing that needs work. Try a page in the front end to be sure.\n");
        else
            output.Append("| | |\n|---|---:|\n");

        foreach (var finding in found)
            output.Append(CultureInfo.InvariantCulture, $"| {finding.Title} | {finding.Total} |\n");

        foreach (var finding in found)
        {
            output.Append(CultureInfo.InvariantCulture, $"\n## {finding.Title}\n\n{finding.Advice}\n\n");
            foreach (var place in finding.Places.Take(MaxPlaces))
                output.Append(CultureInfo.InvariantCulture, $"- {place}\n");

            if (finding.Places.Count > MaxPlaces)
                output.Append(CultureInfo.InvariantCulture, $"- and {finding.Places.Count - MaxPlaces} more\n");
        }

        return output.ToString();
    }

    /// <param name="Title">What it is about.</param>
    /// <param name="Advice">What it means, and what to do.</param>
    internal sealed record Finding(string Title, string Advice)
    {
        private readonly List<string> _places = [];
        private readonly HashSet<string> _known = [];
        private int? _total;

        public IReadOnlyList<string> Places => _places;

        /// <summary>How many there are. Not all of them have to be listed.</summary>
        public int Total
        {
            get => _total ?? _places.Count;
            set => _total = value;
        }

        /// <summary>Adds a place, unless it is there already.</summary>
        public void Add(string place)
        {
            if (_known.Add(place))
                _places.Add(place);
        }
    }
}
