import type { VectorImageFile as Props } from "../content";

export function VectorImageFile({ url }: Props) {
    return <img src={url ?? undefined} alt="" className="image-file" />;
}
