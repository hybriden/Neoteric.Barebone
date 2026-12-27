import { renderToString } from "react-dom/server";
import type { Components } from "./components.ts";
import { createView } from "./view.tsx";

/** Renders a component to HTML. `null` leaves it to the browser. */
export type Render = (name: string, props: object) => string | null;

/** Creates the `render` that Neoteric.Barebone.Node calls. */
export function createRender(components: Components): Render {
    return (name, props) => {
        const view = createView(components, name, props);
        return view ? renderToString(view.element, view.options) : null;
    };
}
