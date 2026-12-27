using Microsoft.Extensions.Logging;

namespace Neoteric.Barebone.Node;

internal static partial class Log
{
    [LoggerMessage(LogLevel.Information, "Node: {Line}")]
    public static partial void NodeOutput(ILogger logger, string line);

    [LoggerMessage(LogLevel.Error, "Node could not start with {Entry}; components are left to the browser. Trying again in {Delay}")]
    public static partial void StartFailed(ILogger logger, Exception exception, string entry, TimeSpan delay);

    [LoggerMessage(LogLevel.Error, "Node died while rendering {Component}; starting a new process")]
    public static partial void ProcessLost(ILogger logger, Exception exception, string component);

    [LoggerMessage(LogLevel.Warning, "{Component} is left to the browser, since {Limit} renders are already waiting")]
    public static partial void QueueFull(ILogger logger, string component, int limit);
}
