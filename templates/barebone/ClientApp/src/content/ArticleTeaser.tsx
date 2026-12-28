import type { ArticleTeaser as Props } from "../content";

export function ArticleTeaser({ heading, intro, image, url }: Props) {
    return (
        <section>
            {image && <img src={image} alt="" />}
            <h2>
                <a href={url ?? undefined}>{heading}</a>
            </h2>
            <p>{intro}</p>
        </section>
    );
}
