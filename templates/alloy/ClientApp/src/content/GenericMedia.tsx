import type { GenericMedia as Props } from "../content";

/** A file to download, such as a PDF. */
export function GenericMedia({ url, description }: Props) {
    return <a href={url ?? undefined}>{description || url?.split("/").pop()}</a>;
}
