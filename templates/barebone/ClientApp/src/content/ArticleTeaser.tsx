import type { ArticleTeaserProps } from "../content";

type Props = ArticleTeaserProps & { contentUrl: string | null };

export function ArticleTeaser({ heading, intro, image, contentUrl }: Props) {
    return (
        <section>
            {image && <img src={image} alt="" />}
            <h2>
                <a href={contentUrl ?? undefined}>{heading}</a>
            </h2>
            <p>{intro}</p>
        </section>
    );
}
