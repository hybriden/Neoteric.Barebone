import { createRoot, hydrateRoot } from "react-dom/client";
import type { Components } from "./components.ts";
import { createView, parseProps } from "./view.tsx";

/** Starts every `<component-view>` on the page, and takes over those that were rendered on the server. */
export function start(components: Components): void {
    for (const container of document.querySelectorAll<HTMLElement>("[data-view]")) {
        const props = parseProps(container.nextElementSibling?.textContent);
        const view = createView(components, container.dataset["view"] ?? "", props);

        if (!view) {
            continue;
        }
        if ("viewServer" in container.dataset) {
            hydrateRoot(container, view.element, view.options);
        } else {
            createRoot(container, view.options).render(view.element);
        }
    }
}
