# neoteric-barebone-react

React for [Neoteric.Barebone](https://github.com/hybriden/Neoteric.Barebone). Make a component with the same name as your
content type, and it is on the page. There is nothing to register.

## Getting started

```
npm install neoteric-barebone-react react react-dom
```

**1. Point out your components.** They are found by file name, so `HeroBlock.tsx` renders `HeroBlock`:

```ts
// src/components.ts
import { defineComponents } from "neoteric-barebone-react";

export const components = defineComponents(import.meta.glob("./content/**/*.tsx", { eager: true }));
```

**2. Start them** in the browser:

```ts
// src/main.ts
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

**4. Tell Vite where to start**, since a CMS site has no `index.html`:

```ts
// vite.config.ts
import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";

export default defineConfig(({ command, isSsrBuild }) => ({
    plugins: [react()],
    build: isSsrBuild ? {} : { manifest: true, rollupOptions: { input: "src/main.ts" } },
    ssr: command === "build" ? { noExternal: true } : {}, // Only matters for server-side rendering
}));
```

Your layout has to load the result. Its name is in `dist/.vite/manifest.json`.

## Finding components

- The name is what comes before the first dot, so `HeroBlock.component.tsx` works too. For `HeroBlock/index.tsx`, it is the
  folder.
- Export the component by that name, or as the default.
- A file without a component, or two with the same name, is an error that says which file. Keep other files out of the folder,
  or exclude them: `import.meta.glob(["./content/**/*.tsx", "!**/*.test.tsx"], { eager: true })`.
- Add others by name: `defineComponents({ ...import.meta.glob(…), Header })`.
- If content has no component, it is left out, and the console says what is missing.

All components end up in one bundle. Wrap large ones in React's `lazy` if they are not needed right away.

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

## Server-side rendering

With [Neoteric.Barebone.Node](https://github.com/hybriden/Neoteric.Barebone/blob/main/src/Neoteric.Barebone.Node/README.md),
this is the whole entry:

```ts
// src/entry-server.ts
import { createRender } from "neoteric-barebone-react/server";
import { components } from "./components";

export const render = createRender(components);
```

And this one is for development, where changes show on the next request. It needs Vite:

```js
// ssr.dev.mjs
import { createDevRender } from "neoteric-barebone-react/dev";

export const render = await createDevRender(import.meta.dirname, "/src/entry-server.ts");
```

## Testing a component

`ContentArea`, `RichText` and `Composition` need to know your components. `start` and `createRender` see to that. In a test,
put `<ComponentsProvider components={components}>` around yours.

## Building

`pnpm check` builds, lints and tests.
