import assert from "node:assert/strict";
import { mock, test } from "node:test";
import { initContentTypeRegistry } from "@optimizely/cms-sdk";
import { type ContentMap, contentTypesOf, createAdapter } from "neoteric-barebone-react/graph";

const map = {
    omitNulls: false,
    types: {
        ArticlePage: {
            kind: "page",
            component: "ArticlePage",
            teaser: "ArticleTeaser",
            teaserCode: "some",
            fields: {
                heading: ["Heading", "text"],
                seoTitle: ["MetaTitle", "text"],
                count: ["Count", "int!"],
                rating: ["Rating", "float"],
                visible: ["Visible", "bool!"],
                when: ["When", "date"],
                theme: ["Theme", "enum!", { "0": "Light", "1": "Dark" }],
                body: ["Body", "html"],
                image: ["Image", "reference"],
                more: ["More", "url"],
                links: ["Links", "link[]!"],
                hero: ["Hero", "block!", "HeroBlock"],
                heroes: ["Heroes", "block[]!", "HeroBlock"],
                area: ["Area", "area!"],
            },
        },
        EventPage: {
            kind: "page",
            component: "EventPage",
            teaser: "EventTeaser",
            code: "all",
            teaserCode: "all",
            fields: { heading: ["Heading", "text"] },
        },
        HeroBlock: {
            kind: "block",
            component: "HeroBlock",
            code: "some",
            fields: { title: ["Title", "text"], area: ["Area", "area!"] },
        },
        ImageFile: { kind: "image", component: "ImageFile", fields: {} },
        GridSection: {
            kind: "section",
            component: "GridSection",
            fields: { theme: ["Theme", "text"] },
        },
        Landing: {
            kind: "experience",
            component: "Landing",
            teaser: "LandingTeaser",
            fields: { heading: ["Heading", "text"] },
        },
    },
} as const satisfies ContentMap;

interface FromCode {
    EventPage: {
        content: { heading: string | null; contentLink: string };
        props: { title: string };
    };
    EventTeaser: { content: { heading: string | null }; props: { title: string } };
    ArticleTeaser: { content: { area: object[] }; props: { items: number } };
    PageContext: { content: { url: string | null; locale: string }; props: { home: string } };
}

const adapter = createAdapter<FromCode>(map, {
    EventPage: ({ heading, contentLink }) => ({ title: `${heading} ${contentLink}` }),
    EventTeaser: async ({ heading }) => ({ title: `Teaser ${heading}` }),
    ArticleTeaser: ({ area }) => ({ items: area.length }),
    PageContext: ({ url, locale }) => ({ home: `${locale}:${url}` }),
});

const metadata = (key: string, more: object = {}) => ({
    key,
    container: "parent",
    locale: "en",
    published: "2026-01-02T03:04:05.120Z",
    lastModified: "2026-01-02T03:04:05.000Z",
    url: { default: `/en/${key}/` },
    ...more,
});
const standard = (key: string) => ({
    locale: "en",
    contentLink: key,
    parentLink: "parent",
    startPublish: "2026-01-02T03:04:05.12Z",
    changed: "2026-01-02T03:04:05Z",
});
const hero = (title: string, more: object = {}) => ({
    __typename: "HeroBlock",
    Title: title,
    ...more,
});
const article = (key: string, more: object = {}) => ({
    __typename: "ArticlePage",
    _metadata: metadata(key),
    ...more,
});

const emptyArticle = {
    heading: null,
    seoTitle: null,
    count: 0,
    rating: null,
    visible: false,
    when: null,
    theme: "Light",
    body: null,
    image: null,
    more: null,
    links: [],
    hero: { title: null, area: [] },
    heroes: [],
};

