using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Neoteric.Barebone.Contracts;
using Neoteric.Barebone.TypeScript;

namespace Neoteric.Barebone;

/// <summary>
/// Builds every contract once the application is up, so that mistakes surface in the log rather than on a page, and the
/// first visitor does not wait for it. Then writes the TypeScript definitions, if asked to.
/// </summary>
internal sealed class BareboneStartup(
    IHostApplicationLifetime lifetime,
    BareboneOptions options,
    AssemblyScan scan,
    IServiceProvider services,
    ILogger<BareboneStartup> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The CMS initializes while the host starts, and extensions may depend on it.
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var onStarted = lifetime.ApplicationStarted.Register(started.SetResult).ConfigureAwait(false);
        await using var onStopping = stoppingToken.Register(() => started.TrySetCanceled(stoppingToken)).ConfigureAwait(false);
        await started.Task.ConfigureAwait(false);

        try
        {
            var contracts = (PropsContracts)services.GetService(typeof(PropsContracts))!;
            foreach (var type in scan.ContentTypes)
                contracts.Get(type);

            contracts.WarnAboutSharedComponents(scan.ContentTypes);

            if (options.TypeScriptPath is { } path
                && await new TypeScriptGenerator(options, contracts, scan).WriteFileAsync(path, stoppingToken).ConfigureAwait(false))
            {
                Log.TypeScriptWritten(logger, path);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Log.StartupFailed(logger, exception);
        }
    }
}
