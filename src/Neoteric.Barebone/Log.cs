using EPiServer.Core;
using Microsoft.Extensions.Logging;

namespace Neoteric.Barebone;

internal static partial class Log
{
    [LoggerMessage(1, LogLevel.Error, "Failed to write {Property} of {Type}; it is left empty")]
    public static partial void PropertyFailed(ILogger logger, Exception exception, string property, string type);

    [LoggerMessage(2, LogLevel.Error, "Failed to write content area item {Item}; it is left out")]
    public static partial void ItemFailed(ILogger logger, Exception exception, object? item);

    [LoggerMessage(3, LogLevel.Warning, "{Type} {Reference} contains itself; the inner one is left out")]
    public static partial void CycleBroken(ILogger logger, string type, ContentReference? reference);

    [LoggerMessage(4, LogLevel.Warning, "{Type} is nested more than {MaxDepth} levels deep; it is left out")]
    public static partial void TooDeep(ILogger logger, string type, int maxDepth);

    [LoggerMessage(5, LogLevel.Warning, "{Type}.{Property} is left out: there is no converter for {PropertyType}. Add one, or mark the property [JsonIgnore]")]
    public static partial void PropertyUnsupported(ILogger logger, string type, string property, string propertyType);

    [LoggerMessage(6, LogLevel.Error, "Failed to create the page context for {Type}; it is null in the props")]
    public static partial void ContextFailed(ILogger logger, Exception exception, string type);

    [LoggerMessage(7, LogLevel.Error, "Failed to render {Component} on the server; it is left to the browser")]
    public static partial void ServerRenderFailed(ILogger logger, Exception exception, string component);

    [LoggerMessage(8, LogLevel.Warning, "Rendering {Component} on the server took more than {Timeout}; it is left to the browser")]
    public static partial void ServerRenderTimedOut(ILogger logger, string component, TimeSpan timeout);

    [LoggerMessage(9, LogLevel.Error, "Barebone is misconfigured, or its TypeScript could not be written")]
    public static partial void StartupFailed(ILogger logger, Exception exception);

    [LoggerMessage(10, LogLevel.Information, "Wrote TypeScript definitions to {Path}")]
    public static partial void TypeScriptWritten(ILogger logger, string path);

    [LoggerMessage(11, LogLevel.Error, "Failed to write composition node {Key}; it is left out")]
    public static partial void CompositionNodeFailed(ILogger logger, Exception exception, string? key);

    [LoggerMessage(12, LogLevel.Error, "Failed to read {Path}, so pages have no scripts or styles. Build the front end with build.manifest on")]
    public static partial void ManifestUnreadable(ILogger logger, Exception exception, string path);

    [LoggerMessage(13, LogLevel.Error, "{Entry} is not in {Path}, so pages have no scripts or styles from it. Is it an input in Vite's configuration?")]
    public static partial void EntryMissing(ILogger logger, string entry, string path);

    [LoggerMessage(14, LogLevel.Error, "Failed to write {Type}; it is left out")]
    public static partial void ContentFailed(ILogger logger, Exception exception, string type);

    [LoggerMessage(15, LogLevel.Warning, "{Model} has the prop '{Prop}', which is null when it is the {Type} the model is made from: content cannot contain itself. Remove it, or mark it [JsonIgnore]")]
    public static partial void ModelContainsContent(ILogger logger, string model, string prop, string type);

    [LoggerMessage(16, LogLevel.Warning, "{Type} has a prop named 'key', which React keeps for itself, so its component never gets it. Rename the prop with [JsonPropertyName]")]
    public static partial void KeyIsLost(ILogger logger, string type);

    [LoggerMessage(17, LogLevel.Warning, "{Types} are all shown by the component '{Component}', though their props differ. Rename all but one, or give them other components with BareboneOptions.ComponentName")]
    public static partial void ComponentShared(ILogger logger, string types, string component);

    [LoggerMessage(18, LogLevel.Information, "Wrote what it takes to move to Graph to {Path}")]
    public static partial void ReadinessWritten(ILogger logger, string path);

    [LoggerMessage(19, LogLevel.Error, "Failed to check what it takes to move to Graph")]
    public static partial void ReadinessFailed(ILogger logger, Exception exception);

    [LoggerMessage(20, LogLevel.Warning, "Barebone:Readiness is set, so the site only checks what it takes to move to Graph, and then stops")]
    public static partial void ReadinessStarted(ILogger logger);

    [LoggerMessage(21, LogLevel.Warning, "Barebone:Readiness is set, but ignored in the Production environment. Remove it, or set ASPNETCORE_ENVIRONMENT to Development to run the check")]
    public static partial void ReadinessIgnored(ILogger logger);
}
