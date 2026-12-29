using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Neoteric.Barebone.Contracts;
using Neoteric.Barebone.Conversion;
using Neoteric.Barebone.TypeScript;

/// <summary>
/// Where .NET begins when the build starts the site to write its TypeScript. The name and signature are .NET's:
/// https://github.com/dotnet/runtime/blob/main/docs/design/features/host-startup-hook.md
/// </summary>
#pragma warning disable CA1050 // It has to be outside of any namespace.
internal static class StartupHook
#pragma warning restore CA1050
{
    internal static void Initialize() => BuildStep.WaitForHost();
}

namespace Neoteric.Barebone.TypeScript
{
    /// <summary>
    /// Writes the TypeScript during a build. The site's own code sets up the services, as only that knows the options.
    /// Then this takes over, so nothing is ever started: not the CMS, its database or a web server.
    /// </summary>
    internal sealed class BuildStep(string? path, TextWriter output, string? graphPath = null) : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>
    {
        private const string PathVariable = "BAREBONE_TYPESCRIPT";
        private const string GraphPathVariable = "BAREBONE_GRAPH";

        private bool _done;

        /// <summary>Does nothing unless the build has said where to write.</summary>
        public static void WaitForHost()
        {
            var (path, graphPath) = (Read(PathVariable), Read(GraphPathVariable));
            if (path is null && graphPath is null)
                return;

            var step = new BuildStep(path, Console.Out, graphPath);
            DiagnosticListener.AllListeners.Subscribe(step);

            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                step.Fail(3, $"The site could not be set up: {Describe((Exception)e.ExceptionObject)}");
                step.Exit(1);
            };
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                if (step._done)
                    return;

                step.Fail(3, "The site stopped before it was set up. Its own log may say why.");
                Environment.ExitCode = 1;
            };
        }

        private static string? Read(string variable) => Environment.GetEnvironmentVariable(variable) is { Length: > 0 } value ? value : null;

        public void OnNext(DiagnosticListener value)
        {
            if (value.Name == "Microsoft.Extensions.Hosting")
                value.Subscribe(this);
        }

        public void OnNext(KeyValuePair<string, object?> value)
        {
            if (value is { Key: "HostBuilt", Value: IHost host })
                Exit(Run(host.Services) ? 0 : 1);
        }

        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        /// <summary>Writes the file, unless something is wrong with a content type.</summary>
        /// <returns>Whether all went well.</returns>
        public bool Run(IServiceProvider services)
        {
            try
            {
                if (services.GetService<BareboneOptions>() is not { } options)
                    return Fail(3, "The site does not call services.AddBarebone().");

                var scan = services.GetRequiredService<AssemblyScan>();
                var contracts = new PropsContracts(options, services.GetRequiredService<BuiltInConverters>(), scan, services, new Warnings(this), building: true);

                // All of them, so that everything there is to fix is listed at once.
                var succeeded = true;
                foreach (var type in scan.ContentTypes)
                {
                    try
                    {
                        contracts.Get(type);
                    }
                    catch (Exception exception)
                    {
                        succeeded = Fail(1, Describe(exception, type));
                    }
                }

                if (succeeded)
                    contracts.WarnAboutSharedComponents(scan.ContentTypes);

                if (succeeded && path is not null)
                    Write(new TypeScriptGenerator(options, contracts, scan), path);

                if (succeeded && graphPath is not null)
                {
                    var graph = new GraphMap(contracts, contracts.WithoutConverters(services.GetRequiredService<BuiltInConverters>(), scan), scan);
                    Write(new TypeScriptGenerator(options, contracts, scan, graph), graphPath);
                }

                return succeeded;
            }
            catch (Exception exception)
            {
                return Fail(2, $"The TypeScript could not be written: {Describe(exception)}");
            }
        }

        private void Write(TypeScriptGenerator generator, string file)
        {
            if (generator.WriteFileAsync(file, CancellationToken.None).GetAwaiter().GetResult())
                output.WriteLine($"Wrote TypeScript definitions to {file}");
        }

        private void Exit(int code)
        {
            _done = true;
            output.Flush();
            Environment.Exit(code);
        }

        private bool Fail(int code, string message)
        {
            Report("error", code, message);
            return false;
        }

        // The format MSBuild and editors recognize.
        private void Report(string severity, int code, string message) =>
            output.WriteLine($"Neoteric.Barebone : {severity} BAREBONE{code}: {message.ReplaceLineEndings(" ")}");

        private static string Describe(Exception exception, Type? about = null)
        {
            // Ours say what they are about.
            var cause = exception.GetBaseException();
            return cause is InvalidOperationException or NotSupportedException
                ? cause.Message
                : $"{(about is null ? "" : $"{about}: ")}{cause.GetType().Name}: {cause.Message}";
        }

        /// <summary>Turns what would be warnings in the site's log into warnings in the build.</summary>
        private sealed class Warnings(BuildStep step) : ILogger<PropsContracts>
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (IsEnabled(logLevel))
                    step.Report("warning", 4, formatter(state, exception));
            }
        }
    }
}
