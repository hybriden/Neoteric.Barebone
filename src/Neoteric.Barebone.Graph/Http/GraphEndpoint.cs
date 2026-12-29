using System.Buffers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Neoteric.Barebone.Graph.Execution;
using Neoteric.Barebone.Graph.Index;
using Neoteric.Barebone.Graph.Language;
using Neoteric.Barebone.Graph.Search;

namespace Neoteric.Barebone.Graph.Http;

/// <summary>Answers at the addresses the Graph service has.</summary>
internal sealed partial class GraphEndpoint(GraphIndex index, Authentication authentication, ManagementApi management, BareboneGraphOptions options, ILogger<GraphEndpoint> logger)
{
    private const string QueryPath = "/content/v2";

    /// <summary>The page that the menu of the CMS opens. It holds nothing secret: the key comes with the address.</summary>
    private const string ExplorerPath = "/app/graphiql";
    private const string AnswerType = "application/json; charset=utf-8";

    /// <summary>Null when the address is none of ours, or when the site uses the Graph service.</summary>
    public Task? Handle(HttpContext context)
    {
        if (options.UsesService)
        {
            return null;
        }
        var path = context.Request.Path;
        if (path.Equals(QueryPath, StringComparison.OrdinalIgnoreCase) || path.Equals(QueryPath + "/", StringComparison.OrdinalIgnoreCase))
        {
            return Query(context);
        }
        if (path.Equals(ExplorerPath, StringComparison.OrdinalIgnoreCase) && HttpMethods.IsGet(context.Request.Method))
        {
            return Explorer(context.Response);
        }
        return ManagementApi.IsKnown(path) && (ManagementApi.IsOnlyOurs(path) || authentication.HasAppKey(context.Request)) ? Manage(context, path) : null;
    }

    private async Task Query(HttpContext context)
    {
        var (request, response) = (context.Request, context.Response);
        if (options.AllowAnyOrigin && request.Headers.Origin.Count > 0)
        {
            response.Headers.AccessControlAllowOrigin = "*";
            if (HttpMethods.IsOptions(request.Method))
            {
                response.Headers.AccessControlAllowMethods = "GET, POST, OPTIONS";
                response.Headers.AccessControlAllowHeaders = request.Headers.AccessControlRequestHeaders.Count > 0 ? request.Headers.AccessControlRequestHeaders : "*";
                response.Headers.AccessControlMaxAge = "86400";
            }
        }
        if (HttpMethods.IsOptions(request.Method))
        {
            response.StatusCode = StatusCodes.Status204NoContent;
            return;
        }
        if (!HttpMethods.IsPost(request.Method) && !HttpMethods.IsGet(request.Method))
        {
            response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            response.Headers.Allow = "GET, POST, OPTIONS";
            return;
        }

        if (await Body(context).ConfigureAwait(false) is not { } body)
        {
            response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return;
        }
        if (authentication.Read(request, body) is not { } reader)
        {
            await Fail(response, StatusCodes.Status401Unauthorized, [new GraphError("Unauthorized. Send the single key, or the app key and secret, that this site has in its settings.", GraphError.Unauthenticated, [])]).ConfigureAwait(false);
            return;
        }

        try
        {
            var question = Question.Read(request, body);
            var steps = IsTheSite(reader) ? SlotMutations.Read(question) : null;
            if (steps?.Any(step => step.Name == SlotMutations.Start) == true)
            {
                index.Rebuild();
            }
            var answer = steps is not null ? SlotMutations.Done(steps) : await Answer(question, reader, request.Query["cache"] != "false", context.RequestAborted).ConfigureAwait(false);
            response.ContentType = AnswerType;
            response.Headers.CacheControl = "no-store";
            response.ContentLength = answer.Length;
            await response.Body.WriteAsync(answer, context.RequestAborted).ConfigureAwait(false);
        }
        catch (GraphQueryException problem)
        {
            LogRefused(problem.Errors[0].Message);
            await Fail(response, StatusCodes.Status400BadRequest, problem.Errors).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // Nobody is waiting for the answer any more.
        }
        catch (Exception problem)
        {
            LogFailed(problem);
            await Fail(response, StatusCodes.Status500InternalServerError, [new GraphError("Something went wrong on the server. Its log says what.", "INTERNAL_SERVER_ERROR", [])]).ConfigureAwait(false);
        }
    }

