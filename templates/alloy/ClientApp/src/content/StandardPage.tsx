import { Article, type ArticleProps } from "../parts/Article";

export function StandardPage(page: ArticleProps) {
    return <Article page={page} />;
}
