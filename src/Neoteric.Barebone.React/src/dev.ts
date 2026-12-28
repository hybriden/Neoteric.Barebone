import { createServer } from "vite";
import type { Render } from "./server.ts";

/**
 * Creates a `render` that reads your source through Vite, so that changes show on the next request. It is also the
 * development server for the browser, so there is nothing else to start.
 *
 * @param root The folder with your `vite.config`.
 * @param entry The file that exports `render` in production, seen from the root.
 * @param forBrowser Whether to be the server for the browser too. Turn it off if you start one yourself.
 */
export async function createDevRender(
    root: string,
    entry = "/src/entry-server.ts",
    forBrowser = true,
): Promise<Render> {
    const vite = await createServer({
        root,
        appType: "custom",
        ...(forBrowser
            ? {}
            : {
                  // Not shared with the other server, since each would overwrite what the other has prepared.
                  cacheDir: "node_modules/.vite/ssr",
                  server: { middlewareMode: true, hmr: false, ws: false },
              }),
    });
    if (forBrowser) {
        await vite.listen();
    }

    return async (name, props) => {
        const { render }: Record<string, unknown> = await vite.ssrLoadModule(entry);
        if (typeof render !== "function") {
            throw new TypeError(`${entry} does not export a function named render.`);
        }
        const html: unknown = await Reflect.apply(render, undefined, [name, props]);
        return typeof html === "string" ? html : null;
    };
}
