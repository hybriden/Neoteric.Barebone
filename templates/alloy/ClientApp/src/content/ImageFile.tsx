import type { ImageFile as Props } from "../content";

export function ImageFile({ url, name, copyright }: Props) {
    return (
        <img
            src={url ?? undefined}
            alt={name}
            title={copyright ?? undefined}
            className="image-file"
        />
    );
}
