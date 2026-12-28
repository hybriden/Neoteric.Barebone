import { editable } from "neoteric-barebone-react";
import type { LandingPage as Page, PageProps } from "../content";
import { Area } from "../parts/Area";
import { Layout } from "../parts/Layout";

export function LandingPage(page: PageProps<Page>) {
    return (
        <Layout {...page}>
            <div className="campaign-wrapper">
                <div className="row" {...editable(page.ope, "MainContentArea")}>
                    <Area items={page.mainContentArea} plain />
                </div>
            </div>
        </Layout>
    );
}
