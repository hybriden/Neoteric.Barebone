import { config, getClient, initContentTypeRegistry } from "@optimizely/cms-sdk";
import { configureAdapter, ReactContextAdapter } from "@optimizely/cms-sdk/react/server";
import { contentTypesOf, createAdapter } from "neoteric-barebone-react/graph";
import { redirect } from "next/navigation";
import { cache } from "react";
import { contentMap, type FromCode } from "./content";

const { GRAPH_KEY, GRAPH_URL, SITE_URL } = process.env;

config({
    apiKey: GRAPH_KEY ?? "",
    graphUrl: GRAPH_URL,
    platform: "paas",
    query: { host: SITE_URL },
    fragment: { richTextFormat: "html" },
});
initContentTypeRegistry(contentTypesOf(contentMap));
configureAdapter(new ReactContextAdapter()); // Keeps the previews of different editors apart.

/** What the C# code of the CMS site did. TypeScript says what is missing. */
const adapter = createAdapter<FromCode>(contentMap, {
    ArticleTeaser: ({ heading, mainIntro, image }) => ({ heading, intro: mainIntro, image }),
});

/** The page at an address, or nothing. Asks once for each request, and sends the visitor on from a shortcut. */
export const getPage = cache(async (path: string) => {
    const found = await findPage(path);
    if (found?.url.default && ["SHORTCUT", "EXTERNAL"].includes(found.url.type)) {
        redirect(found.url.default);
    }
    const locale = found?.fallbackForLocale ?? found?.locale;
    const page = found && (await getClient().getContent({ key: found.key, locale }));
    return page && { title: String(page._metadata.displayName), ...(await adapter.toPage(page)) };
});

const pagesAt = `query PagesAt($paths: [String]) {
    _Page(limit: 100, where: { _or: [
        { _metadata: { url: { hierarchical: { in: $paths } } } }
        { _metadata: { url: { default: { in: $paths } } } }
    ] }) { items { _metadata { key locale fallbackForLocale url { type base default hierarchical } } } }
}`;

/** A shortcut has the address of the page it leads to as well as its own, so that page is not the only one there. */
async function findPage(path: string) {
    const paths = [path, path.replace(/(?<=.)\/$/, "")];
    const answer: PagesAt = await getClient().request(pagesAt, { paths });
    const pages = answer._Page.items.map((page) => page._metadata);
    const here = pages.filter(({ url }) => !SITE_URL || url.base === SITE_URL);
    const isAtPath = ({ url }: PageAt) => paths.includes(url.hierarchical);
    return (
        here.find(isAtPath) ??
        // These have the other site as their base.
        pages.find((page) => page.url.type === "EXTERNAL" && isAtPath(page)) ??
        here.find(({ url }) => url.type === "SIMPLE")
    );
}

interface PageAt {
    key: string;
    locale: string;
    fallbackForLocale: string | null;
    url: { type: string; base: string; default: string; hierarchical: string };
}

interface PagesAt {
    _Page: { items: { _metadata: PageAt }[] };
}

/** What an editor is working on: a page, or a block by itself. The token in the address decides if they may see it. */
export async function getPreview({ key, ver, loc, ctx, preview_token }: Preview) {
    if (!key || !loc || !preview_token) {
        return undefined;
    }
    const client = getClient();
    return adapter.toPage(
        await client.getPreviewContent({ key, ver: ver ?? "", loc, ctx: ctx ?? "", preview_token }),
    );
}

/** What the CMS puts in the address of a preview. */
export interface Preview {
    key?: string;
    ver?: string;
    loc?: string;
    ctx?: string;
    preview_token?: string;
}
