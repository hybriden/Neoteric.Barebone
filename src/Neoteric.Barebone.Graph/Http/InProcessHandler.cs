using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;

namespace Neoteric.Barebone.Graph.Http;

/// <summary>
/// Gives the Optimizely packages on this site their answers directly, instead of letting the site call itself.
/// They already ask while the site starts, when it does not listen yet, and would otherwise wait for an answer that cannot come.
/// </summary>
internal sealed class InProcessHandler(GraphEndpoint endpoint, IServiceScopeFactory scopes, Uri gateway, HttpMessageHandler network) : DelegatingHandler(network)
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri is not { } address || !gateway.IsBaseOf(address))
        {
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }

        var scope = scopes.CreateAsyncScope();
        await using var _ = scope.ConfigureAwait(false);
        var answer = new MemoryStream();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider, RequestAborted = cancellationToken };
        context.Request.Method = request.Method.Method;
        context.Request.Scheme = address.Scheme;
        context.Request.Host = HostString.FromUriComponent(address);
        context.Request.Path = PathString.FromUriComponent(address);
        context.Request.QueryString = QueryString.FromUriComponent(address);
        context.Features.GetRequiredFeature<IHttpRequestFeature>().RawTarget = address.PathAndQuery;
        foreach (var (name, values) in request.Headers.NonValidated.Concat(request.Content?.Headers.NonValidated ?? default))
        {
            context.Request.Headers[name] = values.ToArray();
        }
        context.Request.Body = request.Content is null ? Stream.Null : await request.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        context.Response.Body = answer;

        if (endpoint.Handle(context) is not { } handling)
        {
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        await handling.ConfigureAwait(false);

        answer.Position = 0;
        var response = new HttpResponseMessage((HttpStatusCode)context.Response.StatusCode) { RequestMessage = request, Content = new StreamContent(answer) };
        foreach (var (name, values) in context.Response.Headers)
        {
            if (!response.Headers.TryAddWithoutValidation(name, (IEnumerable<string?>)values))
            {
                response.Content.Headers.TryAddWithoutValidation(name, (IEnumerable<string?>)values);
            }
        }
        return response;
    }
}

/// <summary>Puts the handler in the HTTP clients that Optimizely has for Graph. They all have it in their name, and requests to other addresses go the usual way.</summary>
internal sealed class InProcessFilter(IServiceProvider services, BareboneGraphOptions options) : IHttpMessageHandlerBuilderFilter
{
    public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => builder =>
    {
        next(builder);
        if (options is { AnswerInProcess: true, IsOwnGateway: true } && builder.Name?.Contains("Graph", StringComparison.Ordinal) == true)
        {
            var gateway = options.GatewayAddress!.TrimEnd('/') + "/";
            builder.PrimaryHandler = new InProcessHandler(services.GetRequiredService<GraphEndpoint>(), services.GetRequiredService<IServiceScopeFactory>(), new Uri(gateway), builder.PrimaryHandler);
        }
    };
}
