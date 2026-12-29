# Neoteric.Barebone

Barebone lets you build Optimizely CMS sites with React or other TypeScript components, without the mapping code.

If you have done this before, you know the routine. You add a property to a block, then to its view model, then to the mapper, and
finally to a TypeScript interface that somebody forgets to update. With Barebone you add it to the block and use it in the component.

This is the content type:

```csharp
public class ArticlePage : PageData
{
    public virtual string? Heading { get; set; }
    public virtual ContentReference? Image { get; set; }
    public virtual ContentArea? MainArea { get; set; }
}
```

And this is the component:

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

Barebone converts the content to props, and generates `content.ts` from your C# classes when you build:

![You write a content type in C# and a component in TypeScript. Barebone writes the types when you build, and sends the content as props every time a page is shown.](https://raw.githubusercontent.com/neoteric-labs/Neoteric.Barebone/main/docs/what-you-write.svg)

Some of what you get:

- Links arrive as URLs, and content areas as typed lists. Blocks can be nested.
- If you rename a property and forget a component, the build fails and tells you which line to fix.
- It takes 13 microseconds to convert a page with 12 blocks ([more numbers](#performance)).
- A block that throws is logged and left out, and visitors still get the rest of the page.
- Unpublished pages and content the visitor has no access to are removed before anything is sent to the browser.
- Personalization, on-page editing and Visual Builder work.
- You can [render on the server](#server-side-rendering) with Node, which search engines like.
- The API is the same on CMS 12 and 13, so your components survive the upgrade.

## Install

You need .NET 10 and Node 22.12 or later.

### Start a new site

```
dotnet new install Neoteric.Barebone.Templates --add-source https://api.nuget.optimizely.com/v3/index.json
dotnet new barebone -n MySite
cd MySite
dotnet run
```

This gives you a CMS 13 site with React, server rendering and a few pages. For CMS 12, add `--cms 12` to the second line. The name you
give the site is also its namespace. It gets its own database the first time it starts, using SQL Server LocalDB.

Open https://localhost:5000 and create your user at `/Util/Register`. Sign in at `/Optimizely/CMS`, or `/episerver/cms` on CMS 12.

### Try it with Alloy

```
dotnet new install Neoteric.Barebone.Templates --add-source https://api.nuget.optimizely.com/v3/index.json
dotnet new barebone-alloy -n MyAlloy
cd MyAlloy
dotnet run
```

This is Optimizely's Alloy site, demo content included, with a React component for every page and block, and for the header, menus and
footer. Alloy's own controllers, views and view models are gone. `--cms 12`, the address and signing in work as above.

The components are in `ClientApp/src/content`, and the header, menus and footer in `ClientApp/src/parts/Layout.tsx`.

### Add it to the site you have

```
dotnet add package Neoteric.Barebone --version 13.*
npm install neoteric-barebone-react react react-dom
```

On CMS 12, use `12.*`. Run the npm command in the folder where you keep your front end, and then go through the
[set-up steps](#set-it-up). You can begin with [one component](#show-a-component-in-any-razor-view), such as the header, and leave your
other Razor views alone.

<sub>The NuGet packages are on Optimizely's feed, `https://api.nuget.optimizely.com/v3/index.json`. Optimizely approves each version by
hand, so a new one can take a while to show up. You can build it yourself with `build.ps1` and use the `artifacts` folder as a package
source.</sub>

## How it works

### Adding a property

![1. Add the property to the content type in C#. 2. Build, and Barebone updates content.ts. 3. Use it in the component.](https://raw.githubusercontent.com/neoteric-labs/Neoteric.Barebone/main/docs/add-a-property.svg)

### Showing a page

![The CMS finds the page, Barebone makes the props, Node turns them into HTML, and the browser shows the page. Without Node, or when it is busy, the browser renders the components instead.](https://raw.githubusercontent.com/neoteric-labs/Neoteric.Barebone/main/docs/page-visit.svg)

Barebone runs inside your CMS site, so you don't have an API to maintain or a second application to host. You only need Node on the
server if you want [server rendering](#server-side-rendering). Barebone starts the Node processes and restarts them if they crash.

## Is it right for your site?

Barebone suits a site where the CMS shows its own pages and the same team writes the content types and the components. It also helps
if pages differ from visitor to visitor, or if you want to modernize an old site a component at a time.

Look elsewhere if:

- you publish the same content to an app or to several sites
- your front-end team needs to release without releasing the CMS
- you want the routing or server components of a framework like Next.js
- you are happy with Razor
- you can't move to .NET 10 yet

### CMS 12 or 13?

It works with both. CMS 12 has no Visual Builder, but the rest is the same, and you can keep the search you have. To upgrade later, you
change the package version. Components, teasers and extensions keep working unless they call a part of the CMS that changed.

You will need .NET 10, which [CMS 12 supports](https://docs.optimizely.com/cms-12/docs/system-requirements-for-optimizely). Microsoft
stopped supporting .NET 8 in November 2026, so you probably have that upgrade on your list already.

### And Optimizely Graph?

You don't need Graph to use Barebone, and you can use both.

If the CMS renders your pages, it already has the content, so Barebone reads it from there. You don't write queries or wait for an
index to update, and personalization works. It [doesn't on a headless CMS 13 site](https://docs.optimizely.com/cms-13/docs/audiences).
Graph is still a good fit for search, long listings and content from other systems, and you can
[pass the results to a component](#send-data-from-a-controller).

If a separate application renders your pages, it gets them from Graph. Barebone can still write the types, and
[neoteric-barebone-react](https://github.com/neoteric-labs/Neoteric.Barebone/blob/main/src/Neoteric.Barebone.React/README.md#content-from-graph)
turns the answers into the same props. `dotnet new barebone-next` gives you such a front end in Next.js.

On CMS 13 you need Graph for Content Manager, external content, DAM assets, content variations and AI on site content. Search &
Navigation is gone too, so search takes Graph or another provider. If you are on CMS 12 and don't need Graph now, Optimizely recommends
that you [wait until you have upgraded](https://docs.optimizely.com/cms-13/docs/faqs-for-cms-13).

On CMS 13 you can also let the site answer Graph queries itself, for example while you develop or in tests. That takes a package of its
own, [Neoteric.Barebone.Graph](https://github.com/neoteric-labs/Neoteric.Barebone/blob/main/src/Neoteric.Barebone.Graph/README.md).
Barebone doesn't need it or install it.

Optimizely is putting more work into headless, but says it has
[no plans to drop MVC or Razor](https://docs.optimizely.com/cms-13/docs/faqs-for-cms-13), and those are what Barebone builds on. If
you move to a separate front end later, you bring your components along.
[The migration guide](https://github.com/neoteric-labs/Neoteric.Barebone/blob/main/docs/moving-to-graph.md) goes through it step by step,
from CMS 12 and Razor. To find out what will be hard on your site, run `dotnet run -- --Barebone:Readiness=readiness.md`.

## Performance

Barebone works out how to write each content type once, and then writes the content as UTF-8 JSON without building objects or strings
in between.

| Turning content into props | Time | Memory |
|---|---|---|
| Page with 12 blocks and rich text | 13 µs | 19 KB |
| Page with 40 blocks and 30 links in rich text | about 45 µs | 61 KB |

| Rendering the 12-block page to HTML in Node | Windows | Linux |
|---|---|---|
| One at a time | 0.07 ms | 0.18 ms |
| Under load, with four processes | 70,000 a second | 50,000 a second |
| From the cache | 0.0005 ms | |

Under load, Barebone sends each Node process its next few renders ahead of time, so the process doesn't sit idle between them.

We also tested a real site, with server rendering and no cache. It served about 640 full pages a second, and no requests failed with
500 visitors at the same time. Node used one processor core and the rest of the site used thirteen. If too many renders queue up,
Barebone leaves them to the browser.

<sub>We measured on one PC with 24 threads, .NET 10 and Node 24, and ran Linux in Docker on the same PC. The tables show medians, with
stand-ins for the database, access checks and URLs of the CMS, so you see the cost of Barebone alone. The real site had all of that, and
shared the PC with the load generator. Measure on your own site before you rely on any of this.</sub>

## Set it up

These steps are for an existing site. The template has done them for you.

**1. Install the packages** as shown [above](#add-it-to-the-site-you-have). Check that your versions are new enough:

| Package | CMS | .NET |
|---|---|---|
| `12.x` | 12.22.4 or later (on .NET 10, Optimizely recommends 12.24.0 or later) | 10 or 11 |
| `13.x` | 13.0.2 or later | 10 or 11 |

**2. Register it** in `Startup.cs`, or in `Program.cs` if you set up the site there:

```csharp
services.AddBarebone();
```

Then add this to the project file, with the path where you want the types:

```xml
<PropertyGroup>
    <BareboneTypeScript>ClientApp/src/content.ts</BareboneTypeScript>
</PropertyGroup>
```

Barebone writes that file when you build. If you want the build to [fail](#generated-typescript) when a component uses something that isn't
in the content type, add this as well:

```xml
<Target Name="CheckComponents" AfterTargets="Build">
    <Exec Command="npx tsc --noEmit --pretty false" WorkingDirectory="ClientApp" />
</Target>
```

If your content types are in a different project from the site, tell Barebone about it:
`services.AddBarebone(options => options.Assemblies.Add(typeof(ArticlePage).Assembly))`.

**3. Add a controller and a view.** You need one of each for the whole site, and they handle all page types:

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

**4. Start your components** in the browser with
[neoteric-barebone-react](https://github.com/neoteric-labs/Neoteric.Barebone/blob/main/src/Neoteric.Barebone.React/README.md). It finds them by
file name and loads the ones the page uses. It also has components for content areas, rich text and Visual Builder.

```ts
// src/main.ts
import { defineComponents } from 'neoteric-barebone-react';
import { start } from 'neoteric-barebone-react/client';

start(defineComponents(import.meta.glob('./content/**/*.tsx')));
```

If you don't have a front end yet, run `dotnet new barebone` in an empty folder and copy `ClientApp` to your site. Then swap the
components in `src/content` for your own.

You can do without the npm package. This starts the components yourself, and `components` is an object with your components by content
type name:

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

**5. Load the script** in the `<head>` of your layout. If you build with [Vite](https://vite.dev), `<component-assets>` adds the script,
its style sheets and its imports:

```html
@addTagHelper *, Neoteric.Barebone

<component-assets entry="src/main.ts" />
```

Turn on `build.manifest` in Vite, and set `base` to `/dist/` and `build.outDir` to `wwwroot/dist`. If you want other paths, change
`options.Assets`. You can rebuild the front end without restarting the site. When a component has its own file, the page that uses it
loads that file from the start. Attributes such as `nonce` are copied to all the elements.

During development you can use Vite's own server, and see changes as you save:

```csharp
if (environment.IsDevelopment())
    options.Assets.DevServer = "http://localhost:5173";
```

## Recipes

These examples use plain React so you can see what happens. neoteric-barebone-react has `<ContentArea>`, `<RichText>` and `<Composition>`
ready to use.

### Which one do I need?

A component gets the properties of its content without any work from you. When that isn't enough:

| You want to | Use |
|---|---|
| Hide or rename a property | [`[JsonIgnore]` or `[JsonPropertyName]`](#hide-or-rename-a-property) |
| Add something to a page or block | [`PropsExtension`](#add-a-prop-that-is-not-in-the-cms) |
| Send the same data to every page, such as a menu | [`PageContext`](#share-the-menu-footer-or-settings-with-every-page) |
| Send more for one type of property, such as images | [`PropsMapper`](#send-more-than-a-url-for-an-image) |
| Send data from a controller, such as search results | [`CreateAsync` with a model](#send-data-from-a-controller) |
| Choose what a page sends when it is in a content area | [`PageTeaser`](#make-a-teaser-for-a-page) |
| Send a view model instead of the properties | [`PropsModel`](#use-your-own-view-model) |

### Show the blocks in a content area

Each item has the name of its component. For a page that name ends in `Teaser`, so an `ArticlePage` in a content area is shown by
`ArticleTeaser`:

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

A teaser gets the same props as the page, without its content areas. If you want to pick the props yourself, write a class like this:

```csharp
public record Teaser(string? Heading, string? Image);

public class ArticleTeaser : PageTeaser<ArticlePage, Teaser>
{
    public override Teaser Create(ArticlePage page, PropsScope scope) => new(page.Heading, scope.UrlTo(page.Image));
}
```

Barebone finds the class on its own and updates the TypeScript to match.

### Add a prop that is not in the CMS

You can take any of your services in the constructor:

```csharp
public class ReadingTime(IReadingTimes times) : PropsExtension<ArticlePage, int>
{
    public override string Name => "readingMinutes";
    public override int GetValue(ArticlePage page, PropsScope scope) => times.MinutesFor(page);
}
```

Types that inherit from `ArticlePage` get the prop too. If you extend `PageData`, all pages get it.

### Share the menu, footer or settings with every page

All pages get the result as `context`. The method is asynchronous, so you can load things here:

```csharp
public record SiteContext(string SiteName, IReadOnlyList<LinkItem> Menu);

public class SiteContextSource(IMenuService menu) : PageContext<SiteContext>
{
    public override async ValueTask<SiteContext?> CreateAsync(PageData page, CancellationToken cancellationToken) =>
        new("My site", await menu.GetAsync(cancellationToken));
}
```

### Send data from a controller

You can pass a model of your own, such as search results or the state of a form. The component gets it as `customContent`:

```csharp
View("~/Views/Component.cshtml", await views.CreateAsync(currentPage, model: results));
```

```csharp
options.AddTypeScriptModel<SearchResults>(); // Then use PageProps<SearchPage, SearchResults>
```

### Show a component in any Razor view

Use this for a header, or to replace an old site bit by bit:

```csharp
ComponentView header = views.Create("Header", new HeaderModel("My site"));
```

```html
<component-view view="header" />
```

### Send more than a URL for an image

You can map a type to your own model, for one property or for the whole site:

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

Barebone keeps one instance of each mapper for as long as the site runs, so a mapper can only use singleton services. If you want to
write the JSON yourself, inherit from `PropsConverter<T>`.

### Hide or rename a property

```csharp
[JsonIgnore]
public virtual string? InternalNote { get; set; }

[JsonPropertyName("intro")]
public virtual string? MainIntro { get; set; }
```

### Use your own view model

Start without one. You need a view model when the data has to look different from the content, such as when you move over a site that has
them, or when somebody else has made the components:

```csharp
public record Offer(string Title, string Price);

public class OfferModel(IPriceService prices) : PropsModel<OfferBlock, Offer>
{
    public override Offer Create(OfferBlock block, PropsScope scope) => new(block.Heading ?? "", prices.For(block));
}
```

`OfferBlock` now has the props `title` and `price` everywhere it is shown, in the TypeScript too. Your extensions, the page context and
click-to-edit work as before. Types that inherit from `OfferBlock` use the same model, unless they have their own. It works for blocks,
pages and media. A page in a content area uses its `PageTeaser` instead, if it has one.

If your view model has the content itself, such as `CurrentBlock`, mark that property with `[JsonIgnore]` and take what you need from it.

If `Create` fails for a block, the block is left out and the error is logged. The rest of the page is shown. If it fails for the page
itself there is nothing to show, so `CreateAsync` throws.

### Translate texts

This uses the CMS's `LocalizationService`, and sends the texts under `/article` in your language files:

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

In edit mode the component gets `ope`, a list of the CMS properties an editor can change from there. Visitors don't get it.

```tsx
import { editable } from 'neoteric-barebone-react';

<h1 {...editable(ope, 'Heading')}>{heading}</h1>
```

It works for the page that is open, and for the blocks that are properties of it. For those, the names in `ope` say where the block is, such as
`Teaser.Heading`, and `editable` finds the right one. Blocks in content areas have no `ope` until an editor opens the block itself.

After an edit, the CMS doesn't update components in the preview. neoteric-barebone-react does that for you, and keeps their state. If you
don't use it, reload the preview when the editor saves:

```ts
addEventListener('load', () => {
    window.epi?.subscribe?.('contentSaved', ({ previewUrl }) => location.assign(previewUrl));
});
```

### Use blocks inside rich text

Barebone writes a block in rich text as a `<component-island>` element. You can swap it for the component with html-react-parser:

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

Mock `IViewFactory` and return a view like this from it:

```csharp
new ComponentView("ArticlePage", new Props("{}"u8.ToArray()), []);
```

## Server-side rendering

With server rendering, visitors and search engines get finished HTML, and your components take over once the script has loaded. Install
[Neoteric.Barebone.Node](https://github.com/neoteric-labs/Neoteric.Barebone/blob/main/src/Neoteric.Barebone.Node/README.md) and give it the path
to your bundle:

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

You don't change any views. Barebone starts Node, watches it and restarts it, and talks to it without opening a port. If a component
hangs or crashes Node, your site keeps running and the browser renders the component.

During development you see changes without rebuilding. The
[Node README](https://github.com/neoteric-labs/Neoteric.Barebone/blob/main/src/Neoteric.Barebone.Node/README.md) explains how, and lists what to
check before you run this on Optimizely DXP. If you would rather render with something else, register your own `IServerRenderer`.

## Visual Builder (CMS 13)

An experience has a `composition` prop, which is a tree of its sections, rows, columns and components. You can render the whole tree with
one component:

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

`displayTemplateKey` and `displaySettings` hold the styles the editor picked. Barebone leaves out parts the visitor can't see. A shared
section shown on its own has a `composition` prop too.

## Reference

### Generated TypeScript

You get an interface for each content type and for each class they use. `ContentAreaItem` is a union of all the types an editor can put in
a content area, so TypeScript knows the type of `item.content` after you check `if (item.componentName === 'HeroBlock')`. Barebone leaves
the file alone if nothing changed.

Mistakes stop the build, with messages like these:

```
HeroBlock.tsx(3,29): error TS2339: Property 'heading' does not exist on type 'HeroBlock'.
Neoteric.Barebone : error BAREBONE1: HeroBlock has a property named 'ope', which is reserved.
```

Barebone has to know your options to write the types, so the build runs the code that registers the site's services and then exits. It
doesn't start the CMS or connect to a database. The environment is `Development` unless you set `<BareboneEnvironment>` in the project
file. If that code can't run on your build server, remove `<BareboneTypeScript>` and set `options.TypeScriptPath`, and Barebone will write
the types when the site starts.

### What becomes what

Barebone includes all public properties, computed ones too, and writes their names in camel case.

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

Text, links and other references that the CMS stores can always be `null` in the types, even if the C# property is not nullable or has a
default. The CMS returns `null` until an editor has filled them in.

A missing list is written as `[]`, so you can call `map` without checking for `null`. Links to hidden content are removed from lists.

Pages have `contentLink`, `parentLink`, `startPublish`, `changed` and `locale` in addition to your own properties. Media has `url`.

If two shared blocks contain each other, Barebone stops where the first one repeats.

You can put the props in a `<script>` element as they are. If you put them in an attribute, let Razor encode them.

For a front end in another project, add `<BareboneGraph>` with the path of its `content.ts`. That file also says where each prop is in
Graph, and which props only your C# code can make. You can have one of the two, or both.

### Options

| Option | Default | |
|---|---|---|
| `Assemblies` | The site | Where your content types, extensions, models, teasers and page context are |
| `TypeScriptPath` | Off | Where to write the types when the site starts, instead of when it is built |
| `OmitNulls` | Off | Leaves out empty props, so the default values of your components apply |
| `EnumsAsNumbers` | Off | Writes enums as numbers |
| `Assets.Manifest` | `wwwroot/dist/.vite/manifest.json` | What `<component-assets>` reads |
| `Assets.BaseUrl` | `/dist/` | Where the built files are served from |
| `Assets.DevServer` | Off | Uses Vite's development server instead |
| `ServerRenderTimeout` | 5 s | How long to wait before leaving a component to the browser |
| `ComponentName` | The type's name | The component for a content type |
| `TeaserName` | `ArticlePage` becomes `ArticleTeaser` | The component for a page in a content area |

`IContentVisibility` decides what a visitor can see. To change the rules, register your own before you call `AddBarebone`.

## Building

`build.ps1` runs the tests and builds the packages for both CMS versions, on .NET 10 and 11. To work on one version, pass
`-p:CmsVersion=12` or `-p:CmsVersion=13` to `dotnet`. The default is 13. The Graph package is only built for CMS 13. The code that differs is in the `Cms12` and `Cms13` folders.

## Licence

[MIT](https://github.com/neoteric-labs/Neoteric.Barebone/blob/main/LICENSE). Made by [Hans Christian Thjømøe](https://github.com/hybriden) at Neoteric.
