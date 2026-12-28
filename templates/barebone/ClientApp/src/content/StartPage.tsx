import { ContentArea, editable } from "neoteric-barebone-react";
import type { StartPage as Props } from "../content";

export function StartPage({ heading, mainArea, ope }: Props) {
    return (
        <>
            <h1 {...editable(ope, "Heading")}>{heading}</h1>
            <div {...editable(ope, "MainArea")}>
                <ContentArea items={mainArea} />
            </div>
        </>
    );
}
