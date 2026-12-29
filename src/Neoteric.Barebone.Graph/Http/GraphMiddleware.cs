using Microsoft.AspNetCore.Http;

namespace Neoteric.Barebone.Graph.Http;

/// <summary>Lets everything that is not for Graph go on to the site.</summary>
internal sealed class GraphMiddleware(RequestDelegate next, GraphEndpoint endpoint)
{
    public Task InvokeAsync(HttpContext context) => endpoint.Handle(context) ?? next(context);
}
