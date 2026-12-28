# Neoteric.Barebone

**Build Optimizely sites with modern components, without writing the plumbing.**

You model content in C#. You build components in TypeScript. Barebone is everything in between: it turns any page or block
into props, writes the TypeScript types to match, and renders on the server if you want it to. No view models, no mapping
code, no API to maintain.

The content type you already have:

```csharp
public class ArticlePage : PageData
{
    public virtual string? Heading { get; set; }
    public virtual ContentReference? Image { get; set; }
    public virtual ContentArea? MainArea { get; set; }
}
```

The types Barebone writes for you:

```ts
export interface ArticlePage {
    heading: string | null;
    image: string | null; // The URL
    mainArea: ContentAreaItem[];
    // ...
}
```

The component you write:

```tsx
import type * as Cms from './content';

export const ArticlePage = ({ heading, image, mainArea }: Cms.PageProps<Cms.ArticlePage>) => (
    <article>
        <h1>{heading}</h1>
        {image && <img src={image} alt="" />}
        <ContentArea items={mainArea} />
    </article>
);
```

That is all of it. Add a property in C#, start the site, and it is in your component with the right type.

## When to use it

Optimizely is good at letting editors build pages. Modern front-end tools are good at making those pages a pleasure to use.
You should not have to give up one to get the other, or spend your days on the code in between.

That code is rarely hard. There is just a lot of it: a view model for every block, a mapping for every property, a type
written twice, and a bug the day the two stop agreeing. Nobody visits a site because of it. Barebone does that part, so your
time goes into what people see and use.

**It is a good choice when**

- your Optimizely site shows its own pages, and you want to build them with components
- the same people, or people who sit close together, work on both the content types and the front end
- pages depend on who is looking: personalization, access rights, or changes that must show the moment they are published
- you have an existing site to improve, and would rather do it one component at a time than start over

**Something else suits you better when**

- the same content feeds an app, other sites or several channels
- the front end must be released on its own schedule. With Barebone it normally ships with the CMS, and separating the two is
  up to you
- you want what a framework such as Next.js does beyond components, like its routing and server components
- your Razor views do the job. A site with little interaction may never need more
- your site cannot move to .NET 10 yet

### On CMS 12

You do not have to wait for CMS 13 to work this way. Everything here except Visual Builder works on CMS 12, with the search
you already have and without Graph. Your content types, controllers and editors carry on as before.

It is also a calm way to prepare. Barebone has the same API on both versions, so when you do upgrade, you change the package
version and your components come along. So do teasers and extensions, unless they use a part of the CMS that has changed.
You get the benefit now, not after the upgrade.

