import type { CompositionPart, ContentItemProps } from "./content.tsx";

// The part of `content.ts` that Barebone writes when the build has a `BareboneGraph`.

type Value =
    | "text"
    | "int"
    | "float"
    | "bool"
    | "date"
    | "html"
    | "url"
    | "reference"
    | "link"
    | "item"
    | "enum"
    | "block";

/** `[]` is for lists. `!` is for what has a value even when nobody has filled it in. */
type Kind = `${Value}${"" | "[]"}${"" | "!"}` | `area${"" | "!"}`;

/** The name in Graph and the kind of value, along with the names of an enum's values, or the type of a block. */
type Field = readonly [
    name: string,
    kind: Kind,
    detail?: string | Readonly<Record<string, string>>,
];

interface TypeMap {
    readonly kind:
        | "page"
        | "experience"
        | "section"
        | "block"
        | "image"
        | "video"
        | "media"
        | "other";
    readonly component: string;
    readonly teaser?: string;
    /** How many of the props C# code makes, if any. */
    readonly code?: "some" | "all";
    readonly teaserCode?: "some" | "all";
    readonly fields: Readonly<Record<string, Field>>;
}

/** Where the props are in Optimizely Graph. Barebone writes it as `contentMap`, next to the types. */
export interface ContentMap {
    readonly omitNulls: boolean;
    readonly types: Readonly<Record<string, TypeMap>>;
}

type Props = Record<string, unknown>;

/** What was found in Graph, for when the props are not enough. */
export type GraphItem = Readonly<Props>;

/** One function for each entry in `FromCode`: it gets the content, and returns the props that only the C# code knew. */
export type Code<TFromCode> = {
    readonly [Name in keyof TFromCode]: TFromCode[Name] extends { content: infer C; props: infer P }
        ? (content: C, item: GraphItem) => P | Promise<P>
        : never;
};

/** A page, ready for the component by that name. */
export interface Page {
    componentName: string;
    props: object;
}

export interface Adapter {
    /** Turns a page from Graph into the props Barebone would have given its component. */
    toPage(item: unknown): Promise<Page>;
    /** The same for a list of content, such as a search result. Pages become teasers, as in a content area. */
    toItems(items: readonly unknown[]): Promise<ContentItemProps[]>;
}

/**
 * Turns content from Optimizely Graph into the props Barebone makes in the site, so that the same components can show it.
 *
 * @param map The `contentMap` in `content.ts`.
 * @param code What the C# code did. TypeScript says which functions are missing.
 *
 * @example
 * const adapter = createAdapter<FromCode>(contentMap, {
 *     ArticlePage: ({ mainBody }) => ({ readingTime: minutesToRead(mainBody) }),
 * });
 */
export function createAdapter<TFromCode extends object>(
    map: ContentMap,
    code: Code<TFromCode>,
): Adapter {
    const conversion = new Conversion(map, new Map<string, unknown>(Object.entries(code)));
    return {
        toPage: async (item) => conversion.toPage(item),
        toItems: async (items) => conversion.toItems(items),
    };
}

/** Whose props are being made. */
interface Place {
    /** What goes before the names of its properties for an editor to find them, or `undefined` where they cannot be edited. */
    editPath?: string;
    asTeaser?: boolean;
    /** Whether it is the page itself, which is shown even if some of its props cannot be made. */
    asPage?: boolean;
    inComposition?: boolean;
    /** The keys of the content it is in, to stop at content that is in itself. */
    inside: readonly string[];
}

class Conversion {
    readonly #map: ContentMap;
    readonly #code: ReadonlyMap<string, unknown>;

    constructor(map: ContentMap, code: ReadonlyMap<string, unknown>) {
        this.#map = map;
        this.#code = code;
    }

