# Neoteric.Barebone.Templates

A new Optimizely CMS 12 or 13 site with React components, ready to run, and a front end in Next.js for when you need one.

```
dotnet new install Neoteric.Barebone.Templates --add-source https://api.nuget.optimizely.com/v3/index.json
dotnet new barebone -n MySite
cd MySite
dotnet run
```

Open https://localhost:5000. Create your user at `/Util/Register`, and sign in at `/Optimizely/CMS`.

For CMS 12, use `dotnet new barebone -n MySite --cms 12`, and sign in at `/episerver/cms`.

The name you give the site is also used for its namespace, and for its database along with the time you made it.

In Visual Studio, the templates are under *Create a new project* once installed, with the CMS version as a choice.

You need .NET 10, Node 22.12 or later, and SQL Server LocalDB. For another SQL Server, change the connection string in
`appsettings.Development.json` before the first start.

## Alloy

Optimizely's example site, with everything in React:

```
dotnet new barebone-alloy -n MyAlloy
cd MyAlloy
dotnet run
```

For CMS 12, add `--cms 12` to the first line. Create your user and sign in as above.

You get Alloy's content types, demo content and styles. Every page and block has a component, and so do the header, menus and footer.
Two small controllers and five short Razor files replace Alloy's own controllers, views, view models and view components. Its mobile
channels, SCSS set-up and Docker files are left out as well. Search has a page but, as in Alloy, no search service behind it.

| | |
|---|---|
| `Models/` | Alloy's content types |
| `ClientApp/src/content/` | A component for each |
| `ClientApp/src/parts/` | What they share, such as the header and footer |
| `Props/` | What the components need besides the properties, such as the menu and the pages in a list |
| `Startup.cs` | The set-up, with the widths an editor can give a block |

Parts of this template come from Alloy, under the Apache License 2.0. See `NOTICE.txt`.

## A front end in Next.js

Use this when you want to host the front end of a CMS 13 site by itself. It gets the content from Optimizely Graph, and shows it with the
components you already have. The CMS site can come from `barebone` or `barebone-alloy`, or be your own with Barebone in it.

```
dotnet new barebone-next -n MySite.Web
```

**In the CMS site,** add Graph. [Neoteric.Barebone.Graph](https://github.com/neoteric-labs/Neoteric.Barebone/tree/main/src/Neoteric.Barebone.Graph)
runs inside the site, so you don't need an account to begin. Then have the build write the types for the front end as well, in the
project file:

```xml
<BareboneGraph>../MySite.Web/src/content.ts</BareboneGraph>
```

**In the front end,** put the single key from the settings of the site in `.env.development`. Copy your own components to
`src/content`, unless you started with `barebone`: those are there already. Then:

```
npm install
npm run dev
```

Open http://localhost:3000. If TypeScript says that something is missing in `src/cms.ts`, it is something your C# code made, such as a
model or a teaser. Write it as a function there.

**For previews,** go to *Settings > Applications* in the CMS and choose *Create Application*. Name it `Front end`, and leave the type as
*Headless* and the start page as *New*. Under *Hostnames*, add `localhost:3000` as *Primary*, without HTTPS. Keep the preview address it
suggests. Leave the new start page unpublished, or it can turn up at the same address as your real one.

An editor sees a page in the application it belongs to. Tell the CMS which content types the front end shows, after `AddCms` in
`Startup.cs`:

```csharp
services.AddFrontEndPreview("frontend", type => type == typeof(ArticlePage));
```

| | |
|---|---|
| `src/content/`, `src/content.ts` | The components, and the types of their props |
| `src/cms.ts` | Gets content from Graph, sends visitors on from shortcuts, and does what the C# code did |
| `src/app/[[...path]]/` | Shows every page, at the address it has in the CMS. Next.js keeps a page for a minute before it makes a new one |
| `src/app/preview/` | Shows an editor what they are working on |
| `src/proxy.ts` | Which addresses the front end has taken over. The CMS site shows the rest, so you can move one part at a time |

`npm run build` and `npm start` are for production. Set `GRAPH_KEY` and `CMS_URL` where you build and where you run it. Set `GRAPH_URL`
only if Graph is not Optimizely's own service, and `SITE_URL` if the CMS has several sites.

Next.js cuts off uploads larger than 10 MB on their way to the CMS site. If you have larger ones, raise
[`experimental.proxyClientMaxBodySize`](https://nextjs.org/docs/app/api-reference/config/next-config-js/proxyClientMaxBodySize).

[The migration guide](https://github.com/neoteric-labs/Neoteric.Barebone/blob/main/docs/moving-to-graph.md) has the whole way here from
CMS 12 and Razor.

## What you get with `barebone`

| | |
|---|---|
| `Content/` | The content types: a start page, an article, a block and an image. On CMS 13, also an experience for Visual Builder |
| `ClientApp/src/content/` | A React component for each, with the same name |
| `ClientApp/src/content.ts` | The types of their props, written by Barebone when you build |
| `DefaultPageController.cs` | Shows every page, including the types you add |
| `BlockPreviewController.cs` | Shows a block by itself in the editor |
| `Setup/` | Creates the database and the first content. Delete it when you have your own |

## Working with it

- **A new content type:** add the class, build, and write a component with the same name. There is nothing to register.
- **A forgotten component** stops the build too. If a type is not meant to be shown, add it to `withoutComponent` in
  `ClientApp/package.json`.
- **A renamed property** stops the build until the components that use it are changed too.
- **A change to a component** shows at once, in the browser and in the editor. The site starts Vite itself.
- **Code style:** the build warns about unused code, names and formatting. The rules are in `.editorconfig`. To have them stop the
  build, add `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` to the project file.
- **Publishing:** `dotnet publish` builds the components too. The server needs Node to render them. Without it, the browser does.
- **In production,** set the connection string `EPiServerDB`. The database, the first content and `/Util/Register` are only made for
  development, so create them there first, or bring your own.

[More about Neoteric.Barebone](https://github.com/neoteric-labs/Neoteric.Barebone)