The one thing to sort out first is .NET 10. [CMS 12 supports it](https://docs.optimizely.com/cms-12/docs/system-requirements-for-optimizely),
and Microsoft ended support for .NET 8 in November 2026, so it is a move worth making anyway.

### On CMS 13

Pages work the same way, and so do experiences from Visual Builder. Neither needs Graph. Search & Navigation is gone, though,
so search needs Graph or another provider. Content Manager, external content, DAM assets, content variations and AI on site
content need Graph as well. Many sites will therefore want both.

### And Optimizely Graph?

It is not one or the other. The question is who puts the page together.

**If the CMS does, use Barebone for the pages**, and Graph, if you have it, for what it is good at: search, large listings and
content from other systems. The content of a page is already in the CMS, so there is no copy to wait for and no query to write.
Personalization works as editors expect. On CMS 13, it [does not on headless sites](https://docs.optimizely.com/cms-13/docs/audiences).
Search results can be [sent to a component](#send-data-from-a-controller) like any other data, wherever they come from.

**If another application does, use Graph for all of it.** That is a good way to build when you need several channels or
independent teams. You take on a second application to run, and get the freedom that comes with it.

On CMS 12, Graph is an add-on, and its queries change with CMS 13. Unless you need it today, Optimizely's advice is to
[wait with Graph until you upgrade](https://docs.optimizely.com/cms-13/docs/faqs-for-cms-13). Your pages do not have to wait with it.

Optimizely says its focus is on a more decoupled architecture, but also that it has
[no plans to drop MVC or Razor](https://docs.optimizely.com/cms-13/docs/faqs-for-cms-13), which is what Barebone builds on. And
if you do move to a separate front end one day, components that only take props are the easiest part to bring along.

### Not sure?

Try it on one component, such as the header. It takes a few lines, the rest of the site stays as it is, and you will soon know
whether it suits you.

## Why you will like it

- **Nothing to map.** Links become URLs, content areas become typed lists, rich text becomes clean HTML. Blocks inside
  blocks inside blocks just work.
- **Types you can trust.** The JSON and the TypeScript come from the same definition, so they cannot drift apart. Rename a
  property and the compiler shows you every component that used it.
- **Fast enough to forget about.** A page with 12 blocks is converted in about 13 microseconds. [See the numbers](#performance).
- **Safe by default.** Unpublished pages, content the visitor may not read and links that would end in a 404 are left out
  before they reach the browser.
- **Hard to break.** If one property or block fails, it is logged and left out. The rest of the page is still shown.
- **Editors keep their tools.** Personalization, display options and Visual Builder are supported, and components can be
  marked for on-page editing, which CMS 13 has off by default.
- **Your front end, your choice.** The output is plain JSON and HTML, with no ties to a framework. The examples
  use React, which is also the one we have tested.
- **CMS 12 and CMS 13 with the same API.** Upgrade the CMS without rewriting how you render it.

## What you can do with it

| You want to | Barebone gives you |
|---|---|
| Build a new site with components instead of Razor views | One controller, one view, and a typed component per content type |
| Move an existing site over gradually | [Single components](#show-a-component-in-any-razor-view) inside the Razor views you have, one at a time |
| Get good SEO and a fast first view | [Server rendering](#server-side-rendering) with a few lines of setup |
| Handle traffic peaks | Fast conversion, an HTML cache, and a fallback to the browser when the server is busy |
| Stop front-end bugs caused by content model changes | [Generated types](#generated-typescript) that fail the build instead of the page |
| Get ready for CMS 13 and Visual Builder | The same code on both versions, and [compositions as a tree](#visual-builder-cms-13) |

## Performance

Content is written straight to UTF-8 JSON, by code prepared once per content type. There is no object graph to build and no
intermediate string.

| Turning content into props | Time | Memory |
|---|---|---|
| Page with 12 blocks and rich text | **13 µs** | 19 KB |
| Page with 40 blocks and 30 links in rich text | **about 45 µs** | 61 KB |

| Rendering the 12-block page to HTML in Node | Windows | Linux |
|---|---|---|
| One at a time | **0.07 ms** | **0.18 ms** |
| Under load, with four processes | **70,000 a second** | **50,000 a second** |
| From the cache | **0.0005 ms** | |

The busier it gets, the better it works: a process that is busy gets its next renders in advance, so it rarely waits for work.

**On a real site**, full pages came out at about 640 a second, rendered on the server and with nothing cached. With 500
simultaneous visitors, not one request failed. Rendering was a small part of the work: all of Node used one processor core,
and the rest of the site thirteen. When too many renders are waiting, the browser takes over.

<sub>Measured on one 24-thread PC with .NET 10 and Node 24, and Linux in Docker on the same PC. The first two
tables are medians, with the CMS's own work (database, access checks, URLs) replaced by stand-ins, so they show what Barebone
itself costs. The site figures include everything, with the load generator on the same PC. Your own numbers will differ, so
measure.</sub>

## Start a new site

With React and server rendering set up, for CMS 13 or 12 (`--cms 12`):

```
dotnet new install Neoteric.Barebone.Templates --add-source https://api.nuget.optimizely.com/v3/index.json
dotnet new barebone -n MySite
cd MySite
dotnet run
```

You get a start page, an article and a block, each a C# class and a React component with the same name. The database is created
on the first start, and changes to components show at once, also in the editor. It needs .NET 10, Node 22.12 or later and SQL Server
LocalDB. The npm packages, neoteric-barebone-react included, are installed by the first `dotnet run`.

## Add it to the site you have

**1. Install** the version for your CMS. It needs .NET 10 or 11.

| CMS | Version |
|---|---|
| 12.22.4 or later (Optimizely recommends 12.24.0 or later on .NET 10) | `12.x` |
| 13.0.2 or later | `13.x` |

```
dotnet add package Neoteric.Barebone --version 12.*
```

The packages are distributed through Optimizely's own NuGet feed, `https://api.nuget.optimizely.com/v3/index.json`. A new
version shows up there once Optimizely has approved it. Until then, `build.ps1` builds it into `artifacts`, which you can use
as a package source.

**2. Register it.** The TypeScript file is written when the site starts. On CMS 12, in `Startup.cs`:

```csharp
public class Startup(IWebHostEnvironment environment)
{
    public void ConfigureServices(IServiceCollection services)
    {
        // ... what you already have, such as services.AddCms()

        services.AddBarebone(options =>
        {
            if (environment.IsDevelopment())
                options.TypeScriptPath = "ClientApp/src/content.ts";
        });
    }
}
```

On CMS 13, the same goes in `Program.cs` if that is where you set up the site, with `builder.Services` and
`builder.Environment`. The rest of the examples write `services` for both.

If your content types are in another project than the site, add it with
`options.Assemblies.Add(typeof(ArticlePage).Assembly)`.

**3. Add one controller and one view**, for every page type you have and will ever make:

```csharp
[TemplateDescriptor(Inherited = true)]
public class DefaultPageController(IViewFactory views) : PageController<PageData>
{
    public async Task<IActionResult> Index(PageData currentPage) =>
        View("~/Views/Component.cshtml", await views.CreateAsync(currentPage));
}
```

```html
@model Neoteric.Barebone.ComponentView
@addTagHelper *, Neoteric.Barebone

<component-view view="Model" tag="main" />
```

**4. Start your components** in the browser. With React, install
[neoteric-barebone-react](https://github.com/hybriden/Neoteric.Barebone/blob/main/src/Neoteric.Barebone.React/README.md) in your
front-end folder. The NuGet package does not do this for you:

```
npm install neoteric-barebone-react react react-dom
```

It finds components by file name, loads only those a page uses, and renders content areas, rich text and Visual Builder:

```ts
// src/main.ts
import { defineComponents } from 'neoteric-barebone-react';
import { start } from 'neoteric-barebone-react/client';

start(defineComponents(import.meta.glob('./content/**/*.tsx')));
```

No front end yet? Run `dotnet new barebone` in an empty folder, copy `ClientApp` to your site, and replace the components in
`src/content` with your own.

neoteric-barebone-react is optional. This is all there is to starting components yourself, where `components` is your own list, by
content type name:

```tsx
import { createRoot, hydrateRoot } from 'react-dom/client';
import { components } from './components'; // { ArticlePage, HeroBlock, ... }

for (const element of document.querySelectorAll<HTMLElement>('[data-view]')) {
    const Component = components[element.dataset.view!];
    const props = JSON.parse(element.nextElementSibling!.textContent!);

    if ('viewServer' in element.dataset) hydrateRoot(element, <Component {...props} />);
    else createRoot(element).render(<Component {...props} />);
}
```

**5. Load the script** in the `<head>` of your layout. With [Vite](https://vite.dev), `<component-assets>` finds the built files,
their style sheets and what they import:

```html
@addTagHelper *, Neoteric.Barebone

<component-assets entry="src/main.ts" />
```

It reads the manifest Vite writes when `build.manifest` is on, and notices a new build without a restart. Components with files of their
own are included when the page uses them, so nothing arrives late. Set `base` to `/dist/`
and `build.outDir` to `wwwroot/dist` in Vite, or change `options.Assets`. Other attributes, such as `nonce`, are put on every
element. To see changes as you make them, use Vite's own server in development:

```csharp
if (environment.IsDevelopment())
    options.Assets.DevServer = "http://localhost:5173";
```

That is the whole setup, for the entire site.

## Recipes

The React examples show what is going on, without neoteric-barebone-react. With it, `<ContentArea>`, `<RichText>` and `<Composition>` are
ready to use.

### Show the blocks in a content area

Each item says which component it wants. A page in a content area asks for a teaser, so `ArticlePage` becomes `ArticleTeaser`:

```tsx
import type { ContentAreaItem } from './content';

export function ContentArea({ items }: { items: ContentAreaItem[] }) {
    return items.map((item, index) => {
        const Component = components[item.componentName];
        return Component && <Component key={index} {...item.content} />;
    });
}
```

### Make a teaser for a page

Choose what is sent when a page is shown in a content area. Without this, you get the page's own props, minus its content
areas:

```csharp
public record Teaser(string? Heading, string? Image);

public class ArticleTeaser : PageTeaser<ArticlePage, Teaser>
{
    public override Teaser Create(ArticlePage page, PropsScope scope) => new(page.Heading, scope.UrlTo(page.Image));
}
```

There is nothing to register. Barebone finds the class, and the TypeScript follows.

### Add a prop that is not in the CMS

Constructors can take any service you have:

```csharp
public class ReadingTime(IReadingTimes times) : PropsExtension<ArticlePage, int>
{
    public override string Name => "readingMinutes";
    public override int GetValue(ArticlePage page, PropsScope scope) => times.MinutesFor(page);
}
```

It applies to every type derived from `ArticlePage` too. Extend `PageData` to reach all pages.

### Share the menu, footer or settings with every page

Every page gets the result as `context`. This is the place for anything asynchronous:

```csharp
public record SiteContext(string SiteName, IReadOnlyList<LinkItem> Menu);

public class SiteContextSource(IMenuService menu) : PageContext<SiteContext>
{
    public override async ValueTask<SiteContext?> CreateAsync(PageData page, CancellationToken cancellationToken) =>
        new("My site", await menu.GetAsync(cancellationToken));
}
```

### Send data from a controller

Search results, form state, anything. It arrives as `customContent`:

```csharp
View("~/Views/Component.cshtml", await views.CreateAsync(currentPage, model: results));
```

```csharp
options.AddTypeScriptModel<SearchResults>(); // Then use PageProps<SearchPage, SearchResults>
```

### Show a component in any Razor view

Ideal for a header, or for moving a site over bit by bit:

```csharp
ComponentView header = views.Create("Header", new HeaderModel("My site"));
```

```html
<component-view view="header" />
```

### Send more than a URL for an image

Map any type to a model of your own, for one property or for the whole site:

```csharp
public record Image(string Src, string? Alt);

public class ImageMapper(IContentLoader loader) : PropsMapper<ContentReference, Image>
{
    public override Image? Map(ContentReference value, PropsScope scope) =>
        scope.UrlTo(value) is { } src ? new Image(src, loader.Get<ImageFile>(value).AltText) : null;
}
```

```csharp
[PropsConverter(typeof(ImageMapper))]       // For one property
public virtual ContentReference? Photo { get; set; }
```

```csharp
options.AddConverter<ImageMapper>();        // For every property of that type
```

Mappers live as long as the site, so they can only use singleton services. For full control of the JSON, derive from
`PropsConverter<T>` instead.

### Hide or rename a property

```csharp
[JsonIgnore]
public virtual string? InternalNote { get; set; }

[JsonPropertyName("intro")]
public virtual string? MainIntro { get; set; }
```

### Translate texts

With the CMS's own `LocalizationService`, for the texts under `/article` in your language files:

```csharp
public class ArticleTexts(LocalizationService localization) : PropsExtension<ArticlePage, IDictionary<string, string>>
{
    public override string Name => "texts";
    public override IDictionary<string, string> GetValue(ArticlePage page, PropsScope scope) =>
        localization.GetAllStringsByCulture("/article", scope.Language)
            .ToDictionary(text => text.Key.Split('/')[^1], text => text.Value);
}
```

### Let editors click to edit

In edit mode, `ope` lists the CMS properties behind the props. It is absent for visitors:

```tsx
<h1 data-epi-edit={ope && 'Heading'}>{heading}</h1>
```

The CMS does not update components in the preview by itself. neoteric-barebone-react does, and keeps their state. Without it,
the simplest is to show the page again when something is saved:

```ts
window.epi?.subscribe?.('contentSaved', ({ previewUrl }) => location.assign(previewUrl));
```

### Use blocks inside rich text

A block in rich text becomes `<component-island>`, so it can be a real component too. With html-react-parser:

```tsx
import parse, { Element } from 'html-react-parser';

export const RichText = ({ html }: { html: string }) => parse(html, {
    replace: node => {
        if (!(node instanceof Element) || node.name !== 'component-island') return;
        const Component = components[node.attribs['data-component']];
        return <Component {...JSON.parse(node.attribs['data-props'])} />;
    }
});
```

### Test your controllers

`IViewFactory` is an interface, so it is easy to replace. Return this from it:

```csharp
new ComponentView("ArticlePage", new Props("{}"u8.ToArray()), []);
```

## Server-side rendering

Visitors and search engines get finished HTML, and your components take over in the browser. Add
[Neoteric.Barebone.Node](https://github.com/hybriden/Neoteric.Barebone/blob/main/src/Neoteric.Barebone.Node/README.md) and point it to your bundle:

```csharp
services.AddBareboneNode(options =>
{
    options.Entry = "ClientApp/dist/entry-server.js";
    options.CacheMegabytes = 64; // Optional: the same props are only rendered once
});
```

```tsx
// ClientApp/src/entry-server.tsx
import { renderToString } from 'react-dom/server';
import { components } from './components';

export function render(component: string, props: object) {
    const Component = components[component];
    return Component ? renderToString(<Component {...props} />) : null; // null leaves it to the browser
}
```

Your views stay as they are. Node is started, watched and restarted for you, and there is no port to open. **It is kept
apart from your site:** if a component hangs or crashes Node, the site keeps running and the browser renders it instead.

In development, changes show without a rebuild. The [README](https://github.com/hybriden/Neoteric.Barebone/blob/main/src/Neoteric.Barebone.Node/README.md)
covers that, and what to check before you use it on Optimizely DXP. Without Node, everything else still works, and the browser
does the rendering. Prefer something else? Register your own `IServerRenderer`.

## Visual Builder (CMS 13)

An experience gets a `composition` prop: its sections, rows, columns and components as a tree. One small component renders
whatever the editor puts together:

```tsx
import type { CompositionNode } from './content';

function Composition({ node }: { node: CompositionNode }) {
    const children = node.nodes.map((child, index) => <Composition key={child.key ?? index} node={child} />);
    const Component = node.item && components[node.item.componentName];

    return (
        <div className={node.nodeType} data-epi-block-id={node.key}>
            {Component ? <Component {...node.item!.content}>{children}</Component> : children}
        </div>
    );
}
```

The styles the editor has picked are in `displayTemplateKey` and `displaySettings`. Parts the visitor may not see are left
out. A shared section gets the same prop when it is shown by itself.

## Reference

### Generated TypeScript

The file has an interface for every content type and every class they use. `ContentAreaItem` is a union of everything that can
be in a content area, so `if (item.componentName === 'HeroBlock')` gives you a typed `item.content`. The file is only written
when something has changed.

### What becomes what

Every public property is included, also computed ones, in camel case.

| C# | JSON |
|---|---|
| Text, numbers, booleans, dates, GUIDs | As you would expect |
| Enums | Their name, or the number with `options.EnumsAsNumbers` |
| `ContentReference`, `Url` | A URL, or `null` if the visitor cannot open it |
| `LinkItem` | `{ href, text, title, target }`, or `null` likewise |
| `XhtmlString` | HTML, without links to hidden content |
| `ContentArea` | `[{ componentName, content, displayOption?, contentUrl? }]` |
| Blocks, lists, dictionaries, your own classes | Their contents, by the same rules |
| `CategoryList` | The display names |

- A missing list is `[]`, never `null`, so you can always call `map`.
- Pages also get `contentLink`, `parentLink`, `startPublish`, `changed` and `locale`. Media gets `url`.
- Links to hidden content are left out of lists.
- Shared blocks that contain each other are cut off where they repeat.
- Props are safe inside a `<script>` element. In an attribute, let Razor encode them.

### Options

| Option | Default | |
|---|---|---|
| `Assemblies` | The site | Where your content types, teasers, extensions and page context are |
| `TypeScriptPath` | Off | Where to write the types |
| `OmitNulls` | Off | Leaves out empty props, so the default values of your components apply |
| `EnumsAsNumbers` | Off | Writes enums as numbers |
| `Assets.Manifest` | `wwwroot/dist/.vite/manifest.json` | What `<component-assets>` reads |
| `Assets.BaseUrl` | `/dist/` | Where the built files are served from |
| `Assets.DevServer` | Off | Uses Vite's development server instead |
| `ServerRenderTimeout` | 5 s | How long to wait before leaving a component to the browser |
| `ComponentName`, `TeaserName` | The type's name | How components are named |

`IContentVisibility` decides what a visitor may see. Register your own before `AddBarebone` to change it.

## Building

`build.ps1` tests and packs for both CMS versions, on .NET 10 and 11. For just one, pass `-p:CmsVersion=12` or `13` to `dotnet`;
13 is the default. What differs between them is in the `Cms12` and `Cms13` folders.

## Licence

[MIT](https://github.com/hybriden/Neoteric.Barebone/blob/main/LICENSE)
