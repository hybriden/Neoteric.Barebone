"use client";

import { ComponentsProvider } from "neoteric-barebone-react";
import { notFound } from "next/navigation";
import { components } from "./components";

/** Shows a component by name, on the server first and then in the browser. */
export function View({ componentName, props }: { componentName: string; props: object }) {
    const Component = components.find(componentName);
    return Component ? (
        <ComponentsProvider components={components}>
            <Component {...props} />
        </ComponentsProvider>
    ) : (
        notFound()
    );
}
