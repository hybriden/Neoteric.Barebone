import { createContext, createElement, type ReactNode, useContext } from "react";
import { type Components, findComponent } from "./components.ts";

const ComponentsContext = createContext<Components>({});

/** Makes the components available to `ContentArea`, `RichText` and `Composition`. Only needed in tests and the like. */
export function ComponentsProvider(props: { components: Components; children: ReactNode }) {
    return <ComponentsContext value={props.components}>{props.children}</ComponentsContext>;
}

/** Shows a component by name, or nothing if there is none. */
export function Named({ name, props }: { name: string; props: object }) {
    const Component = findComponent(useContext(ComponentsContext), name);
    return Component && createElement(Component, props);
}

/** What a view consists of. The browser and the server must agree on it, or React starts over. */
export function createView(components: Components, name: string, props: object) {
    const Component = findComponent(components, name);
    return (
        Component && {
            element: (
                <ComponentsProvider components={components}>
                    <Component {...props} />
                </ComponentsProvider>
            ),
            // Views on the same page are rendered apart, so this keeps the ids from useId apart as well.
            options: { identifierPrefix: `${name}-` },
        }
    );
}

export function parseProps(json: string | null | undefined): object {
    const props: unknown = JSON.parse(json || "{}");
    return typeof props === "object" && props !== null ? props : {};
}
