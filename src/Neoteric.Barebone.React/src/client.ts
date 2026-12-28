import { createRoot, hydrateRoot } from "react-dom/client";
import type { Components } from "./components.ts";
import { createView, parseProps, type Wrapper } from "./view.tsx";

/**
 * Starts every `<component-view>` on the page, and takes over those that were rendered on the server. Only loads the
 * components the page uses.
 */
export async function start(components: Components, wrapper?: Wrapper): Promise<void> {
    const containers = [...document.querySelectorAll<HTMLElement>("[data-view]")];
    await Promise.all(
        containers.map(async (container) => {
            const name = container.dataset["view"] ?? "";
            try {
                await components.load([name, ...(container.dataset["viewUses"]?.split(" ") ?? [])]);
                startOne(container, name, components, wrapper);
            } catch (error) {
                console.error(`Barebone: ${name} could not be started.`, error);
            }
        }),
    );
}

function startOne(container: HTMLElement, name: string, components: Components, wrapper?: Wrapper) {
    const props = parseProps(container.nextElementSibling?.textContent);
    const view = createView(components, name, props, wrapper);

    if (!view) {
        return;
    }
    if ("viewServer" in container.dataset) {
        hydrateRoot(container, view.element, view.options);
    } else {
        createRoot(container, view.options).render(view.element);
    }
}
