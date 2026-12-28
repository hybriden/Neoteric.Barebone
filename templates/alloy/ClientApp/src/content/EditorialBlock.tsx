import { editable, RichText } from "neoteric-barebone-react";
import type { EditorialBlock as Props } from "../content";

export function EditorialBlock({ mainBody, ope }: Props) {
    return (
        <div {...editable(ope, "MainBody")}>
            <RichText html={mainBody} />
        </div>
    );
}