test("a page gets the props C# would have given it", async () => {
    const page = await adapter.toPage(
        article("a", {
            Heading: "Hi",
            MetaTitle: "Title",
            Count: 3,
            Rating: 1.5,
            Visible: true,
            When: "2026-05-17T12:00:00.100Z",
            Theme: 1,
            Body: { html: "<p>x</p>" },
            Image: { key: "i", url: { default: "/i.png" } },
            More: { default: "/more/" },
            Links: [
                { text: "A", title: null, target: "_blank", url: { default: "/a/" } },
                { text: "Hidden", url: { default: null } },
            ],
            Hero: { __typename: "HeroBlockProperty", Title: "Local" },
            Heroes: [{ Title: "One" }, { Title: "Two" }],
            Area: [
                hero("Shared", { _metadata: { key: "h", displayOption: "wide" } }),
                { __typename: "ImageFile", _metadata: metadata("img", { locale: null }) },
                null,
            ],
        }),
    );

    assert.deepEqual(page, {
        componentName: "ArticlePage",
        props: {
            heading: "Hi",
            seoTitle: "Title",
            count: 3,
            rating: 1.5,
            visible: true,
            when: "2026-05-17T12:00:00.1Z",
            theme: "Dark",
            body: "<p>x</p>",
            image: "/i.png",
            more: "/more/",
            links: [{ href: "/a/", text: "A", title: null, target: "_blank" }],
            hero: { title: "Local", area: [] },
            heroes: [
                { title: "One", area: [] },
                { title: "Two", area: [] },
            ],
            area: [
                {
                    componentName: "HeroBlock",
                    displayOption: "wide",
                    content: { title: "Shared", area: [] },
                },
                { componentName: "ImageFile", content: { locale: "", url: "/en/img/" } },
            ],
            ...standard("a"),
            context: { home: "en:/en/a/" },
        },
    });
});

test("what nobody has filled in is what it is in C#", async () => {
    const { props } = await adapter.toPage(article("a"));
    assert.deepEqual(props, {
        ...emptyArticle,
        area: [],
        ...standard("a"),
        context: { home: "en:/en/a/" },
    });
});

test("nulls are left out when the site leaves them out", async () => {
    const { props } = await createAdapter<object>({ ...map, omitNulls: true }, {}).toPage(
        article("a"),
    );
    assert.equal("heading" in props, false);
    assert.equal("count" in props, true);
});

test("a page in a content area is a teaser, without content areas of its own", async () => {
    const page = article("b", { Heading: "B", Area: [hero("x"), hero("y")] });

    assert.deepEqual(await adapter.toItems([page]), [
        {
            componentName: "ArticleTeaser",
            contentUrl: "/en/b/",
            content: { ...emptyArticle, heading: "B", ...standard("b"), items: 2 },
        },
    ]);
});

test("a model replaces the properties, and a teaser model everything", async () => {
    const event = { __typename: "EventPage", _metadata: metadata("e"), Heading: "Party" };

    assert.deepEqual(await adapter.toPage(event), {
        componentName: "EventPage",
        props: { ...standard("e"), title: "Party e", context: { home: "en:/en/e/" } },
    });
    assert.deepEqual(await adapter.toItems([event]), [
        { componentName: "EventTeaser", contentUrl: "/en/e/", content: { title: "Teaser Party" } },
    ]);
});

test("content that is in itself, unknown or broken is left out, and the rest is still there", async () => {
    const warn = mock.method(console, "warn", () => undefined);
    const error = mock.method(console, "error", () => undefined);
    const failing = createAdapter<{ HeroBlock: { content: object; props: object } }>(map, {
        HeroBlock: () => {
            throw new Error("Oops");
        },
    });
    const image = { __typename: "ImageFile", _metadata: metadata("i") };

    const inItself = await adapter.toPage(
        article("a", { Area: [article("a"), article("b", { Area: [article("a")] })] }),
    );
    assert.deepEqual(Object.entries(inItself.props).find(([name]) => name === "area")?.[1], [
        {
            componentName: "ArticleTeaser",
            contentUrl: "/en/b/",
            content: { ...emptyArticle, ...standard("b"), items: 0 },
        },
    ]);

    const items = await failing.toItems([hero("x"), { __typename: "constructor" }, image]);
    assert.deepEqual(
        items.map((item) => item.componentName),
        ["ImageFile"],
    );
    assert.match(String(warn.mock.calls[0]?.arguments[0]), /constructor is not in the content map/);
    assert.match(String(error.mock.calls[0]?.arguments[0]), /HeroBlock could not be converted/);
    await assert.rejects(adapter.toPage({ __typename: "Nope" }), /Nope is not in the content map/);

    warn.mock.restore();
    error.mock.restore();
});

