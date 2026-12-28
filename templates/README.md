# Neoteric.Barebone.Templates

A new Optimizely CMS 12 or 13 site with React components, ready to run.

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
