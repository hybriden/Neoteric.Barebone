import { editable } from "neoteric-barebone-react";
import type { JumbotronBlock as Props } from "../content";

export function JumbotronBlock({ image, heading, subHeading, buttonText, buttonLink, ope }: Props) {
    return (
        <div style={{ backgroundImage: image ? `url(${JSON.stringify(image)})` : undefined }}>
            <div className="jumbotron-dimmer" />
            <div className="jumbotron-inner">
                <h1 className="display-5 mb-4" {...editable(ope, "Heading")}>
                    {heading}
                </h1>
                <p className="lead mb-5" {...editable(ope, "SubHeading")}>
                    {subHeading}
                </p>
                <a
                    className="btn btn-primary btn-lg"
                    href={buttonLink ?? undefined}
                    id="jumboLink"
                    {...editable(ope, "ButtonText")}
                >
                    {buttonText}
                </a>
            </div>
        </div>
    );
}