    async toPage(value: unknown): Promise<Page> {
        const item = objectOf(value);
        const type = this.#typeOf(item);
        if (!type) {
            throw new Error(
                `${nameOf(item)} is not in the content map. Build the site to update it.`,
            );
        }

        const isEdited = objectOf(item["__context"])["edit"] === true;
        const props = await this.#propsOf(type, item, {
            inside: keysOf(item),
            asPage: true,
            ...(isEdited && { editPath: "" }),
        });
        const { url, locale } = objectOf(item["_metadata"]);
        const context = await this.#tryRun("PageContext", { url: urlOf(url), locale }, item);
        return { componentName: type.component, props: { ...props, context } };
    }

    async toItems(value: unknown, inside: readonly string[] = []): Promise<ContentItemProps[]> {
        const items = await Promise.all(
            listOf(value).map(async (item) => this.#tryItem(item, { inside })),
        );
        return items.filter((item) => item !== null);
    }

    /** Leaves out what fails, as Barebone does, so that the rest of the page is still there. */
    async #tryItem(value: unknown, place: Place): Promise<ContentItemProps | null> {
        const item = objectOf(value);
        const type = this.#typeOf(item);
        if (!type) {
            // Nothing at all is content the visitor may not see.
            if (nameOf(item)) {
                console.warn(
                    `Barebone: ${nameOf(item)} is not in the content map, so it is not shown.`,
                );
            }
            return null;
        }
        const keys = keysOf(item);
        if (keys.some((key) => place.inside.includes(key))) {
            return null;
        }

        try {
            return await this.#itemOf(type, item, {
                ...place,
                inside: [...place.inside, ...keys],
            });
        } catch (error) {
            console.error(
                `Barebone: ${nameOf(item)} could not be converted, so it is not shown.`,
                error,
            );
            return null;
        }
    }

    /** A block that fails leaves its property empty, or a list without it. */
    async #tryProps(type: TypeMap, item: GraphItem, place: Place): Promise<Props | null> {
        try {
            return await this.#propsOf(type, item, place);
        } catch (error) {
            console.error(
                `Barebone: ${type.component} could not be converted, so it is not shown.`,
                error,
            );
            return null;
        }
    }

    async #itemOf(type: TypeMap, item: GraphItem, place: Place): Promise<ContentItemProps> {
        const { displayOption, url } = objectOf(item["_metadata"]);
        const isPage = type.teaser !== undefined;
        return {
            componentName: type.teaser ?? type.component,
            ...(typeof displayOption === "string" && displayOption && { displayOption }),
            ...(isPage && { contentUrl: urlOf(url) }),
            content: await this.#propsOf(type, item, { ...place, asTeaser: isPage }),
        };
    }

    async #propsOf(type: TypeMap, item: GraphItem, place: Place): Promise<Props> {
        const fields = await Promise.all(
            Object.entries(type.fields).map(
                async ([prop, field]) => [prop, await this.#read(field, item, place)] as const,
            ),
        );
        const standard = this.#omitNulls(await this.#standardProps(type, item, place));
        // A property of the type's own goes before a standard one by the same name, also when it is empty.
        const content: Props = {
            ...Object.fromEntries(
                Object.entries(standard).filter(([prop]) => !(prop in type.fields)),
            ),
            ...this.#omitNulls(Object.fromEntries(fields)),
        };

        const component = place.asTeaser ? (type.teaser ?? type.component) : type.component;
        const code = place.asTeaser ? type.teaserCode : type.code;
        // Another type can have the same component, and its function knows nothing of this one.
        const made = code ? this.#omitNulls(await this.#make(component, content, item, place)) : {};
        if (place.asTeaser && code === "all") {
            return made;
        }

        if (place.asTeaser) {
            for (const [prop, [, kind]] of Object.entries(type.fields)) {
                if (kind.startsWith("area")) {
                    delete content[prop];
                }
            }
        }
        return {
            ...(code === "all" ? standard : content),
            ...made,
            ...(place.editPath !== undefined && {
                ope: Object.values(type.fields).map(([name]) => `${place.editPath}${name}`),
            }),
        };
    }

    /** What the CMS knows about every page or file. */
    async #standardProps(type: TypeMap, item: GraphItem, place: Place): Promise<Props> {
        const { key, container, locale, published, lastModified, url } = objectOf(
            item["_metadata"],
        );
        switch (type.kind) {
            case "page":
            case "experience":
                return {
                    ...(type.kind === "experience" &&
                        !place.asTeaser && {
                            composition: await this.#compositionOf(item["composition"], place),
                        }),
                    locale: locale ?? "",
                    contentLink: key ?? "",
                    parentLink: container ?? "",
                    startPublish: dateOf(published),
                    changed: dateOf(lastModified),
                };
            case "section":
                // One that is part of an experience has its nodes there.
                return {
                    composition: place.inComposition
                        ? null
                        : await this.#compositionOf(item["composition"], place),
                };
            case "image":
            case "video":
            case "media":
                return { locale: locale ?? "", url: urlOf(url) };
            case "block":
            case "other":
                return {};
        }
    }

    async #compositionOf(value: unknown, place: Place): Promise<CompositionPart | null> {
        const node = objectOf(value);
        if (!textOf(node["nodeType"])) {
            return null;
        }

        const nodes = await Promise.all(
            listOf(node["nodes"]).map(async (child) => this.#compositionOf(child, place)),
        );
        const settings = listOf(node["displaySettings"]).map((setting) => {
            const { key, value: chosen } = objectOf(setting);
            return [textOf(key) ?? "", textOf(chosen) ?? ""] as const;
        });
        const part = {
            key: textOf(node["key"]),
            nodeType: textOf(node["nodeType"]) ?? "",
            layoutType: textOf(node["layoutType"]),
            name: textOf(node["displayName"]),
            displayTemplateKey: textOf(node["displayTemplateKey"]),
            displaySettings: Object.fromEntries(settings),
            // Editors find these by the key of the part, and then the name of the property.
            item: node["component"]
                ? await this.#tryItem(node["component"], {
                      inside: place.inside,
                      inComposition: true,
                      ...(place.editPath !== undefined && { editPath: "" }),
                  })
                : null,
            nodes: nodes.filter((child) => child !== null),
        };
        // A component the visitor may not see, or that failed.
        return part.nodeType === "component" && !part.item ? null : part;
    }

    async #read([name, kind, detail]: Field, item: GraphItem, place: Place): Promise<unknown> {
        const value = item[name];
        const required = kind.endsWith("!");
        const type = required ? kind.slice(0, -1) : kind;
        if (type === "area") {
            return this.toItems(value, place.inside);
        }
        if (type.endsWith("[]")) {
            const values = await Promise.all(
                listOf(value).map(async (element) =>
                    this.#convert(type.slice(0, -2), element, detail, { inside: place.inside }),
                ),
            );
            return values.filter((element) => element !== null);
        }

        const nested = {
            inside: place.inside,
            ...(place.editPath !== undefined && { editPath: `${place.editPath}${name}.` }),
        };
        return this.#convert(type, value ?? (required ? emptyValues[type] : null), detail, nested);
    }

    async #convert(type: string, value: unknown, detail: Field[2], place: Place): Promise<unknown> {
        if (value === null || value === undefined) {
            return null;
        }
        switch (type) {
            case "date":
                return dateOf(value);
            case "html":
                return textOf(objectOf(value)["html"]) || null;
            case "url":
                return urlOf(value);
            case "reference":
                return urlOf(objectOf(value)["url"]);
            case "link":
                return this.#linkOf(objectOf(value));
            case "enum":
                return enumOf(value, detail);
            case "item":
                return this.#tryItem(value, { inside: place.inside });
            case "block": {
                const block = this.#map.types[textOf(detail) ?? ""];
                return block ? this.#tryProps(block, objectOf(value), place) : null;
            }
            default:
                return value;
        }
    }

    async #run(component: string, content: Props, item: GraphItem): Promise<unknown> {
        const make = this.#code.get(component);
        return isFunction(make) ? make(content, item) : undefined;
    }

    async #make(component: string, content: Props, item: GraphItem, place: Place): Promise<Props> {
        const made = place.asPage
            ? this.#tryRun(component, content, item)
            : this.#run(component, content, item);
        return objectOf(await made);
    }

    /** A page without some of its props beats no page. */
    async #tryRun(component: string, content: Props, item: GraphItem): Promise<unknown> {
        try {
            return await this.#run(component, content, item);
        } catch (error) {
            console.error(
                `Barebone: The function for ${component} failed, so the page is shown without what it makes.`,
                error,
            );
            return null;
        }
    }

    #linkOf({ url, text, title, target }: GraphItem): Props | null {
        const href = urlOf(url);
        return href === null
            ? null
            : this.#omitNulls({
                  href,
                  text: textOf(text),
                  title: textOf(title),
                  target: textOf(target),
              });
    }

    #typeOf(item: GraphItem): TypeMap | undefined {
        const name = nameOf(item);
        return Object.hasOwn(this.#map.types, name) ? this.#map.types[name] : undefined;
    }

    #omitNulls(props: Props): Props {
        return this.#map.omitNulls
            ? Object.fromEntries(Object.entries(props).filter(([, value]) => value !== null))
            : props;
    }
}