test("an experience keeps its layout, and only an editor gets the names of the properties", async () => {
    const node = (nodeType: string, more: object) => ({
        key: nodeType,
        nodeType,
        layoutType: null,
        displayName: "Name",
        displayTemplateKey: null,
        displaySettings: [{ key: "color", value: "red" }],
        ...more,
    });
    const landing = {
        __typename: "Landing",
        _metadata: metadata("l"),
        Heading: "L",
        composition: node("experience", {
            nodes: [
                node("section", {
                    component: { __typename: "GridSection", Theme: "dark" },
                    nodes: [
                        node("component", { component: hero("In") }),
                        node("component", { component: null }),
                    ],
                }),
            ],
        }),
    };
    const part = (nodeType: string, item: object | null, nodes: object[]) => ({
        key: nodeType,
        nodeType,
        layoutType: null,
        name: "Name",
        displayTemplateKey: null,
        displaySettings: { color: "red" },
        item,
        nodes,
    });
    const expected = (ope: (...names: string[]) => object) => ({
        heading: "L",
        composition: part("experience", null, [
            part(
                "section",
                {
                    componentName: "GridSection",
                    content: { theme: "dark", composition: null, ...ope("Theme") },
                },
                [
                    part(
                        "component",
                        {
                            componentName: "HeroBlock",
                            content: { title: "In", area: [], ...ope("Title", "Area") },
                        },
                        [],
                    ),
                ],
            ),
        ]),
        ...standard("l"),
        ...ope("Heading"),
        context: { home: "en:/en/l/" },
    });

    assert.deepEqual(
        (await adapter.toPage(landing)).props,
        expected(() => ({})),
    );
    assert.deepEqual(
        (await adapter.toPage({ ...landing, __context: { edit: true } })).props,
        expected((...ope) => ({ ope })),
    );
});

test("an editor can edit the blocks that belong to the page, but not shared ones", async () => {
    const { props } = await adapter.toPage(
        article("a", { __context: { edit: true }, Area: [hero("Shared")] }),
    );
    const { ope, hero: local, area } = Object.fromEntries(Object.entries(props));

    assert.ok(Array.isArray(ope) && ope.includes("MetaTitle"));
    assert.deepEqual(local, { title: null, area: [], ope: ["Hero.Title", "Hero.Area"] });
    assert.deepEqual(area, [
        { componentName: "HeroBlock", content: { title: "Shared", area: [] } },
    ]);
});

test("the SDK gets the content types from the map", () => {
    // Also has TypeScript check that they fit.
    initContentTypeRegistry(contentTypesOf(map));

    const types = new Map(contentTypesOf(map).map((type) => [type.key, type]));

    assert.deepEqual(types.get("HeroBlock"), {
        key: "HeroBlock",
        displayName: "HeroBlock",
        baseType: "_component",
        compositionBehaviors: ["sectionEnabled", "elementEnabled"],
        properties: {
            Title: { type: "string" },
            Area: { type: "array", items: { type: "content", restrictedTypes: [] } },
        },
    });
    assert.deepEqual(types.get("ArticlePage")?.properties["Heroes"], {
        type: "array",
        items: {
            type: "component",
            contentType: { key: "HeroBlock", displayName: "HeroBlock", baseType: "_component" },
        },
    });
    assert.deepEqual(types.get("ArticlePage")?.properties["Theme"], { type: "integer" });
});

