import { ContentItem } from "neoteric-barebone-react";
import type { ContentAreaItem } from "../content";

const columns: Record<string, string> = {
    full: "col-12",
    wide: "col-12 col-md-8",
    half: "col-12 col-sm-6",
    narrow: "col-12 col-sm-6 col-md-4",
};

/** What a component can know about where it is shown. */
export interface Placement {
    displayOption?: string;
    aside?: boolean;
}

type Props = {
    items: ContentAreaItem[];
    /** In the column beside the page, where there is less room. */
    aside?: boolean;
    /** Without columns and styles for each type, as on articles and landing pages. */
    plain?: boolean;
};

/** What an editor has put in a content area, in columns of the widths they have chosen. */
export function Area({ items, aside, plain }: Props) {
    return items.map((item, index) => (
        <div
            key={index}
            className={plain ? undefined : classNames("block", ...widthOf(item), typeClass(item))}
        >
            <ContentItem
                item={{
                    ...item,
                    content: { ...item.content, displayOption: item.displayOption, aside },
                }}
            />
        </div>
    ));
}

const widthOf = ({ displayOption }: ContentAreaItem) =>
    displayOption ? [displayOption, columns[displayOption]] : [];

function typeClass(item: ContentAreaItem) {
    return "pageType" in item.content
        ? `${item.content.pageType.toLowerCase()} teaserblock`
        : item.componentName.toLowerCase();
}

export const classNames = (...names: (string | false | undefined)[]) =>
    names.filter(Boolean).join(" ");
export const isWide = ({ displayOption }: Placement) =>
    displayOption === "full" || displayOption === "wide";