/** What C# has for a property nobody has filled in. */
const emptyValues: Readonly<Record<string, unknown>> = {
    int: 0,
    float: 0,
    bool: false,
    enum: 0,
    date: "0001-01-01T00:00:00",
    block: {},
};

function isFunction(value: unknown): value is (content: Props, item: GraphItem) => unknown {
    return typeof value === "function";
}

function isObject(value: unknown): value is GraphItem {
    return typeof value === "object" && value !== null;
}

function objectOf(value: unknown): GraphItem {
    return isObject(value) ? value : {};
}

function listOf(value: unknown): readonly unknown[] {
    return Array.isArray(value) ? value : [];
}

function textOf(value: unknown): string | null {
    return typeof value === "string" ? value : null;
}

function nameOf(item: GraphItem): string {
    return textOf(item["__typename"]) ?? "";
}

function keysOf(item: GraphItem): readonly string[] {
    const key = textOf(objectOf(item["_metadata"])["key"]);
    return key ? [key] : [];
}

function urlOf(value: unknown): string | null {
    return textOf(objectOf(value)["default"]) || null;
}

/** Written the way .NET does, without zeros at the end. */
function dateOf(value: unknown): string | null {
    return (
        textOf(value)
            ?.replace(/(\.\d*?)0+(?=\D|$)/, "$1")
            .replace(/\.(?=\D|$)/, "") ?? null
    );
}

