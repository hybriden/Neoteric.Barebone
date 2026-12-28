import { createRoot, hydrateRoot, type Root } from "react-dom/client";
import type { Components } from "./components.ts";
import { followEdits } from "./editing.ts";
import { createView, parseProps, type Wrapper } from "./view.tsx";

/**
 * Starts every `<component-view>` on the page, and takes over those that were rendered on the server. Only loads the
 * components the page uses. In the CMS, the page follows along when it is edited.
 */
export async function start(components: Components, wrapper?: Wrapper): Promise<void> {
    const roots = new WeakMap<Element, Root>();

    /** Shows a view, or updates it with what is in another version of the page. */
    async function show(container: HTMLElement, source = container) {
        const name = source.dataset["view"] ?? "";
        try {
            await components.load([name, ...(source.dataset["viewUses"]?.split(" ") ?? [])]);
            const view = createView(
                components,
                name,
                parseProps(source.nextElementSibling?.textContent),
                wrapper,
            );
            const root = roots.get(container);

            if (!view) {
                return;
            }
            if (root) {
                root.render(view.element);
            } else if ("viewServer" in container.dataset) {
                roots.set(container, hydrateRoot(container, view.element, view.options));
            } else {
                const created = createRoot(container, view.options);
                roots.set(container, created);
                created.render(view.element);
            }
        } catch (error) {
            console.error(`Barebone: ${name} could not be started.`, error);
        }
    }

    await Promise.all(viewsIn(document).map((container) => show(container)));

    followEdits({
        async update(page) {
            const [current, next] = [viewsIn(document), viewsIn(page)];
            const isSame =
                current.length === next.length &&
                current.every((view, i) => view.dataset["view"] === next[i]?.dataset["view"]);
            if (isSame) {
                await Promise.all(current.map((container, i) => show(container, next[i])));
            }
            return isSame;
        },
        async replaced() {
            await Promise.all(
                viewsIn(document)
                    .filter((container) => !roots.has(container))
                    .map((container) => show(container)),
            );
        },
    });
}

function viewsIn(page: Document): HTMLElement[] {
    return [...page.querySelectorAll<HTMLElement>("[data-view]")];
}
