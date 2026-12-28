import type { HeroBlock as Props } from "../content";

export function HeroBlock({ heading, text, image }: Props) {
    return (
        <section>
            {image && <img src={image} alt="" />}
            <h2>{heading}</h2>
            <p>{text}</p>
        </section>
    );
}
