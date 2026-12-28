using EPiServer.DataAbstraction;
using EPiServer.Web;
using Microsoft.Extensions.DependencyInjection;
using Neoteric.Barebone.TypeScript;
using NSubstitute;

namespace Neoteric.Barebone.Tests;

public sealed class BuildStepTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.ts");
    private readonly StringWriter _output = new();

    [Fact]
    public void Writes_the_types_and_says_so_once()
    {
        var services = new Site().Services;

        Assert.True(new BuildStep(_path, _output).Run(services));
        Assert.Contains("export interface ArticlePage {", File.ReadAllText(_path), StringComparison.Ordinal);
        Assert.Contains($"Wrote TypeScript definitions to {_path}", _output.ToString(), StringComparison.Ordinal);

        _output.GetStringBuilder().Clear();
        Assert.True(new BuildStep(_path, _output).Run(services));
        Assert.DoesNotContain("Wrote", _output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Lists_every_content_type_with_a_mistake_and_leaves_the_file_alone()
    {
        var site = new Site(options => options.ComponentName = type => type == typeof(ArticlePage) || type == typeof(HeroBlock)
            ? throw new InvalidOperationException($"No name\nfor {type.Name}")
            : type.Name);

        Assert.False(new BuildStep(_path, _output).Run(site.Services));
        Assert.Contains("Neoteric.Barebone : error BAREBONE1: No name for ArticlePage", _output.ToString(), StringComparison.Ordinal);
        Assert.Contains("Neoteric.Barebone : error BAREBONE1: No name for HeroBlock", _output.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(_path));
    }

    [Fact]
    public void Does_not_need_the_services_of_the_site_itself()
    {
        using var services = new ServiceCollection() // Without RequestState, which ArticleStats takes
            .AddSingleton(Substitute.For<IContentAreaLoader>())
            .AddSingleton(Substitute.For<CategoryRepository>())
            .AddLogging()
            .AddBarebone(options =>
            {
                options.Assemblies.Clear();
                options.Assemblies.Add(typeof(Site).Assembly);
            })
            .BuildServiceProvider();

        var succeeded = new BuildStep(_path, _output).Run(services);

        Assert.True(succeeded, _output.ToString());
        var typeScript = File.ReadAllText(_path);
        Assert.True(new BuildStep(_path, _output).Run(new Site().Services));
        Assert.Equal(typeScript, File.ReadAllText(_path));
    }

    [Fact]
    public void Says_when_Barebone_is_not_registered()
    {
        Assert.False(new BuildStep(_path, _output).Run(new NoServices()));
        Assert.Contains("error BAREBONE3: The site does not call services.AddBarebone().", _output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Says_which_type_an_option_fails_for()
    {
        Assert.False(new BuildStep(_path, _output).Run(new Site(options =>
        {
            var byName = options.TeaserName;
            options.ComponentName = type => type == typeof(HeroBlock) ? throw new FormatException("Oops") : type == typeof(OfferBlock) ? "" : type.Name;
            options.TeaserName = type => type == typeof(PlainPage) ? null! : byName(type);
        }).Services));

        var output = _output.ToString();
        Assert.Contains($"error BAREBONE1: {typeof(HeroBlock)}: FormatException: Oops", output, StringComparison.Ordinal);
        Assert.Contains($"error BAREBONE1: BareboneOptions.ComponentName gives no name for {typeof(OfferBlock)}.", output, StringComparison.Ordinal);
        Assert.Contains($"error BAREBONE1: BareboneOptions.TeaserName gives no name for {typeof(PlainPage)}.", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Warns_about_what_would_go_wrong_in_the_browser()
    {
        Assert.True(new BuildStep(_path, _output).Run(new Site().Services));

        var output = _output.ToString();
        Assert.Contains("warning BAREBONE4: Record has a prop named 'key'", output, StringComparison.Ordinal);
        Assert.Contains(
            "warning BAREBONE4: Neoteric.Barebone.Tests.First.SameNameBlock and Neoteric.Barebone.Tests.Second.SameNameBlock are all shown by the component 'SameNameBlock'",
            output, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        File.Delete(_path);
        _output.Dispose();
    }

    private sealed class NoServices : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }
}