test("a block that fails is left out, and the rest is still there", async (t) => {
    const error = t.mock.method(console, "error", () => undefined);
    const adapter = createAdapter<{ HeroBlock: { content: { title: string }; props: object } }>(
        map,
        {
            HeroBlock: ({ title }) => {
                if (title === "bad") {
                    throw new Error("No");
                }
                return {};
            },
        },
    );

    const { props } = await adapter.toPage({
        __typename: "ArticlePage",
        Heading: "Hi",
        Hero: { Title: "bad" },
        Heroes: [{ Title: "good" }, { Title: "bad" }],
    });

    const { heading, hero, heroes }: Record<string, unknown> = { ...props };
    assert.equal(heading, "Hi");
    assert.equal(hero, null);
    assert.deepEqual(heroes, [{ title: "good", area: [] }]);
    assert.equal(error.mock.callCount(), 2);
});

test("a property of the type's own goes before a standard one by the same name", async () => {
    const own = {
        omitNulls: true,
        types: {
            Pdf: {
                kind: "media",
                component: "Pdf",
                fields: { url: ["Url", "text"], locale: ["Locale", "text"] },
            },
        },
    } as const satisfies ContentMap;

    const [pdf] = await createAdapter<object>(own, {}).toItems([
        { __typename: "Pdf", Url: "mine", _metadata: { locale: "en", url: { default: "/x.pdf" } } },
    ]);
    assert.deepEqual(pdf?.content, { url: "mine" });
});

test("TypeScript says what the C# code did that is missing", () => {
    // @ts-expect-error There is no EventTeaser, ArticleTeaser or PageContext.
    createAdapter<FromCode>(map, { EventPage: () => ({ title: "" }) });

    createAdapter<Pick<FromCode, "EventPage">>(map, {
        // @ts-expect-error The title is a number.
        EventPage: () => ({ title: 1 }),
    });
});

test("a page is still there when its own code or the shared data fails", async (t) => {
    const error = t.mock.method(console, "error", () => undefined);
    const fail = () => {
        throw new Error("No");
    };
    const page = { ...map.types.ArticlePage, code: "some" } as const;
    const adapter = createAdapter<{
        ArticlePage: { content: object; props: object };
        PageContext: { content: object; props: object };
    }>(
        { ...map, types: { ...map.types, ArticlePage: page } },
        {
            ArticlePage: fail,
            PageContext: async () => fail(),
        },
    );

    const { props } = await adapter.toPage(article("a", { Heading: "Hi" }));

    assert.deepEqual(props, {
        ...emptyArticle,
        heading: "Hi",
        area: [],
        ...standard("a"),
        context: null,
    });
    assert.equal(error.mock.callCount(), 2);
});

test("code runs only for the types that need it, also when others have the same component", async () => {
    const shared = {
        omitNulls: false,
        types: {
            OfferBlock: {
                kind: "block",
                component: "Card",
                code: "some",
                fields: { price: ["Price", "float!"] },
            },
            TextBlock: { kind: "block", component: "Card", fields: { text: ["Text", "text"] } },
        },
    } as const satisfies ContentMap;

    const items = await createAdapter<{
        Card: { content: { price: number }; props: { priceText: string } };
    }>(shared, { Card: ({ price }) => ({ priceText: price.toFixed(2) }) }).toItems([
        { __typename: "OfferBlock", Price: 5 },
        { __typename: "TextBlock", Text: "Hi" },
    ]);

    assert.deepEqual(items, [
        { componentName: "Card", content: { price: 5, priceText: "5.00" } },
        { componentName: "Card", content: { text: "Hi" } },
    ]);
});

test("nulls are left out of links as well", async () => {
    const { props } = await createAdapter<object>({ ...map, omitNulls: true }, {}).toPage(
        article("a", { Links: [{ text: "A", title: null, url: { default: "/a/" } }] }),
    );
    const { links }: Record<string, unknown> = { ...props };
    assert.deepEqual(links, [{ href: "/a/", text: "A" }]);
});
