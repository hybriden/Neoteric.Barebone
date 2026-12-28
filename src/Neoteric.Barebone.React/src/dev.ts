import { createServer } from "vite";

/**
 * Creates a `render` that reads your source through Vite, so that changes show on the next request.
 *
 * @param root The folder with your `vite.config`.
 * @param entry The file that exports `render` in production, seen from the root.
 */
export async function createDevRender(root: string, entry = "/src/entry-server.tsx") {
    const vite = await createServer({
        root,
        // Not shared with the server the browser uses, since each would overwrite what the other has prepared.
        cacheDir: "node_modules/.vite/ssr",
        appType: "custom",
        server: { middlewareMode: true, hmr: false, ws: false },
    });

    return async (name: string, props: object): Promise<unknown> => {
        const { render }: Record<string, unknown> = await vite.ssrLoadModule(entry);
        if (typeof render !== "function") {
            throw new TypeError(`${entry} does not export a function named render.`);
        }
        const html: unknown = await Reflect.apply(render, undefined, [name, props]);
        return html;
    };
}
