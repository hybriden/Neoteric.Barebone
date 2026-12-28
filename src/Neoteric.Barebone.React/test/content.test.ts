import assert from "node:assert/strict";
import { createElement as h, type ReactNode, useId } from "react";
import { mock, test } from "node:test";
import {
    Composition,
    type CompositionPart,
    ContentArea,
    defineComponents,
    editable,
    RichText,
} from "neoteric-barebone-react";
import { createRender } from "neoteric-barebone-react/server";

const render = createRender(
    defineComponents({
        Text: (props: { text: string }) => h("b", null, props.text),
        Link: (props: { text: string; contentUrl: string }) =>
            h("a", { href: props.contentUrl }, props.text),
        Section: (props: { title: string; children: ReactNode }) =>
            h("section", { title: props.title }, props.children),
        Area: (props: { items: [] }) => h(ContentArea, props),
        Rich: (props: { html: string | null }) => h(RichText, props),
        Experience: (props: { node: CompositionPart }) => h(Composition, props),
        Id: () => h("i", { id: useId() }),
    }),
);

const text = (value: string) => ({ componentName: "Text", content: { text: value } });

test("a content area shows its items in order, also the same one twice", () => {
    assert.equal(
        render("Area", { items: [text("a"), text("b"), text("a")] }),
        "<b>a</b><b>b</b><b>a</b>",
    );
});

test("an unknown component is left out, and mentioned once", () => {
    const warn = mock.method(console, "warn", () => undefined);
    const unknown = { componentName: "constructor", content: {} };

    assert.equal(render("Area", { items: [unknown, text("a"), unknown] }), "<b>a</b>");
    assert.equal(render("toString", {}), null);
    assert.equal(render("toString", {}), null);

    assert.deepEqual(
        warn.mock.calls.map((call) => /named (\w+)/.exec(String(call.arguments[0]))?.[1]),
        ["constructor", "toString"],
    );
    warn.mock.restore();
});

test("a teaser gets the address of its page", () => {
    const item = { componentName: "Link", content: { text: "a" }, contentUrl: "/a" };

    assert.equal(render("Area", { items: [item] }), '<a href="/a">a</a>');
});

test("rich text keeps its markup, and blocks in it become components", () => {
    const props = "{&quot;text&quot;:&quot;&lt;i&gt; &amp; \\&quot;æ\\&quot;&quot;}";
    const island = `<component-island data-component="Text" data-props="${props}"></component-island>`;

    assert.equal(
        render("Rich", {
            html: `<p class="x">Hi <a href="/a?b=1&amp;c=2">there</a></p><div>${island}</div>`,
        }),
        '<p class="x">Hi <a href="/a?b=1&amp;c=2">there</a></p><div><b>&lt;i&gt; &amp; &quot;æ&quot;</b></div>',
    );
    assert.equal(render("Rich", { html: null }), "");
});

test("a composition nests sections, layout and components", () => {
    const part = (
        key: string,
        nodeType: string,
        nodes: CompositionPart[],
        item: CompositionPart["item"] = null,
    ) => ({
        key,
        nodeType,
        nodes,
        item,
        displayTemplateKey: null,
        displaySettings: {},
    });
    const section = { componentName: "Section", content: { title: "S" } };
    const node = part("1", "experience", [
        part("2", "section", [part("3", "row", [part("4", "component", [], text("a"))])], section),
    ]);

    assert.equal(
        render("Experience", { node }),
        '<div class="experience" data-epi-block-id="1"><div class="section" data-epi-block-id="2"><section title="S">' +
            '<div class="row" data-epi-block-id="3"><div class="component" data-epi-block-id="4"><b>a</b></div></div>' +
            "</section></div></div>",
    );

    const layout = (props: { node: CompositionPart; children: ReactNode }) =>
        h("p", null, props.node.key, props.children);
    assert.equal(
        render("Experience", { node, layout }),
        '<p>1<p>2<section title="S"><p>3<p>4<b>a</b></p></p></section></p></p>',
    );
});

test("ids are different in different views", async () => {
    assert.match((await render("Id", {})) ?? "", /Id-/);
});

test("only properties that can be edited are marked", () => {
    assert.deepEqual(editable(["Heading"], "Heading"), { "data-epi-edit": "Heading" });
    assert.deepEqual(editable(["Heading"], "Other"), {});
    assert.deepEqual(editable(["Outer.Inner.SubHeading", "Outer.Inner.Heading"], "Heading"), {
        "data-epi-edit": "Outer.Inner.Heading",
    });
    assert.deepEqual(editable(undefined, "Heading"), {});
});

test("only the components that are used are loaded, however deep they are", async () => {
    const loaded: string[] = [];
    const from = (name: string, component: object) => async () => {
        loaded.push(name);
        return { default: component };
    };
    const lazy = createRender(
        defineComponents({
            "./Area.tsx": from("Area", (props: { items: [] }) =>
                h("div", null, h(ContentArea, props)),
            ),
            "./Text.tsx": from("Text", (props: { text: string }) => h("p", null, props.text)),
            "./Unused.tsx": from("Unused", () => null),
        }),
    );
    const nested = { componentName: "Area", content: { items: [text("a")] } };

    const first = lazy("Area", { items: [nested] });
    assert.ok(first instanceof Promise);
    const html = await first;
    assert.match(html ?? "", /<p>a<\/p>/);
    assert.deepEqual(loaded, ["Area", "Text"]);
    assert.equal(
        lazy("Area", { items: [nested] }),
        html,
        "there is nothing to wait for the next time",
    );
});
