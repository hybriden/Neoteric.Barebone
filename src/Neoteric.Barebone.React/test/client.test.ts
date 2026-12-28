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
