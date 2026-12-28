import type { ComponentType } from "react";

type Component = ComponentType<object>;

/** Your components, by the name Barebone asks for them with: the name of the content type. */
export interface Components {
    /** Gets a component, or says in the console, once, that there is none. */
    find(name: string): Component | undefined;
    /** Whether a component can be used. True for those that do not exist, since loading would not help. */
    isLoaded(name: string): boolean;
    /** Loads the components with these names, unless they already are. */
    load(names: readonly string[]): Promise<void>;
}

/**
 * Makes a list of components from the files they are in, named after the file, or the folder if the file is an `index`.
 * Each file exports its component by that name, or as the default. Components can also be given directly, by name.
 *
 * @example
 * defineComponents({ ...import.meta.glob("./content/**\/*.tsx"), Header });
 */
export function defineComponents(sources: Readonly<Record<string, unknown>>): Components {
    const loaded = new Map<string, Component>();
    const loaders = new Map<string, () => Promise<void>>();
    const missing = new Set<string>();

    for (const [path, source] of Object.entries(sources)) {
        const name = nameOf(path);

        if (loaded.has(name) || loaders.has(name)) {
            throw new Error(`${path} is the second component named ${name}. Rename one of them.`);
        }
        if (name !== path && isLoader(source)) {
            loaders.set(name, async () => {
                loaded.set(name, componentIn(await source(), name, path));
                loaders.delete(name);
            });
        } else {
            loaded.set(name, componentIn(source, name, path));
        }
    }

    return {
        find(name) {
            if (loaders.has(name)) {
                throw new Error(`${name} has not been loaded.`);
            }
            if (!loaded.has(name) && !missing.has(name)) {
                missing.add(name);
                console.warn(`Barebone: there is no component named ${name}, so it is not shown.`);
            }
            return loaded.get(name);
        },

        isLoaded: (name) => !loaders.has(name),

        async load(names) {
            await Promise.all(names.map(async (name) => loaders.get(name)?.()));
        },
    };
}

function nameOf(path: string): string {
    const [file = path, folder] = path.split("/").reverse();
    const name = file.split(".")[0] ?? file;
    return name === "index" && folder ? folder : name;
}

function componentIn(source: unknown, name: string, path: string): Component {
    if (isComponent(source)) {
        return source;
    }
    const exported = new Map<string, unknown>(Object.entries(source ?? {}));
    const component = [exported.get(name), exported.get("default")].find(isComponent);
    if (!component) {
        throw new Error(`${path} has no component. Export one named ${name}, or as the default.`);
    }
    return component;
}

function isLoader(value: unknown): value is () => Promise<unknown> {
    return typeof value === "function";
}

/** Components are functions, or objects when wrapped by the likes of `memo` and `lazy`. */
function isComponent(value: unknown): value is Component {
    return (
        typeof value === "function" ||
        (typeof value === "object" && value !== null && "$$typeof" in value)
    );
}
