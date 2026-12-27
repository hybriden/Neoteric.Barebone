# Neoteric.Barebone

Turns Optimizely CMS 12 and 13 content into props for your components: UTF-8 JSON, and TypeScript definitions that match
it. Works with any component framework. The front-end examples below happen to use React.

Each content type is compiled once into a *contract*, a flat list of members that know how to write themselves. The JSON
and the TypeScript both come from that contract, so they cannot disagree.

Runs on .NET 10 and 11. The first part of the version says which CMS it is for:

| Package | CMS |
|---|---|
| 12.x | 12.22.4 or later |
| 13.x | 13.0.2 or later |

They are built from the same code and have the same API, so moving a site to CMS 13 only means changing the version.

## Getting started

```csharp
builder.Services.AddBarebone(options =>
{
    // Only needed for content types outside the web project.
    options.Assemblies.Add(typeof(ArticlePage).Assembly);

    if (builder.Environment.IsDevelopment())
        options.TypeScriptPath = "ClientApp/src/content.ts";
});
```

One controller is enough for every page type:

```csharp
[TemplateDescriptor(Inherited = true)]
public class DefaultPageController(IViewFactory views) : PageController<PageData>
{
    public async Task<IActionResult> Index(PageData currentPage) =>
        View("~/Views/Component.cshtml", await views.CreateAsync(currentPage, cancellationToken: HttpContext.RequestAborted));
}
```

```html
@model Neoteric.Barebone.ComponentView
@addTagHelper *, Neoteric.Barebone

<component-view view="Model" tag="main" />
```

And in the browser:

```tsx
for (const element of document.querySelectorAll<HTMLElement>('[data-view]')) {
    const Component = components[element.dataset.view!];
    const props = JSON.parse(element.nextElementSibling!.textContent!);

    if ('viewServer' in element.dataset) hydrateRoot(element, <Component {...props} />);
    else createRoot(element).render(<Component {...props} />);
}
```

Content areas are discriminated unions, so `switch (item.componentName)` narrows `item.content`:

```tsx
import type { ArticlePage, PageProps } from './content';

export function ArticlePage({ heading, mainArea, context }: PageProps<ArticlePage>) { /* ... */ }
```

## What is written

Every public property of the content type, including computed ones, in camel case. Leave one out with `[JsonIgnore]` or the
CMS's `[Ignore]`, and rename one with `[JsonPropertyName]`.

| .NET | JSON |
|---|---|
| Strings, numbers, booleans, dates, GUIDs, enums | The obvious thing. Enums are written by name, or as numbers with `options.EnumsAsNumbers` |
| `ContentReference`, `Url` | A URL, or `null` if the visitor may not see the target or it has no page of its own (no template, so a 404) |
| `LinkItem` | `{ href, text, title, target }`, or `null` likewise |
| `XhtmlString` | HTML. Links to hidden content are removed, and blocks become `<component-island>` |
| `ContentArea` | `[{ componentName, content, displayOption?, contentUrl? }]` |
| Blocks | Their own props |
| `CategoryList` | The display names |
| Lists, dictionaries, your own classes | Recursively, by the same rules. A list of key-value pairs stays a list |

A missing list is `[]`, never `null`. Links to hidden content are absent from lists.

With `options.OmitNulls`, props without a value are left out rather than `null`, and optional in TypeScript. The default
values of a component then apply to them. Check for them with `!value`, not `value === null`.

Pages also get `contentLink`, `parentLink`, `startPublish`, `changed` and `locale`; media gets `url`. In edit mode there is
`ope`, the names of the CMS properties, for `data-epi-edit`.

If a property fails, it is logged and left empty. The rest of the page is unaffected. The same goes for items in a content
area. Shared blocks that contain each other are cut off where they repeat.

## Extending

Extensions, teasers and the page context are found in `options.Assemblies` and registered for you, as scoped services.
Converters are singletons, so they can only depend on singletons. TypeScript follows from the type arguments.

**Add a prop** to a type and everything derived from it:

```csharp
public class ArticleExtras(IAuthorService authors) : PropsExtension<ArticlePage, Author>
{
    public override string Name => "author"; // Defaults to customContent.
    public override Author? GetValue(ArticlePage content, PropsScope scope) => authors.Find(content.AuthorId);
}
```

**Replace a page** in content areas. Without a teaser, the page's own props are written, minus its content areas:

```csharp
public class ArticleTeaser : PageTeaser<ArticlePage, Teaser>
{
    public override Teaser Create(ArticlePage page, PropsScope scope) => new(page.Heading, scope.UrlTo(page.Image));
}
```

**Share data** between pages, as `context`. This is the one place that is asynchronous:

