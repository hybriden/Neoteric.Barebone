import type { ComponentType } from "react";

/** Your components, by the name Barebone asks for them with: the name of the content type. */
export type Components = Readonly<Record<string, ComponentType<object>>>;

/**
 * Makes a list of components from the files they are in, named after the file, or the folder if the file is an `index`.
 * Each file exports its component by that name, or as the default. Components can also be given directly.
 *
 * @example
 * defineComponents({ ...import.meta.glob("./content/**\/*.tsx", { eager: true }), Header });
 */
export function defineComponents(sources: Readonly<Record<string, unknown>>): Components {
    const components = new Map<string, ComponentType<object>>();

    for (const [path, source] of Object.entries(sources)) {
        const name = nameOf(path);
        const component = isComponent(source) ? source : exportedFrom(source, name);

        if (!component) {
            throw new Error(
                `${path} has no component. Export one named ${name}, or as the default.`,
            );
        }
        if (components.has(name)) {
            throw new Error(`${path} is the second component named ${name}. Rename one of them.`);
        }
        components.set(name, component);
    }

    return Object.fromEntries(components);
}

const missing = new Set<string>();

/** Finds a component, or says so in the console, once, if there is none. */
export function findComponent(
    components: Components,
    name: string,
): ComponentType<object> | undefined {
    const component = Object.hasOwn(components, name) ? components[name] : undefined;

    if (!component && !missing.has(name)) {
        missing.add(name);
        console.warn(`Barebone: there is no component named ${name}, so it is not shown.`);
    }
    return component;
}

function nameOf(path: string): string {
    const [file = path, folder] = path.split("/").reverse();
    const name = file.split(".")[0] ?? file;
    return name === "index" && folder ? folder : name;
}

function exportedFrom(source: unknown, name: string): ComponentType<object> | undefined {
    if (typeof source !== "object" || source === null) {
        return undefined;
    }
    const exported = new Map<string, unknown>(Object.entries(source));
    return [exported.get(name), exported.get("default")].find(isComponent);
}

/** Components are functions, or objects when wrapped by the likes of `memo` and `lazy`. */
function isComponent(value: unknown): value is ComponentType<object> {
    return (
        typeof value === "function" ||
        (typeof value === "object" && value !== null && "$$typeof" in value)
    );
}
