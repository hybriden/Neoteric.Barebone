import assert from "node:assert/strict";
import { act, createElement as h, useId, useState } from "react";
import { mock, test } from "node:test";
import { JSDOM } from "jsdom";
import { defineComponents } from "neoteric-barebone-react";
import { createRender } from "neoteric-barebone-react/server";

function Counter({ from }: { from: number }) {
    const [count, setCount] = useState(from);
    return h("button", { id: useId(), onClick: () => setCount(count + 1) }, count);
}

test("components are started, and those from the server are taken over as they are", async () => {
    const components = defineComponents({ Counter });
    const html = createRender(components)("Counter", { from: 5 });
    const json = (from: number) => `<script type="application/json">{"from":${from}}</script>`;
    const { window } = new JSDOM(
        `<main data-view="Counter" data-view-server="">${html}</main>${json(5)}
    <div data-view="Counter"></div>${json(1)}<div data-view="Nope">kept</div>${json(0)}`,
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
    await act(async () => start(components));

    const buttons = [...document.querySelectorAll("button")];
    assert.equal(buttons[0], fromServer, "the element from the server is kept");
    await act(async () => buttons.forEach((button) => button.click()));
    assert.deepEqual(
        buttons.map((button) => button.textContent),
        ["6", "2"],
    );
    assert.equal(document.querySelector("[data-view=Nope]")?.textContent, "kept");
    assert.equal(errors.mock.callCount(), 0, "nothing differed between server and browser");
    assert.equal(warnings.mock.callCount(), 1);
});
