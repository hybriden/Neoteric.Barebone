import { editable } from "neoteric-barebone-react";
import type { NewsPage as Page, PageProps } from "../content";
import { Article } from "../parts/Article";
import { PageListBlock } from "./PageListBlock";

export function NewsPage(page: PageProps<Page>) {
    return (
        <Article page={page} plain>
            <div {...editable(page.ope, "NewsList")}>
                {page.newsList && <PageListBlock {...page.newsList} />}
            </div>
        </Article>
    );
}
