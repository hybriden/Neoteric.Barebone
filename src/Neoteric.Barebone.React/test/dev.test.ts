import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { mkdtemp, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";
import { afterEach, beforeEach, describe, it } from "node:test";

const dev = new URL("../src/dev.ts", import.meta.url).href;

/** Runs a script in a process of its own, since the server runs until the process ends. */
async function run(script: string): Promise<string> {
    const child = spawn(process.execPath, ["--input-type=module", "--eval", script]);
    let output = "";
    child.stdout.on("data", (text: Buffer) => (output += text.toString()));
    child.stderr.on("data", (text: Buffer) => (output += text.toString()));
    await new Promise((resolve) => child.on("close", resolve));
    return output;
}

describe("createDevRender", () => {
    let root = "";

    beforeEach(async () => {
        root = await mkdtemp(path.join(tmpdir(), "barebone-"));
        await writeFile(
            path.join(root, "vite.config.js"),
            "export default { server: { port: 0 } };",
        );
        await writeFile(
            path.join(root, "entry.js"),
            'export const render = (name) => name === "Missing" ? null : `before ${name}`;',
        );
        await writeFile(path.join(root, "wrong.js"), "export const other = 1;");
    });

    afterEach(() => rm(root, { recursive: true, force: true }));

    const start = (entry: string, forBrowser: boolean) =>
        `import { createDevRender } from ${JSON.stringify(dev)};
         import { writeFileSync } from "node:fs";
         const render = await createDevRender(${JSON.stringify(root)}, ${JSON.stringify(entry)}, ${forBrowser});`;

    for (const forBrowser of [true, false]) {
        it(`renders the source as it is now, ${forBrowser ? "and" : "but does not"} serve the browser`, async () => {
            const output = await run(`${start("/entry.js", forBrowser)}
                console.log(await render("Page", {}), await render("Missing", {}));
                writeFileSync(${JSON.stringify(path.join(root, "entry.js"))},
                    'export const render = (name) => name === "Missing" ? null : \`after \${name}\`;');
                let html;
                for (let tries = 0; tries < 50 && html !== "after Page"; tries++) {
                    await new Promise((resolve) => setTimeout(resolve, 100));
                    html = await render("Page", {});
                }
                console.log(html, process.getActiveResourcesInfo().includes("TCPServerWrap"));
                process.exit();`);

            assert.match(output, /before Page null/);
            assert.match(output, new RegExp(`after Page ${forBrowser}`));
        });
    }

    it("explains what is wrong when the entry has no render", async () => {
        const output = await run(`${start("/wrong.js", false)}
            await render("Page", {}).catch((error) => console.log(error.message));
            process.exit();`);

        assert.match(output, /wrong\.js does not export a function named render/);
    });
});
