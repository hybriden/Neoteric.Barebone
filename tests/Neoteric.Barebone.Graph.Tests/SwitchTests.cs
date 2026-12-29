using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Neoteric.Barebone.Graph.Http;
using NSubstitute;

namespace Neoteric.Barebone.Graph.Tests;

/// <summary>The gateway address decides which Graph the site uses. With the service in use, nothing may come between.</summary>
public sealed class SwitchTests
{
    [Theory]
    [InlineData("https://cg.optimizely.com", false)]
    [InlineData("https://CG.Optimizely.com/", false)]
    [InlineData("https://www.my-site.com", true)]
    [InlineData("https://localhost:5000", true)]
    [InlineData("https://optimizely.com.my-site.com", true)]
    [InlineData("https://notoptimizely.com", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Knows_when_the_site_is_its_own_graph(string? gateway, bool isOwn)
    {
        var options = new BareboneGraphOptions { GatewayAddress = gateway };
        Assert.Equal(isOwn, options.IsOwnGateway);
        Assert.Equal(!isOwn && !string.IsNullOrEmpty(gateway), options.UsesService);
    }

    [Theory]
    [InlineData("/content/v2")]
    [InlineData("/api/webhooks")]
    [InlineData("/app/graphiql")]
    public void Leaves_every_address_to_the_site_when_the_service_is_in_use(string path)
    {
        var context = new DefaultHttpContext();
        (context.Request.Method, context.Request.Path) = ("GET", path);
        Assert.Null(new GraphEndpoint(null!, null!, null!, new BareboneGraphOptions { GatewayAddress = "https://cg.optimizely.com" }, NullLogger<GraphEndpoint>.Instance).Handle(context));
    }

    /// <summary>A site can have pages and an API of its own at such addresses.</summary>
    [Theory]
    [InlineData("/account/profile", null)]
    [InlineData("/journal/2026", null)]
    [InlineData("/extract", "Bearer something")]
    [InlineData("/api/webhooks", "Basic dGhlLWFwcDp3cm9uZw==")]
    [InlineData("/api/account", "epi-single the-public-key")]
    public void Leaves_ordinary_addresses_to_the_site(string path, string? header)
    {
        var context = new DefaultHttpContext();
        (context.Request.Method, context.Request.Path, context.Request.Headers.Authorization) = ("GET", path, header);
        var options = new BareboneGraphOptions { AppKey = "the-app", Secret = "c2VjcmV0", SingleKey = "the-public-key" };
        Assert.Null(new GraphEndpoint(null!, new Authentication(options), null!, options, NullLogger<GraphEndpoint>.Instance).Handle(context));
    }

    [Theory]
    [InlineData("https://cg.optimizely.com", "Optimizely.Graph.Core.Client")]
    [InlineData("https://www.my-site.com", "SomethingElse")]
    public void Leaves_other_calls_alone(string gateway, string client)
    {
        using var network = new HttpClientHandler();
        var builder = Substitute.For<HttpMessageHandlerBuilder>();
        builder.Name.Returns(client);
        builder.PrimaryHandler = network;
        new InProcessFilter(new ServiceCollection().BuildServiceProvider(), new BareboneGraphOptions { GatewayAddress = gateway }).Configure(_ => { })(builder);
        Assert.Same(network, builder.PrimaryHandler);
    }
}
