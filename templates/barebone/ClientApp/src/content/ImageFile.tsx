import type { ImageFile as Props } from "../content";

export function ImageFile({ url }: Props) {
    return <img src={url ?? undefined} alt="" />;
}
