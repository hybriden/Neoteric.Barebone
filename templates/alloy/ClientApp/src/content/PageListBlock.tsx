import { editable } from "neoteric-barebone-react";
import type { PageListBlock as Props } from "../content";
import { classNames, type Placement } from "../parts/Area";

export function PageListBlock({ heading, pages, includePublishDate, includeIntroduction, aside, ope }: Props & Placement) {
    return (
        <>
            <h2 {...editable(ope, "Heading")}>{heading}</h2>
            {pages.map((page) => {
                const date = includePublishDate && page.published && <p className="small date">{page.published}</p>;
                return aside ? (
                    <div key={page.url} className={classNames("listResult", ...page.themes)}>
                        <h3>
                            <a href={page.url ?? undefined}>{page.name}</a>
                        </h3>
                        {date}
                        {includeIntroduction && <p>{page.text}</p>}
                    </div>
                ) : (
                    <div key={page.url} className={classNames("archive-item", ...page.themes)}>
                        <a href={page.url ?? undefined}>
                            <div className="row">
                                <div className="col-4">{page.image ? <img src={page.image} alt={page.name} /> : <div className="placeholder" />}</div>
                                <div className="col-8 col-xl-6">
                                    <h3>{page.name}</h3>
                                    {date}
                                    {includeIntroduction && <p>{page.text}</p>}
                                </div>
                            </div>
                        </a>
                    </div>
                );
            })}
        </>
    );
}
