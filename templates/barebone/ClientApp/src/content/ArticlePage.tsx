import { ContentArea, editable, RichText } from "neoteric-barebone-react";
import type { ArticlePage as Props } from "../content";

export function ArticlePage({ heading, mainIntro, image, mainBody, mainArea, ope }: Props) {
    return (
        <article>
            <h1 {...editable(ope, "Heading")}>{heading}</h1>
            <p {...editable(ope, "MainIntro")}>{mainIntro}</p>
            {image && <img src={image} alt="" {...editable(ope, "Image")} />}
            <div {...editable(ope, "MainBody")}>
                <RichText html={mainBody} />
            </div>
            <div {...editable(ope, "MainArea")}>
                <ContentArea items={mainArea} />
            </div>
        </article>
    );
}
