import { editable, RichText } from "neoteric-barebone-react";
import type { ReactNode } from "react";
import type { PageProps, StandardPage } from "../content";
import { Area } from "./Area";
import { Layout, WithSubMenu } from "./Layout";

export type ArticleProps = PageProps<StandardPage>;

/** A page with a heading, text and blocks, beside the menu. */
export function Article({
    page,
    plain,
    children,
}: {
    page: ArticleProps;
    plain?: boolean;
    children?: ReactNode;
}) {
    return (
        <Layout {...page}>
            <WithSubMenu context={page.context}>
                <Content page={page}>{children}</Content>
                <div className="row" {...editable(page.ope, "MainContentArea")}>
                    <Area items={page.mainContentArea} plain={plain} />
                </div>
            </WithSubMenu>
        </Layout>
    );
}

/** The heading, the introduction and the text. */
export function Content({ page, children }: { page: ArticleProps; children?: ReactNode }) {
    const { name, metaDescription, mainBody, ope } = page;
    return (
        <div className="content">
            <h1 data-epi-edit={ope && "PageName"}>{name}</h1>
            <p className="lead" {...editable(ope, "MetaDescription")}>
                {metaDescription}
            </p>
            <div className="clearfix" {...editable(ope, "MainBody")}>
                <RichText html={mainBody} />
            </div>
            {children}
        </div>
    );
}
