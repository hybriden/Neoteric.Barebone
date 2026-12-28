import { renderToString } from "react-dom/server";
import type { Components } from "./components.ts";
import { createView, type Wrapper } from "./view.tsx";

/** Renders a component to HTML. `null` leaves it to the browser. */
export type Render = (name: string, props: object) => string | null | Promise<string | null>;

/** Creates the `render` that Neoteric.Barebone.Node calls. Components are loaded the first time they are used. */
export function createRender(components: Components, wrapper?: Wrapper): Render {
    // Nothing else runs while React renders to a string, so all renders can share these.
    const missing = new Set<string>();
    const tracked: Components = {
        ...components,
        find(name) {
            if (components.isLoaded(name)) {
                return components.find(name);
            }
            missing.add(name);
            return undefined;
        },
    };

    const render: Render = (name, props) => {
        missing.clear();
        const view = createView(tracked, name, props, wrapper);
        const html = view ? renderToString(view.element, view.options) : null;

        // Barebone is faster with those that answer right away, so only the first few have to wait.
        return missing.size > 0
            ? components.load([...missing]).then(() => render(name, props))
            : html;
    };
    return render;
}