function enumOf(value: unknown, names: Field[2]): string | null {
    const number = typeof value === "number" ? `${value}` : textOf(value);
    return number !== null && typeof names === "object" ? (names[number] ?? number) : null;
}

/** The content types as `initContentTypeRegistry` in `@optimizely/cms-sdk` wants them, so that nothing has to be pulled from the CMS. */
export function contentTypesOf(map: ContentMap): SdkContentType[] {
    return Object.entries(map.types)
        .filter(([, type]) => type.kind !== "other")
        .map(([key, type]) => ({
            key,
            displayName: key,
            baseType: baseTypes[type.kind],
            ...(type.kind === "block" && {
                compositionBehaviors: ["sectionEnabled" as const, "elementEnabled" as const],
            }),
            properties: Object.fromEntries(
                Object.values(type.fields).map(([name, kind, detail]) => [
                    name,
                    propertyOf(kind, detail),
                ]),
            ),
        }));
}

type SdkValue =
    | {
          type:
              | "string"
              | "integer"
              | "float"
              | "boolean"
              | "dateTime"
              | "richText"
              | "url"
              | "link";
      }
    | { type: "content"; restrictedTypes: string[] }
    | { type: "contentReference"; restrictedTypes: string[] }
    | { type: "component"; contentType: SdkBlock };

interface SdkBlock {
    key: string;
    displayName: string;
    baseType: "_component";
}

interface SdkContentType {
    key: string;
    displayName: string;
    baseType: (typeof baseTypes)[TypeMap["kind"]];
    compositionBehaviors?: ("sectionEnabled" | "elementEnabled")[];
    properties: Record<string, SdkValue | { type: "array"; items: SdkValue }>;
}

const baseTypes = {
    page: "_page",
    experience: "_experience",
    section: "_section",
    block: "_component",
    image: "_image",
    video: "_video",
    media: "_media",
    other: "_component",
} as const satisfies Readonly<Record<TypeMap["kind"], string>>;

const values = {
    text: { type: "string" },
    int: { type: "integer" },
    float: { type: "float" },
    bool: { type: "boolean" },
    date: { type: "dateTime" },
    html: { type: "richText" },
    url: { type: "url" },
    link: { type: "link" },
    enum: { type: "integer" },
    item: { type: "content", restrictedTypes: [] },
    // The address is all it takes, not the file as well.
    reference: { type: "contentReference", restrictedTypes: ["_image", "_video", "_media"] },
} satisfies Readonly<Record<Exclude<Value, "block">, SdkValue>>;

function propertyOf(kind: Kind, detail: Field[2]): SdkContentType["properties"][string] {
    const isList = kind.includes("[]") || kind.startsWith("area");
    const type = kind.replace(/[[\]!]/g, "").replace("area", "item");
    const key = typeof detail === "string" ? detail : "";
    const value: SdkValue = isValue(type)
        ? values[type]
        : { type: "component", contentType: { key, displayName: key, baseType: "_component" } };
    return isList ? { type: "array", items: value } : value;
}

function isValue(type: string): type is keyof typeof values {
    return type in values;
}
