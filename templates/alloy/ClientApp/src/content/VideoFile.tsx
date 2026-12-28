import type { VideoFile as Props } from "../content";

export function VideoFile({ url, previewImage }: Props) {
    return (
        <video controls poster={previewImage ?? undefined}>
            <source src={url ?? undefined} type="video/mp4" />
        </video>
    );
}
