// Runs when the site is built, and stops it if a content type has no component in src/content.
// Those that are not meant to have one are listed in package.json, under "withoutComponent".
import { readdirSync, readFileSync } from "node:fs";
import { basename, dirname, join } from "node:path";

const folder = import.meta.dirname;
const types = readFileSync(join(folder, "src/content.ts"), "utf8");
const { withoutComponent = [] } = JSON.parse(readFileSync(join(folder, "package.json"), "utf8"));

// A component is named after its file, or the folder if the file is an index.
const components = readdirSync(join(folder, "src/content"), { recursive: true })
    .filter((path) => path.endsWith(".tsx"))
    .map((path) => {
        const name = basename(path).split(".")[0];
        return name === "index" ? basename(dirname(path)) : name;
    });

// What can be in a content area, and then the pages, which are the types with a parentLink.
const needed = [
    ...Array.from(types.matchAll(/Item<("[^"]+")/g), ([, name]) => JSON.parse(name)),
    ...Array.from(types.matchAll(/^export interface (\S+) \{([^}]*)/gm))
        .filter(([, , props]) => /^ {4}parentLink: string;/m.test(props))
        .map(([, name]) => name),
];

for (const name of new Set(needed)) {
    if (!components.includes(name) && !withoutComponent.includes(name)) {
        // Written the way Visual Studio and other tools recognize an error.
        console.error(
            `ClientApp/src/content.ts(1,1): error BAREBONE1: ${name} has no component. Create ClientApp/src/content/${name}.tsx, ` +
                `or add "${name}" to "withoutComponent" in ClientApp/package.json if it is not meant to be shown.`,
        );
        process.exitCode = 1;
    }
}
