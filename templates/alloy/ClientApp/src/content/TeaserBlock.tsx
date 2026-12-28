import { editable } from "neoteric-barebone-react";
import type { TeaserBlock as Props } from "../content";
import { isWide, type Placement } from "../parts/Area";
import { MaybeLink } from "../parts/MaybeLink";

export function TeaserBlock({ heading, text, image, link, ope, ...placement }: Props & Placement) {
    const words = (
        <>
            <h2 {...editable(ope, "Heading")}>{heading}</h2>
            <p {...editable(ope, "Text")}>{text}</p>
        </>
    );

    return isWide(placement) ? (
        <div className="row align-items-center">
            <div className="col-sm-12 col-lg-6" {...editable(ope, "Image")}>
                <img className="pb-3 pb-lg-0" src={image ?? undefined} alt="" />
            </div>
            <div className="col-sm-12 col-lg-6 text-lg-start">
                <MaybeLink href={link} title={heading}>
                    {words}
                </MaybeLink>
            </div>
        </div>
    ) : (
        <div>
            <MaybeLink href={link} title={heading}>
                <div className="img-wrapper mb-3" {...editable(ope, "Image")}>
                    <img src={image ?? undefined} alt="" />
                </div>
                {words}
            </MaybeLink>
        </div>
    );
}
