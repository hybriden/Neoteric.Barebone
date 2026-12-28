import assert from "node:assert/strict";
import {
    act,
    createContext,
    createElement as h,
    type ReactNode,
    useContext,
    useId,
    useState,
} from "react";
import { mock, test } from "node:test";
import { JSDOM } from "jsdom";
import { ContentArea, defineComponents } from "neoteric-barebone-react";
import { createRender } from "neoteric-barebone-react/server";

const Step = createContext(1);
const Wrapper = (props: { children: ReactNode }) => h(Step.Provider, { value: 10 }, props.children);

function Counter({ from }: { from: number }) {
    const [count, setCount] = useState(from);
    const step = useContext(Step);
    return h("button", { id: useId(), onClick: () => setCount(count + step) }, count);
}

test("components are started, and those from the server are taken over as they are", async () => {
    const unused = mock.fn(async () => ({ default: () => null }));
    const components = defineComponents({
        Page: (props: { items: [] }) => h("article", null, h(ContentArea, props)),
        "./Counter.tsx": async () => ({ Counter }),
        "./Unused.tsx": unused,
        "./Broken.tsx": async () => {
            throw new Error("Offline");
        },
    });
    const serverSide = defineComponents({ Page: components.find("Page"), Counter });
    const props = { items: [{ componentName: "Counter", content: { from: 5 } }] };
    const html = await createRender(serverSide, Wrapper)("Page", props);
    const json = (value: object) =>
        `<script type="application/json">${JSON.stringify(value)}</script>`;
    const { window } = new JSDOM(
        `<main data-view="Page" data-view-uses="Counter" data-view-server="">${html}</main>${json(props)}
    <div data-view="Counter"></div>${json({ from: 1 })}
    <div data-view="Nope">kept</div>${json({})}<div data-view="Broken">kept</div>${json({})}`,
    );
    Object.assign(globalThis, {
        window,
        document: window.document,
        IS_REACT_ACT_ENVIRONMENT: true,
    });

    // React looks for a browser when it is loaded, so this has to wait until there is one.
    const { start } = await import("neoteric-barebone-react/client");
    const errors = mock.method(console, "error", () => undefined);
    const warnings = mock.method(console, "warn", () => undefined);
    const fromServer = document.querySelector("main button");
    await act(async () => start(components, Wrapper));

    const buttons = [...document.querySelectorAll("button")];
    assert.equal(buttons[0], fromServer, "the element from the server is kept");
    await act(async () => buttons.forEach((button) => button.click()));
    assert.deepEqual(
        buttons.map((button) => button.textContent),
        ["15", "11"],
    );
    assert.equal(document.querySelector("[data-view=Nope]")?.textContent, "kept");
    assert.equal(document.querySelector("[data-view=Broken]")?.textContent, "kept");
    assert.deepEqual(
        errors.mock.calls.map((call) => call.arguments[0]),
        ["Barebone: Broken could not be started."],
        "nothing differed between server and browser",
    );
    assert.equal(warnings.mock.callCount(), 1);
    assert.equal(unused.mock.callCount(), 0, "what the page does not use is not loaded");
});

test("in the CMS, components get what the editor has saved and keep their state", async () => {
    const page = (view: string, text: string) =>
        `<main data-view="${view}"></main><script type="application/json">{"text":"${text}"}</script>`;
    const { window } = new JSDOM(page("Text", "old"), {
        url: "https://site.test/cms/,,5_1/?epieditmode=true&epiprojects=3",
    });
    type Listener = (saved: { successful?: boolean; previewUrl: string }) => void;
    const listeners: Listener[] = [];
    const requested: string[] = [];
    let answer = page("Text", "new");
    // The CMS does not set this up until everything on the page has loaded, such as images.
    window.document.addEventListener("readystatechange", () => {
        if (window.document.readyState === "complete") {
            Object.assign(window, {
                epi: { subscribe: (_: string, listener: Listener) => listeners.push(listener) },
            });
        }
    });
    Object.assign(globalThis, {
        window,
        document: window.document,
        location: window.location,
        DOMParser: window.DOMParser,
        MutationObserver: window.MutationObserver,
        fetch: async (url: string) => {
            requested.push(url);
            return new Response(answer);
        },
    });
    const { start } = await import("neoteric-barebone-react/client");
    const settle = async () => act(async () => new Promise((resolve) => setTimeout(resolve, 20)));
    const Text = ({ text }: { text: string }) => {
        const [clicks, setClicks] = useState(0);
        return h("button", { onClick: () => setClicks(clicks + 1) }, `${text} ${clicks}`);
    };

    await act(async () => start(defineComponents({ Text })));
    assert.equal(listeners.length, 0, "the page is still loading");
    await settle();
    await act(async () => document.querySelector("button")?.click());
    listeners.forEach((saved) => saved({ previewUrl: "/cms/,,5_2/?epieditmode=true" }));
    await settle();
    assert.equal(document.querySelector("button")?.textContent, "new 1");
    assert.deepEqual(requested, ["https://site.test/cms/,,5_2/?epieditmode=true&epiprojects=3"]);

    answer = page("Text", "never shown");
    listeners.forEach((saved) => saved({ successful: false, previewUrl: "/cms/,,5_3/" }));
    await settle();
    assert.equal(requested.length, 1);

    // What the CMS does when it cannot tell where on the page the change belongs
    const other = new JSDOM(page("Text", "replaced")).window.document;
    document.body.replaceChildren(...other.body.children);
    await settle();
    assert.equal(document.querySelector("button")?.textContent, "replaced 0");
});
