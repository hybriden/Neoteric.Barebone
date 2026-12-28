import type { PageTeaserProps } from "../content";
import { isWide, type Placement } from "../parts/Area";
import { MaybeLink } from "../parts/MaybeLink";

type Props = PageTeaserProps & Placement & { contentUrl: string | null };

export function PageTeaser({
    name,
    text,
    image,
    hasTemplate,
    target,
    contentUrl,
    ...placement
}: Props) {
    const href = hasTemplate ? contentUrl : null;
    const words = (
        <>
            <h2>{name}</h2>
            <p>{text}</p>
        </>
    );

    return isWide(placement) ? (
        <div>
            <div className="row align-items-center">
                <div className="col-sm-12 col-lg-6">
                    <img className="pb-3 pb-lg-0" src={image ?? undefined} alt="" />
                </div>
                <div className="col-sm-12 col-lg-6">
                    <MaybeLink href={href} title={name} target={target}>
                        {words}
                    </MaybeLink>
                </div>
            </div>
        </div>
    ) : (
        <div>
            <MaybeLink href={href} title={name} target={target}>
                <div className="img-wrapper mb-3">{image && <img src={image} alt="" />}</div>
                {words}
            </MaybeLink>
        </div>
    );
}
