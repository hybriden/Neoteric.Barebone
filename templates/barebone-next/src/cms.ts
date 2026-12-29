import { config, getClient, initContentTypeRegistry } from "@optimizely/cms-sdk";
import { configureAdapter, ReactContextAdapter } from "@optimizely/cms-sdk/react/server";
import { contentTypesOf, createAdapter } from "neoteric-barebone-react/graph";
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

/** The page at an address, or nothing. Asks once for each request. */
export const getPage = cache(async (path: string) => {
    const [page] = await getClient().getContentByPath(path);
    return page && { title: String(page._metadata.displayName), ...(await adapter.toPage(page)) };
});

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
