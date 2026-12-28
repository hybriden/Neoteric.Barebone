import { editable } from "neoteric-barebone-react";
import type { PageProps, StartPage as Page } from "../content";
import { Area } from "../parts/Area";
import { Layout } from "../parts/Layout";

export function StartPage(page: PageProps<Page>) {
    return (
        <Layout {...page}>
            <div className="start">
                <div className="row" {...editable(page.ope, "MainContentArea")}>
                    <Area items={page.mainContentArea} />
                </div>
            </div>
        </Layout>
    );
}
