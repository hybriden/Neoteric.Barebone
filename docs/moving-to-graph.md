# From CMS 12 and Razor to Graph

This guide takes a site from CMS 12 with Razor views to a front end that gets its content from Optimizely Graph. It has five stages. The
site is live all the way, and you can stop after any of them.

| Stage | The CMS | Who makes the pages | Where the content comes from |
|---|---|---|---|
| [1. Prepare](#1-prepare) | 12 | Razor | The CMS |
| [2. Replace Razor with components](#2-replace-razor-with-components) | 12 | React, in the CMS site | The CMS |
| [3. Upgrade the CMS](#3-upgrade-to-cms-13) | 13 | React, in the CMS site | The CMS |
| [4. Use Graph for search](#4-use-graph-for-search-and-listings) | 13 | React, in the CMS site | The CMS, and Graph for search |
| [5. Move the front end out](#5-move-the-front-end-out) | 13 | Next.js | Graph |

The components are the same from stage 2 to stage 5. That is the reason for this order: you rewrite the views once, while the CMS, the
addresses and the content stay as they are.

**Consider stopping at stage 4.** You then have React, Visual Builder and Graph search in one application. Go on to stage 5 if a separate
team has to release the front end on its own, if several sites or apps share the content, or if you want what Next.js has. In return you
get a second application to host. You lose personalization with audiences, which
[doesn't work on a headless site](https://docs.optimizely.com/cms-13/docs/audiences).

## 1. Prepare

**Move to .NET 10** if you haven't. CMS 12 supports it, and both Barebone and CMS 13 need it. Take the latest version of the CMS 12
packages at the same time.

**List your packages.** Add-ons from others tend to be the largest job in an upgrade to CMS 13. Optimizely has a
[list of their status](https://docs.optimizely.com/cms-13/docs/optimizely-third-party-packages-breaking-changes). Search & Navigation
(Find) is not available on CMS 13, so note every place you use it.

**Find out what will be hard.** Install Barebone and register it as in steps 1 and 2 of
[the set-up](../README.md#set-it-up). You don't have to change any views. Then run this in the project folder, against a copy of the
production database:

```
dotnet run -- --Barebone:Readiness=readiness.md
```

Barebone starts the site, reads all the content, writes `readiness.md` and stops the site. The check only reads, but the site does start. It
updates the content types in the database, which is why you use a copy, and it can run scheduled jobs. If you have jobs that send something
out, turn them off first with `services.Configure<SchedulerOptions>(options => options.Enabled = false)`.

The report says where you have:

| | Why it matters |
|---|---|
| Audiences (visitor groups) | Graph gives everyone the same content |
| Forms | The front end has to receive the answers |
| Pages and files with restricted access | The front end only gets what everyone can read |
| Blocks in rich text | Graph has the text around them, but not the blocks |
| Props that only C# makes | You write them again as functions in the front end |
| Your own controllers and view components | What they do has to be done in a component |

If your site ignores the argument, set the environment variable `Barebone__Readiness` to the file name instead. Barebone ignores both when the
environment is `Production`, so that a forgotten setting can't stop a live site.

A long report is a good reason to stop at stage 4, where all of this still works. Run it again before stage 5, as the list of props grows
while you replace views in stage 2.

## 2. Replace Razor with components

Follow [the set-up](../README.md#set-it-up) to the end. Then replace the views from the outside in:

1. **The header and footer.** [Show a component in the Razor layout](../README.md#show-a-component-in-any-razor-view). You find out if the
   build, the styles and server rendering work before any content depends on them.
2. **One simple page type.** Write its component, and let the shared controller take over for that type. Delete the old controller, view
   and view model.
3. **The blocks that page type uses,** and then the next page type.

An old view model that does real work can become a [`PropsModel`](../README.md#use-your-own-view-model). Try without one first. Content that
goes straight from a property to a component needs no code in stage 5, and everything you put in C# has to be written again there.

Keep Search & Navigation for now. Send the results to a component
[from the controller](../README.md#send-data-from-a-controller).

You are done when the views folder only has the layout and `Component.cshtml`.

## 3. Upgrade to CMS 13

Follow [Optimizely's upgrade guide](https://docs.optimizely.com/cms-13/docs/upgrade-to-cms-13), and change the version of the Barebone
packages from `12.*` to `13.*`. Your components stay as they are. Take care with these:

- **Back up the database.** The first start changes it, and there is no way back.
- **Add visitor groups.** Without `AddVisitorGroupsMvc()`, CMS 13 shows personalized text to everyone, and doesn't warn you. Add
  `AddVisitorGroupsUI()` as well, so that editors can work with them.
- **Have the new search ready.** Search & Navigation stops working the moment you upgrade, so do stage 4 in the same release if you use it.
- **Check your extensions and mappers.** The build tells you which of them call something that is gone. Optimizely has the
  [breaking changes](https://docs.optimizely.com/cms-13/docs/breaking-changes-in-cms-13).

## 4. Use Graph for search and listings

The CMS still shows the pages. It asks Graph when it needs to search or to list a lot of content.

Add Optimizely's package and `AddContentGraph()`. While you develop, let the site answer the queries itself with
[Neoteric.Barebone.Graph](../src/Neoteric.Barebone.Graph/README.md). It needs no account, and changes show up at once. For production, use
Optimizely's service, and try your own queries against both before you go live.

Do the query in the controller, and send the result to the component as before:

```csharp
View("~/Views/Component.cshtml", await views.CreateAsync(currentPage, model: results));
```

If you come from Search & Navigation, see
[what has a counterpart in Graph](https://docs.optimizely.com/graph/docs/feature-migration). Autocomplete and search statistics need a new
solution.

## 5. Move the front end out

### Make the front end

```
dotnet new barebone-next -n MySite.Web
```

You get a Next.js application that finds pages in Graph by their address, and shows them with your components. The
[template's README](../templates/README.md#a-front-end-in-nextjs) has the steps to connect it to the CMS. Then:

1. **Let the CMS build write the types** for the front end too, with `<BareboneGraph>` in its project file.
2. **Copy your components** to `src/content`. They get the same props as before.
3. **Fill in what is missing** in `src/cms.ts`. TypeScript lists the props that only your C# code could make. Write a function for each.

What you had in `PageContext`, such as the menu, is one of these functions. It gets the address and language of the page, and can ask
Graph for the rest.

### Move one address at a time

First give the CMS site a host name of its own, such as `cms.mysite.com`, and make that the primary one in the CMS. The front end gets images
and files from there. If the CMS has several sites, set `SITE_URL` in the front end as well.

Then send all visitors to the front end. It shows the addresses you have listed in `src/proxy.ts`, and passes everything else on to the CMS site:

```ts
const moved = [/^\/en\/articles\//];
```

Visitors see one site with the same addresses as before. To undo a move, remove the line. Editors keep signing in at the address of the CMS
site. The front end sends `/` on to `/en/`, so change that in `next.config.ts` if your site starts somewhere else.

Move a part of the site that is simple and gets little traffic first. Leave pages with audiences, forms or restricted access until you have
decided what to do with them. They can stay in the CMS site for as long as you like.

### Let editors see the right thing

An editor sees a page in the application it belongs to, and two applications can't share a start page. So make a headless application for
the front end, and tell the CMS which content types have moved:

```csharp
services.AddFrontEndPreview("frontend", type => type == typeof(ArticlePage));
```

Editors now get previews and click-to-edit from Next.js for articles, and from the CMS site for the rest.

### Know what differs

We ran a site with Alloy's content through both, and compared the props. These differ:

- Dates are the same moment, written in UTC.
- Addresses of images and files start with the host of the CMS.
- `contentLink` and `parentLink` are keys instead of numbers.
- In a Visual Builder layout, `name` and `layoutType` can differ for the parts inside a section.
- Blocks in rich text are missing.
- A page in a content area can have a `contentUrl` where it was `null` before.

The front end keeps each page for a minute. The first visitor after that still gets the old page, while a new one is made for the next. So
on a page few people visit, a change shows up at the second visit. You set the time in `src/app/[[...path]]/page.tsx`.

### Finish

When everything has moved, delete `src/proxy.ts`, and the views, controllers and `ClientApp` from the CMS site. Keep Barebone there. It
writes `content.ts`, and that is what stops the build when a content type and a component no longer match.
