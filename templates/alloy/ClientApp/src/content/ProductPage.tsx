import { editable } from "neoteric-barebone-react";
import type { PageProps, ProductPage as Page } from "../content";
import { Area, classNames } from "../parts/Area";
import { Content } from "../parts/Article";
import { Breadcrumbs, Layout } from "../parts/Layout";

export function ProductPage(page: PageProps<Page>) {
    const {
        name,
        mainContentArea,
        relatedContentArea,
        uniqueSellingPoints,
        pageImage,
        themes,
        ope,
    } = page;
    return (
        <Layout {...page}>
            <Breadcrumbs context={page.context} />
            <div className="row">
                <div className="col-12 col-md-8 col-lg-9">
                    <Content page={page} />
                    <div className="row" {...editable(ope, "MainContentArea")}>
                        <Area items={mainContentArea} />
                    </div>
                </div>
                <div className="col-12 col-md-4 col-lg-3 aside">
                    {pageImage && <img src={pageImage} alt="" {...editable(ope, "PageImage")} />}
                    <div className={classNames("block colorBox", ...themes)}>
                        <h2>{name}</h2>
                        <div {...editable(ope, "UniqueSellingPoints")}>
                            {uniqueSellingPoints.length > 0 && (
                                <ul>
                                    {uniqueSellingPoints.map((point, index) => (
                                        <li key={index}>{point}</li>
                                    ))}
                                </ul>
                            )}
                        </div>
                    </div>
                    <div {...editable(ope, "RelatedContentArea")}>
                        <Area items={relatedContentArea} aside />
                    </div>
                </div>
            </div>
        </Layout>
    );
}
