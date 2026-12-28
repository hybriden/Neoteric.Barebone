namespace Alloy.Mvc._1.Business;

public static class PageLinks
{
    /// <summary>Where a link to the page opens. An editor can choose that for a page that is a shortcut.</summary>
    public static string LinkTarget(this PageData page) =>
        page.LinkType is PageShortcutType.Shortcut or PageShortcutType.External or PageShortcutType.FetchData
        && !string.IsNullOrEmpty(page.TargetFrameName)
            ? page.TargetFrameName
            : null;
}
