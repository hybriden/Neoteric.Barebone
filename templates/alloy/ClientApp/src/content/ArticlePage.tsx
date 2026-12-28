import { Article, type ArticleProps } from "../parts/Article";

export function ArticlePage(page: ArticleProps) {
    return <Article page={page} plain />;
}
