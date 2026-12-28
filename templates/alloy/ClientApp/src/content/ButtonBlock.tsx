import { editable } from "neoteric-barebone-react";
import type { ButtonBlock as Props } from "../content";

export function ButtonBlock({ buttonText, buttonLink, ope }: Props) {
    return (
        <a
            className="btn btn-primary"
            title={buttonText ?? undefined}
            href={buttonLink ?? undefined}
            {...editable(ope, "ButtonText")}
        >
            {buttonText || "Button Text"}
        </a>
    );
}
