# Neoteric.Barebone.Node

Server-side rendering for Neoteric.Barebone. Your components run in Node processes that are started, watched and
replaced for you.

- **Fast.** The props go to Node as the bytes Barebone already wrote, over stdin and stdout, and a busy process gets its next
  renders in advance. Four processes render about 50,000 pages with 12 blocks a second on Linux. There is no port to open.
- **Hard to bring down.** A render that hangs is killed, and one that crashes Node costs only itself: any others the process
  had been given are rendered again. Every answer is numbered, so no visitor can be sent what was meant for another. If Node
  cannot run at all, pages are served without delay and the browser renders them.
- **Any bundler.** All it needs is a module that exports `render`.

## Getting started

```csharp
services.AddBarebone();
services.AddBareboneNode(options =>
{
    options.Entry = environment.IsDevelopment() ? "ClientApp/ssr.dev.mjs" : "ClientApp/dist/entry-server.js";
});
```

`<component-view>` now renders on the server. The entry, here with React:

```tsx
// ClientApp/src/entry-server.tsx
import { renderToString } from 'react-dom/server';
import { components } from './components';

export function render(component: string, props: object) {
    const Component = components[component];
    return Component ? renderToString(<Component {...props} />) : null; // null leaves it to the browser
}
```

It may also be `async`, for example to use React's `prerender` from `react-dom/static`, which waits for Suspense.

### Production

Bundle the dependencies too, so that `node_modules` need not be deployed:

```ts
// ClientApp/vite.config.ts
export default defineConfig(({ command }) => ({
    plugins: [react()],
    ssr: command === 'build' ? { noExternal: true } : {} // In development it would break CommonJS packages.
}));
```

```
vite build --ssr src/entry-server.tsx
```

The output is an ES module, so `ClientApp/package.json`, with `"type": "module"`, has to be deployed next to it.

### Development

This entry renders the source through Vite, so changes show on the next request. With React, `createDevRender` in
[neoteric-barebone-react](https://github.com/neoteric-labs/Neoteric.Barebone/blob/main/src/Neoteric.Barebone.React/README.md) does the same,
and serves the browser too.

```js
// ClientApp/ssr.dev.mjs
import { createServer } from 'vite';

const vite = await createServer({
    root: import.meta.dirname,
    appType: 'custom',
    server: { middlewareMode: true, hmr: false, ws: false }
});

export async function render(component, props) {
    const { render } = await vite.ssrLoadModule('/src/entry-server.tsx');
    return render(component, props);
}
```

Set `options.Processes = 1` and a longer `options.RenderTimeout` with it, since the first render compiles everything.

### Optimizely DXP

**Check with Optimizely first.** They have described Node on DXP for CMS 12, but as something they do not directly support. We
have found nothing from them about CMS 13, and have not tested on DXP ourselves. If Node is missing, pages are still served and
the browser renders them.

DXP is meant to install Node when `dxpPlatformSettings.json`, in the root of the code package, asks for it:

```json
{
  "$schema": "https://schema.episerver.net/paasportal/2022-03-24/platformschema.json",
  "platformPackages": [{ "name": "NodeJs", "version": 24 }]
}
```

## Caching

```csharp
options.CacheMegabytes = 64;
```

The component and its props are the key, so published changes, personalization and access rights need no special care: they
change the props. What the components must not do is depend on anything else, such as the time. HTML is kept for
`options.CacheDuration`, ten minutes by default. Requests for the same thing at the same time share one render.

## Options

| Option | Default | |
|---|---|---|
| `Processes` | Half the processors, at most 4 | Each renders one component at a time |
| `RenderTimeout` | 2 s | After this, the process is replaced |
| `StartTimeout` | 30 s | For loading the entry |
| `QueueLimit` | 100 | Renders beyond this are left to the browser |
| `NodePath`, `NodeArguments` | `node` | For example `--max-old-space-size=512` |

`console.log` in components ends up in the site's log. Errors are logged with their JavaScript stack trace.