    public async ValueTask<ReadOnlyMemory<byte>> Answer(Question question, Reader reader, bool mayRemember, CancellationToken cancelled)
    {
        var snapshot = await index.Current(cancelled).ConfigureAwait(false);
        // What the public sees is the same for everyone.
        var remember = mayRemember && ReferenceEquals(reader, Reader.Public) && !question.DependsOnTime;
        var key = remember ? question.ToString() : "";
        if (remember && snapshot.Answers.Get(key) is { } known)
        {
            return known;
        }
        var output = new ArrayBufferWriter<byte>(4096);
        // Before it runs, or something that expires while it does would stay in the answer.
        var until = remember ? snapshot.NextExpiry() : default;
        Executor.Run(snapshot, reader, question.Query, question.OperationName, question.Variables, output, cancelled);
        if (remember)
        {
            snapshot.Answers.Add(key, output.WrittenSpan.ToArray(), until);
        }
        return output.WrittenMemory;
    }

    private static async Task Explorer(HttpResponse response)
    {
        response.ContentType = "text/html; charset=utf-8";
        var page = typeof(GraphEndpoint).Assembly.GetManifestResourceStream("Neoteric.Barebone.Graph.Http.Explorer.html")!;
        await using (page.ConfigureAwait(false))
        {
            await page.CopyToAsync(response.Body, response.HttpContext.RequestAborted).ConfigureAwait(false);
        }
    }

    private async Task Manage(HttpContext context, PathString path)
    {
        // These requests can be large, so find out who is asking first, unless the body is part of the signature.
        byte[] body = [];
        if (authentication.HasAppKey(context.Request) || (authentication.Read(context.Request, body) is { } caller && IsTheSite(caller)))
        {
            if (await Body(context, unlimited: true).ConfigureAwait(false) is not { } sent)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                return;
            }
            body = sent;
        }
        if (authentication.Read(context.Request, body) is not { } reader || !IsTheSite(reader))
        {
            await Fail(context.Response, StatusCodes.Status401Unauthorized, [new GraphError("Unauthorized. This needs the app key and secret.", GraphError.Unauthenticated, [])]).ConfigureAwait(false);
            return;
        }
        await management.Handle(context, path, body).ConfigureAwait(false);
    }

    /// <summary>Only the app key and secret give the right to change anything, and never the token of a preview.</summary>
    private static bool IsTheSite(Reader reader) => reader is { SeesDrafts: true, SeesExpired: false, Roles: null };

    private static async Task Fail(HttpResponse response, int status, IReadOnlyList<GraphError> errors)
    {
        if (response.HasStarted)
        {
            return;
        }
        var output = new ArrayBufferWriter<byte>();
        Executor.WriteErrors(errors, output);
        response.StatusCode = status;
        response.ContentType = AnswerType;
        response.Headers.CacheControl = "no-store";
        await response.Body.WriteAsync(output.WrittenMemory).ConfigureAwait(false);
    }

    /// <summary>The body, or null when it is too large.</summary>
    private async Task<byte[]?> Body(HttpContext context, bool unlimited = false)
    {
        // The Optimizely packages send all content of the site here. It is not needed, but they expect to get rid of it.
        var limit = unlimited ? 64 * 1024 * 1024 : options.MaxRequestSize;
        if (context.Request.ContentLength > limit)
        {
            return null;
        }
        var body = new MemoryStream((int)Math.Min(context.Request.ContentLength ?? 0, options.MaxRequestSize));
        var buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
        try
        {
            int read;
            while ((read = await context.Request.Body.ReadAsync(buffer, context.RequestAborted).ConfigureAwait(false)) > 0)
            {
                if (body.Length + read > limit)
                {
                    return null;
                }
                body.Write(buffer, 0, read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
        return body.ToArray();
    }

    [LoggerMessage(LogLevel.Debug, "A Graph query was refused: {Reason}")]
    private partial void LogRefused(string reason);

    [LoggerMessage(LogLevel.Error, "A Graph query failed.")]
    private partial void LogFailed(Exception problem);
}
