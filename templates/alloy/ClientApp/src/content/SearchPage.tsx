import { editable } from "neoteric-barebone-react";
import type { PageProps, SearchPage as Page } from "../content";
import { Area } from "../parts/Area";
import { Breadcrumbs, Layout } from "../parts/Layout";

export function SearchPage(page: PageProps<Page>) {
    const { form, relatedContentArea, ope } = page;
    return (
        <Layout {...page}>
            <Breadcrumbs context={page.context} />
            <div className="row">
                <div className="col-12 col-md-8 col-lg-9">
                    <form>
                        <input
                            type="search"
                            name="q"
                            defaultValue={form.query ?? ""}
                            aria-label={form.button}
                        />{" "}
                        {/* Remove "disabled" when you have a search service. See SearchFormOfPage. */}
                        <button className="btn btn-primary" disabled>
                            {form.button}
                        </button>
                    </form>
                    {ope && <p className="alert alert-info mt-3">{form.message}</p>}
                </div>
                <div
                    className="col-12 col-md-4 col-lg-3 aside"
                    {...editable(ope, "RelatedContentArea")}
                >
                    <Area items={relatedContentArea} aside />
                </div>
            </div>
        </Layout>
    );
}
