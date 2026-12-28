import {
    type ComponentType,
    createContext,
    createElement,
    Fragment,
    type ReactNode,
    useContext,
} from "react";
import { type Components, defineComponents } from "./components.ts";

/** Goes around each view, for what all of your components need, such as a store. */
export type Wrapper = ComponentType<{ children: ReactNode }>;

const ComponentsContext = createContext(defineComponents({}));

/** Makes the components available to `ContentArea`, `RichText` and `Composition`. Only needed in tests and the like. */
export function ComponentsProvider(props: { components: Components; children: ReactNode }) {
    return (
        <ComponentsContext.Provider value={props.components}>
            {props.children}
        </ComponentsContext.Provider>
    );
}

/** Shows a component by name, or nothing if there is none. */
export function Named({ name, props }: { name: string; props: object }) {
    const Component = useContext(ComponentsContext).find(name);
    return Component ? createElement(Component, props) : null;
}

/** What a view consists of. The browser and the server must agree on it, or React starts over. */
export function createView(
    components: Components,
    name: string,
    props: object,
    Around: Wrapper = Fragment,
) {
    const Component = components.find(name);
    return (
        Component && {
            element: (
                <ComponentsProvider components={components}>
                    <Around>
                        <Component {...props} />
                    </Around>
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
