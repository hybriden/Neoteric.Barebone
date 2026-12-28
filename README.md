# Neoteric.Barebone

**Your editors get Optimizely. Your developers get modern components. Nobody writes the code in between.**

Nobody visits a site for its view models. Still, that is where the days go: a class for every block, a mapping for every
property, the same type written once in C# and once in TypeScript, and a bug the day the two stop agreeing.

Barebone does all of that for you. You write the content type:

```csharp
public class ArticlePage : PageData
{
    public virtual string? Heading { get; set; }
    public virtual ContentReference? Image { get; set; }
    public virtual ContentArea? MainArea { get; set; }
}
```

And you write the component:

```tsx
import { ContentArea } from 'neoteric-barebone-react';
import type * as Cms from './content'; // Written by Barebone

export const ArticlePage = ({ heading, image, mainArea }: Cms.PageProps<Cms.ArticlePage>) => (
    <article>
        <h1>{heading}</h1>
        {image && <img src={image} alt="" />}
        <ContentArea items={mainArea} />
    </article>
);
```

That is it. Barebone does the rest:

![You write a content type in C# and a component in TypeScript. Barebone writes the types when you build, and sends the content as props every time a page is shown.](https://raw.githubusercontent.com/hybriden/Neoteric.Barebone/main/docs/what-you-write.svg)

- **Nothing to map.** Links become URLs, content areas become typed lists, and blocks inside blocks just work.
- **Bugs show up in the build, not on the page.** Rename a property, and the compiler points to every component that used it.
- **Fast.** A page with 12 blocks becomes props in 13 microseconds. [See the numbers](#performance).
- **Hard to break.** If a block fails, it is logged and left out. The rest of the page is still shown.
- **Safe by default.** Content the visitor may not see never reaches the browser.
- **Editors keep their tools.** Personalization, on-page editing and Visual Builder work.
- **Ready for search engines.** [Server rendering](#server-side-rendering) takes a few lines.
- **CMS 12 and 13, same API.** Start now, and bring your components along when you upgrade.

## Install

You need .NET 10 and Node 22.12 or later.

### Start a new site

```
dotnet new install Neoteric.Barebone.Templates --add-source https://api.nuget.optimizely.com/v3/index.json
dotnet new barebone -n MySite
cd MySite
dotnet run
```

You get a running CMS 13 site with React, server rendering and a few pages to build on. Add `--cms 12` to the second line for
CMS 12. The database is created on the first start, and needs SQL Server LocalDB.

### Add it to the site you have

```
dotnet add package Neoteric.Barebone --version 13.*
npm install neoteric-barebone-react react react-dom
```

Use `12.*` on CMS 12, and run the second line in your front-end folder. Then follow the [five steps](#set-it-up). You can start
with [a single component](#show-a-component-in-any-razor-view), such as the header, and leave the rest of the site as it is.

<sub>The NuGet packages are on Optimizely's feed, `https://api.nuget.optimizely.com/v3/index.json`. A new version shows up there
once Optimizely has approved it. Until then, `build.ps1` builds it into `artifacts`, which you can use as a package source.</sub>

## How it works

### Every day

Need a new property? Add it in C#, and it is in your component with the right type:

![1. Add the property to the content type in C#. 2. Build, and Barebone updates content.ts. 3. Use it in the component.](https://raw.githubusercontent.com/hybriden/Neoteric.Barebone/main/docs/add-a-property.svg)

### When someone visits a page

![The CMS finds the page, Barebone makes the props, Node turns them into HTML, and the browser shows the page. Without Node, or when it is busy, the browser renders the components instead.](https://raw.githubusercontent.com/hybriden/Neoteric.Barebone/main/docs/page-visit.svg)

Everything runs inside the site you already have. There is no API to maintain and no second application to host. Node is only needed for
[server rendering](#server-side-rendering), and Barebone starts and watches it for you.

## Is it right for your site?

**Yes, when**

- the CMS shows its own pages, and you want to build them with components
- the same team works on the content types and the front end
- pages depend on who is looking, or must change the moment something is published
- you would rather improve a site one component at a time than start over

**Something else suits you better when**

- the same content feeds an app, other sites or several channels
- the front end must be released on its own schedule
- you want all of a framework such as Next.js, like its routing and server components
- your Razor views do the job
- your site cannot move to .NET 10 yet

### CMS 12 or 13?

Both. On CMS 12, you get everything except Visual Builder, with the search you already have. When you upgrade, you change the
package version, and your components, teasers and extensions come along, unless they use a part of the CMS that has changed.
[CMS 12 supports .NET 10](https://docs.optimizely.com/cms-12/docs/system-requirements-for-optimizely), and Microsoft ended support
for .NET 8 in November 2026, so that move is worth making anyway.

### And Optimizely Graph?

The question is who puts the page together.

**If the CMS does, use Barebone for the pages.** The content is already there, so there is no copy to wait for and no query to
write. Personalization works as editors expect, which it [does not on headless CMS 13 sites](https://docs.optimizely.com/cms-13/docs/audiences).
Use Graph for what it is good at: search, large listings and content from other systems. The results can be
[sent to a component](#send-data-from-a-controller) like any other data.

**If another application does, use Graph for all of it.** You take on a second application to run, and get the freedom that comes
with it.

Barebone does not need Graph. On CMS 13, though, some features of the CMS do: Content Manager, external content, DAM assets, content
variations and AI on site content. Search needs Graph or another provider, since Search & Navigation is gone. On CMS 12, Optimizely's
advice is to [wait with Graph until you upgrade](https://docs.optimizely.com/cms-13/docs/faqs-for-cms-13), unless you need it today.

Optimizely is moving towards a more decoupled architecture, but has
[no plans to drop MVC or Razor](https://docs.optimizely.com/cms-13/docs/faqs-for-cms-13), which Barebone builds on. And if you move to
a separate front end one day, components that only take props are the easiest part to bring along.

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

## Set it up

For an existing site. A site from the template has all of this.

**1. Install the packages**, as shown [above](#add-it-to-the-site-you-have). This is what they need:

| Package | CMS | .NET |
|---|---|---|
| `12.x` | 12.22.4 or later (Optimizely recommends 12.24.0 or later on .NET 10) | 10 or 11 |
| `13.x` | 13.0.2 or later | 10 or 11 |

**2. Register it** in `Startup.cs`, or in `Program.cs` if that is where you set up the site:

```csharp
services.AddBarebone();
```

And say where you want the types, in the site's project file:

```xml
<PropertyGroup>
    <BareboneTypeScript>ClientApp/src/content.ts</BareboneTypeScript>
</PropertyGroup>
```

They are written when you build. To also [stop the build](#generated-typescript) when a component does not fit the content, add:

```xml
<Target Name="CheckComponents" AfterTargets="Build">
    <Exec Command="npx tsc --noEmit --pretty false" WorkingDirectory="ClientApp" />
</Target>
```

If your content types are in another project than the site, add it:
`services.AddBarebone(options => options.Assemblies.Add(typeof(ArticlePage).Assembly))`.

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

**4. Start your components** in the browser.
[neoteric-barebone-react](https://github.com/hybriden/Neoteric.Barebone/blob/main/src/Neoteric.Barebone.React/README.md) finds them by
file name, loads only those a page uses, and renders content areas, rich text and Visual Builder:

```ts
// src/main.ts
import { defineComponents } from 'neoteric-barebone-react';
import { start } from 'neoteric-barebone-react/client';

start(defineComponents(import.meta.glob('./content/**/*.tsx')));
```

No front end yet? Run `dotnet new barebone` in an empty folder, copy `ClientApp` to your site, and replace the components in
`src/content` with your own.

Not using React, or want to do it yourself? The npm package is optional. This is all it takes to start components without it,
where `components` is your own list, by content type name:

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

It is part of the build, so mistakes are found there and not by a visitor:

```
HeroBlock.tsx(3,29): error TS2339: Property 'heading' does not exist on type 'HeroBlock'.
Neoteric.Barebone : error BAREBONE1: HeroBlock has a property named 'ope', which is reserved.
```

To know your options, the build runs the code that sets up the site's services, and stops there. The CMS is not started, and no
database is needed. It runs as `Development`; set `<BareboneEnvironment>` in the project file for another. If your setup cannot run on
a build server, leave out `<BareboneTypeScript>` and set `options.TypeScriptPath`. The types are then written when the site starts.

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
| `TypeScriptPath` | Off | Where to write the types when the site starts, instead of when it is built |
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
