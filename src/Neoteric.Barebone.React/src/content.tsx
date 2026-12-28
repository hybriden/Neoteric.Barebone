import parse, { Element } from "html-react-parser";
import type { ComponentType, ReactNode } from "react";
import { Named, parseProps } from "./view.tsx";

// The generated types are more precise than these, and fit them.

/** An item in a content area. */
export interface ContentItemProps {
    componentName: string;
    content: object;
    /** The URL of a page. Its component gets it as well. */
    contentUrl?: string | null;
}

/** A part of a Visual Builder experience. */
export interface CompositionPart {
    key: string | null;
    nodeType: string;
    displayTemplateKey: string | null;
    displaySettings: Record<string, string>;
    item: ContentItemProps | null;
    nodes: CompositionPart[];
}

/** Shows one item, for when you want something around each. Otherwise, use `ContentArea`. */
export function ContentItem({ item }: { item: ContentItemProps }) {
    const { componentName, content, contentUrl } = item;
    return (
        <Named
            name={componentName}
            props={contentUrl === undefined ? content : { ...content, contentUrl }}
        />
    );
}

/** Shows everything in a content area. */
export function ContentArea({ items }: { items: readonly ContentItemProps[] }) {
    // The same block can be there twice, and the order never changes while the page is shown.
    return items.map((item, index) => <ContentItem key={index} item={item} />);
}

/** Shows rich text, including the blocks in it. */
export function RichText({ html }: { html: string | null | undefined }) {
    return html ? parse(html, { replace: replaceIsland }) : null;
}

function replaceIsland(node: unknown) {
    if (!(node instanceof Element) || node.name !== "component-island") {
        return undefined;
    }
    return (
        <Named
            name={node.attribs["data-component"] ?? ""}
            props={parseProps(node.attribs["data-props"])}
        />
    );
}

export type Layout = ComponentType<{ node: CompositionPart; children: ReactNode }>;

/**
 * Shows what an editor has put together in Visual Builder. A section's component gets what is in the section as `children`.
 *
 * @param props.layout What goes around each part, for example to use its display settings. A `div` with the kind of part as
 * its class, by default. Your own must set `data-epi-block-id` to `node.key`, or editors cannot select the part.
 */
export function Composition({
    node,
    layout: Around = Part,
}: {
    node: CompositionPart;
    layout?: Layout;
}) {
    const children = node.nodes.map((child, index) => (
        <Composition key={child.key ?? index} node={child} layout={Around} />
    ));

    return (
        <Around node={node}>
            {node.item ? (
                <Named name={node.item.componentName} props={{ ...node.item.content, children }} />
            ) : (
                children
            )}
        </Around>
    );
}

function Part({ node, children }: { node: CompositionPart; children: ReactNode }) {
    return (
        <div className={node.nodeType} data-epi-block-id={node.key}>
            {children}
        </div>
    );
}

/**
 * Lets editors click an element to edit the property it shows. Does nothing for visitors, nor in a block that has to be opened to be
 * edited, such as one in a content area.
 *
 * @example
 * <h1 {...editable(ope, "Heading")}>{heading}</h1>
 */
export function editable(
    ope: readonly string[] | undefined,
    property: string,
): { "data-epi-edit"?: string } {
    // For a block that is a property itself, the names begin with that: "Teaser.Heading".
    const name = ope?.find((name) => name === property || name.endsWith(`.${property}`));
    return name ? { "data-epi-edit": name } : {};
}
