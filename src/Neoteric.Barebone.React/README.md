# neoteric-barebone-react

React for [Neoteric.Barebone](https://github.com/neoteric-labs/Neoteric.Barebone). Make a component with the same name as your
content type, and it is on the page. There is nothing to register.

Starting from scratch? `dotnet new barebone` gives you a site where all of this is done. See
[Start a new site](https://github.com/neoteric-labs/Neoteric.Barebone#start-a-new-site).

## Getting started

```
npm install neoteric-barebone-react react react-dom
```

**1. Point out your components.** They are found by file name, so `HeroBlock.tsx` renders `HeroBlock`:

```ts
// src/components.ts
import { defineComponents } from "neoteric-barebone-react";

export const components = defineComponents(import.meta.glob("./content/**/*.tsx"));
```

**2. Start them** in the browser:

```ts
// src/main.ts
import "@vitejs/plugin-react/preamble"; // Shows changes at once in development
import { start } from "neoteric-barebone-react/client";
import { components } from "./components";

start(components);
```

**3. Write components.** The types come from `content.ts`, which Barebone generates:

```tsx
// src/content/ArticlePage.tsx
import { ContentArea, editable, RichText } from "neoteric-barebone-react";
import type { ArticlePage as Props } from "../content";

export function ArticlePage({ heading, mainBody, mainArea, ope }: Props) {
    return (
        <article>
            <h1 {...editable(ope, "Heading")}>{heading}</h1>
            <RichText html={mainBody} />
            <ContentArea items={mainArea} />
        </article>
    );
}
```

**4. Set up Vite.** This is for a `ClientApp` folder in the site:

```ts
// vite.config.ts
import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";

export default defineConfig(({ command, isSsrBuild }) => ({
    base: command === "build" ? "/dist/" : "/",
    plugins: [react()],
    server: { port: 5173, strictPort: true, origin: "http://localhost:5173" },
    build: isSsrBuild
        ? {}
        : {
              outDir: "../wwwroot/dist",
              emptyOutDir: true,
              manifest: true,
              rollupOptions: { input: "src/main.ts" },
          },
    ssr: command === "build" ? { noExternal: true } : {}, // Only matters for server-side rendering
}));
```

**5. Load the result** in the `<head>` of your layout, with Barebone's tag helper:

```html
<component-assets entry="src/main.ts" />
```

## Finding components

- The name is what comes before the first dot, so `HeroBlock.component.tsx` works too. For `HeroBlock/index.tsx`, it is the
  folder.
- Export the component by that name, or as the default.
- A file without a component, or two with the same name, is an error that says which file. Keep other files out of the folder,
  or exclude them: `import.meta.glob(["./content/**/*.tsx", "!**/*.test.tsx"])`.
- Add others by name: `defineComponents({ ...import.meta.glob(…), Header })`.
- If content has no component, it is left out, and the console says what is missing.

Each component gets a file of its own, and a page only loads those it uses. `<component-assets>` makes the browser fetch them
right away, style sheets included. For a small site, `import.meta.glob("./content/**/*.tsx", { eager: true })` puts everything
in one file instead.

## Sharing things between components

Each `<component-view>` is rendered by itself. Give `start` and `createRender` a component to put around every one of them, for a
store, a theme or `StrictMode`:

```tsx
const store = createStore();
const Shared: Wrapper = ({ children }) => <Provider store={store}>{children}</Provider>;

start(components, Shared);
```

On the server, create the store inside the wrapper (`useState(createStore)`), so that visitors do not share it.

## What you can show

|                                      |                                                       |
| ------------------------------------ | ----------------------------------------------------- |
| `<ContentArea items={mainArea} />`   | Everything in a content area                          |
| `<ContentItem item={item} />`        | One item, when you want something around each         |
| `<RichText html={mainBody} />`       | Rich text, with the blocks in it                      |
| `<Composition node={composition} />` | A Visual Builder experience (CMS 13)                  |
| `{...editable(ope, "Heading")}`      | Lets editors click to edit. Does nothing for visitors |

`Composition` puts a `div` around each part, with the kind of part as its class. Make your own to use the styles editors have
picked:

```tsx
const MyLayout: Layout = ({ node, children }) => (
    <div
        className={`${node.nodeType} ${node.displaySettings["color"] ?? ""}`}
        data-epi-block-id={node.key}
    >
        {children}
    </div>
);

<Composition node={composition} layout={MyLayout} />;
```

## In the CMS

When an editor changes something, the preview gets the new props at once, and components keep their state. Add `editable` to
let editors click on what they want to change. There is nothing to set up, and it does nothing for visitors.

## Server-side rendering

With [Neoteric.Barebone.Node](https://github.com/neoteric-labs/Neoteric.Barebone/blob/main/src/Neoteric.Barebone.Node/README.md),
this is the whole entry:

```ts
// src/entry-server.ts
import { createRender } from "neoteric-barebone-react/server";
import { components } from "./components";

export const render = createRender(components);
```

And this one is for development. It renders your source as it is, and is also Vite's server for the browser, so there is nothing
else to start:

```js
// ssr.dev.mjs
import { createDevRender } from "neoteric-barebone-react/dev";

export const render = await createDevRender(import.meta.dirname);
```

```csharp
if (environment.IsDevelopment())
{
    options.Entry = "ClientApp/ssr.dev.mjs";
    options.Processes = 1; // Only one can be the server for the browser
    options.RenderTimeout = TimeSpan.FromMinutes(1); // The first render compiles what it needs
}
```

Pass the path of your entry if it is not `/src/entry-server.ts`, and `false` after it if you would rather run `vite` yourself.

## Content from Graph

If your front end is a separate application, it gets the content from Optimizely Graph instead of from Barebone. `createAdapter` turns the
answers into the props your components already have. `dotnet new barebone-next` sets this up for Next.js.

Let the build of the CMS site write the types to the front end. This is in its project file:

```xml
<BareboneGraph>../MySite.Web/src/content.ts</BareboneGraph>
```

```ts
import { config, getClient, initContentTypeRegistry } from "@optimizely/cms-sdk";
import { contentTypesOf, createAdapter } from "neoteric-barebone-react/graph";
import { contentMap, type FromCode } from "./content";

config({ apiKey: process.env.GRAPH_KEY!, platform: "paas", fragment: { richTextFormat: "html" } });
initContentTypeRegistry(contentTypesOf(contentMap)); // So you don't need `config pull`

const adapter = createAdapter<FromCode>(contentMap, {
    ArticleTeaser: ({ heading, mainIntro }) => ({ heading, intro: mainIntro }),
});

const [found] = await getClient().getContentByPath("/en/articles/first/");
const { componentName, props } = await adapter.toPage(found);
```

`FromCode` has what only your C# code knew, such as extensions, models and teasers. Write a function for each. TypeScript says which ones
are missing, and what they have to return. A function can be asynchronous. `adapter.toItems` does the same for a list, such as a search
result, and gives you what `<ContentArea>` takes.

`getContentByPath` can also find a shortcut to the page you asked for. `src/cms.ts` in the Next.js template shows how to tell them apart.

Some values differ from what Barebone gives you in the CMS site. Dates are in UTC, addresses of files start with the host of the CMS,
`contentLink` and `parentLink` are keys, and blocks in rich text are missing, as Graph doesn't have them.

## Testing a component

`ContentArea`, `RichText` and `Composition` need to know your components. `start` and `createRender` see to that. In a test,
put `<ComponentsProvider components={components}>` around yours.

## Versions

React 18 or later, and Vite 5 or later. `@vitejs/plugin-react/preamble` is new in version 5.1 of the plugin. With an older one, use
the [script in Vite's guide](https://vite.dev/guide/backend-integration) instead.

## Building

`pnpm check` builds, lints and tests.