```csharp
public class SiteContextSource(ISettings settings) : PageContext<SiteContext>
{
    public override async ValueTask<SiteContext?> CreateAsync(PageData page, CancellationToken cancellationToken) =>
        new(await settings.GetMenuAsync(cancellationToken));
}
```

**Convert a type differently**, for one property or everywhere:

```csharp
public class ImageMapper(IContentLoader loader) : PropsMapper<ContentReference, Image>
{
    public override Image? Map(ContentReference value, PropsScope scope) =>
        scope.UrlTo(value) is { } src ? new Image(src, loader.Get<ImageFile>(value).AltText) : null;
}

[PropsConverter(typeof(ImageMapper))]       // One property
public virtual ContentReference? Image { get; set; }

options.AddConverter<MoneyMapper>();        // Everywhere
```

Derive from `PropsConverter<T>` to write the JSON yourself. On a class of your own, `[PropsConverter]` applies wherever it is
used, and a generic class can name an open generic converter.

**Pass a model** from a controller, such as search results. It becomes `customContent`:

```csharp
await views.CreateAsync(currentPage, model: results);
options.AddTypeScriptModel<SearchResults>(); // PageProps<SearchPage, SearchResults>
```

`options.AddTypeScriptModels(types)` takes many at once.

**Render something that is not content**, such as a header, from any model:

```csharp
ComponentView header = views.Create("Header", new HeaderModel(menu));
```

**In tests**, stand in for `IViewFactory` and return `new ComponentView("Article", new Props("{}"u8.ToArray()), [])`.

**Component names** come from `options.ComponentName` and `options.TeaserName`. **Link visibility** is decided by
`IContentVisibility`; register your own before calling `AddBarebone` to replace it.

**Localized texts** are an extension like any other. With the CMS's own `LocalizationService`, for the texts under
`/article` in your language files:

```csharp
public class ArticleTexts(LocalizationService localization) : PropsExtension<ArticlePage, IDictionary<string, string>>
{
    public override string Name => "resources";
    public override IDictionary<string, string> GetValue(ArticlePage content, PropsScope scope) =>
        localization.GetAllStringsByCulture("/article", scope.Language)
            .ToDictionary(text => text.Key.Split('/')[^1], text => text.Value);
}
```

## Server-side rendering

Add [Neoteric.Barebone.Node](src/Neoteric.Barebone.Node/README.md):

```csharp
builder.Services.AddBareboneNode(options => options.Entry = "ClientApp/dist/entry-server.js");
```

Or register an `IServerRenderer` of your own. If it fails, or takes longer than `options.ServerRenderTimeout`, the browser
renders instead.

## Style sheets

If your bundler gives each component its own style sheet, the page must link the ones it uses. Otherwise it is drawn without
them first, and the layout jumps. `view.Component` and `view.NestedComponents` list the components. A second tag helper on
the same element collects them, and the layout, which runs after the page, looks them up in the bundler's manifest:

```csharp
public class UsedComponents : HashSet<string>; // builder.Services.AddScoped<UsedComponents>();

[HtmlTargetElement("component-view", Attributes = "view")]
public class UsedComponentsTagHelper(UsedComponents used) : TagHelper
{
    public required ComponentView View { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        used.Add(View.Component);
        used.UnionWith(View.NestedComponents);
    }
}
```

## Blocks in rich text

They are written as `<component-island data-component="HeroBlock" data-props="{...}">`, for the front end to replace with real
components. That way the page is rendered on the server once, not once per block, and the blocks hydrate. With
html-react-parser:

```tsx
parse(html, {
    replace: node => {
        if (!(node instanceof Element) || node.name !== 'component-island') return;
        const Component = components[node.attribs['data-component']];
        return <Component {...JSON.parse(node.attribs['data-props'])} />;
    }
});
```

## Visual Builder (CMS 13)

An experience gets a `composition` prop: its sections, rows, columns and components as a tree. So does a shared section when it
is shown by itself. Parts the visitor may not see are left out.

```tsx
function Composition({ node }: { node: CompositionNode }) {
    const children = node.nodes.map(child => <Composition key={child.key} node={child} />);
    const Component = node.item && components[node.item.componentName];

    return (
        <div className={node.nodeType} data-epi-block-id={node.key}>
            {Component ? <Component {...node.item!.content}>{children}</Component> : children}
        </div>
    );
}
```

The styles an editor has picked are in `displayTemplateKey` and `displaySettings`.

## Safety

Props escape `<`, so they are safe inside a `<script>` element. They are not encoded for attributes: let Razor do that.

## Building

`build.ps1` tests and packs for both CMS versions. For just one, pass `-p:CmsVersion=12` or `13` to `dotnet`; 13 is the default.
What differs between them is in the `Cms12` and `Cms13` folders.
