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
