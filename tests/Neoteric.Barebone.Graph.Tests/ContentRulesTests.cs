using System.Linq.Expressions;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.Security;
using Microsoft.Extensions.DependencyInjection;
using Neoteric.Barebone.Graph.Cms;
using Neoteric.Barebone.Graph.Schema;
using NSubstitute;

namespace Neoteric.Barebone.Graph.Tests;

public sealed class ContentRulesTests
{
    public class BasePage : PageData;

    public class ArticlePage : BasePage;

    public sealed class Author
    {
        public string Name { get; set; } = "";
        public int Age { get; set; }
    }

    /// <summary>Has the shape of the one in Optimizely's package.</summary>
    public sealed class Conventions
    {
        public HashSet<Type> ExcludedContentTypes { get; } = [];
        public Dictionary<Type, List<Definition>> ComputedFields { get; } = [];
    }

    public sealed record Definition(Expression Body, IndexingType IndexingType);

    public sealed class OtherConventions;

    [Fact]
    public void A_type_is_left_out_with_those_that_inherit_from_it()
    {
        var rules = Rules(new BareboneGraphOptions().Exclude<BasePage>());
        Assert.True(rules.Excludes(TypeOf<ArticlePage>()));
        Assert.False(rules.Excludes(TypeOf<PageData>()));
    }

    [Fact]
    public void Fields_can_be_objects_and_lists()
    {
        var fields = Rules(new BareboneGraphOptions().AddField<ArticlePage, Author>("Author", _ => new Author()).AddField<ArticlePage, List<DateTime>>("Dates", _ => [])).FieldsOf(TypeOf<ArticlePage>());
        Assert.Equal([new PropertyModel("Author", "Author"), new PropertyModel("Dates", "DateTime", true)], fields.Select(field => field.Model));
        Assert.Equal(["Name", "Age"], fields[0].Object!.Model.Properties.Select(property => property.Name));
    }

    [Fact]
    public void Says_so_when_a_field_cannot_be_in_graph() =>
        Assert.Throws<ArgumentException>(() => new BareboneGraphOptions().AddField<ArticlePage, ArticlePage>("Self", page => page));

    [Fact]
    public void The_field_of_the_most_specific_type_counts()
    {
        var options = new BareboneGraphOptions().AddField<ArticlePage, string>("Kind", _ => "article").AddField<BasePage, string>("Kind", _ => "base");
        Assert.Equal("article", Assert.Single(Rules(options).FieldsOf(TypeOf<ArticlePage>())).Value(new ArticlePage()));
        Assert.Equal("base", Assert.Single(Rules(options).FieldsOf(TypeOf<BasePage>())).Value(new BasePage()));
    }

    [Fact]
    public void Uses_the_conventions_given_to_the_package_of_optimizely()
    {
        var services = new ServiceCollection().AddOptions().AddSingleton(new Author { Name = "Ada" }).Configure<Conventions>(conventions =>
        {
            conventions.ExcludedContentTypes.Add(typeof(PageData));
            conventions.ComputedFields[typeof(ArticlePage)] = [Method(page => page.Size()), Method(page => page.WrittenBy(null!, CancellationToken.None))];
        }).BuildServiceProvider();
        var rules = new ContentRules(new BareboneGraphOptions(), services, typeof(Conventions));

        Assert.True(rules.Excludes(TypeOf<BasePage>()));
        Assert.Equal([7, "Ada"], rules.FieldsOf(TypeOf<ArticlePage>()).Select(field => field.Value(new ArticlePage())));
        Assert.Equal(["Int", "String"], rules.FieldsOf(TypeOf<ArticlePage>()).Select(field => field.Model.Type));

        static Definition Method(Expression<Func<ArticlePage, object>> method) => new(method.Body, IndexingType.Queryable);
    }

    [Fact]
    public void Says_so_when_the_conventions_have_changed() =>
        Assert.Contains("newer Neoteric.Barebone.Graph", Assert.Throws<InvalidOperationException>(() => new ContentRules(new BareboneGraphOptions(), new ServiceCollection().AddOptions().BuildServiceProvider(), typeof(OtherConventions))).Message, StringComparison.Ordinal);

    [Theory]
    [InlineData("SearchIndexer", AccessLevel.Read, false)]
    [InlineData("SearchIndexer", AccessLevel.NoAccess, true)]
    [InlineData("Everyone", AccessLevel.Read, true)]
    public void An_item_is_hidden_when_the_indexer_may_not_read_it(string role, AccessLevel access, bool isHidden)
    {
        var rights = Substitute.For<IContentSecurityDescriptor>();
        rights.Entries.Returns([new AccessControlEntry(role, access)]);
        var content = Substitute.For<IContent, IContentSecurable>();
        ((IContentSecurable)content).GetContentSecurityDescriptor().Returns(rights);
        Assert.Equal(isHidden, ContentRules.IsHiddenFromIndexers(content));
    }

    private static ContentRules Rules(BareboneGraphOptions options) => new(options, new ServiceCollection().BuildServiceProvider(), null);

    private static ContentType TypeOf<T>() => new() { Name = typeof(T).Name, ModelType = typeof(T) };
}

public static class ArticleFields
{
    public static int Size(this ContentRulesTests.ArticlePage page) => page is null ? 0 : 7;

    public static async Task<string> WrittenBy(this ContentRulesTests.ArticlePage page, IServiceProvider services, CancellationToken cancelled)
    {
        ArgumentNullException.ThrowIfNull(page);
        await Task.Delay(1, cancelled).ConfigureAwait(false);
        return services.GetRequiredService<ContentRulesTests.Author>().Name;
    }
}
