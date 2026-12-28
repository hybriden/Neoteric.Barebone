import assert from "node:assert/strict";
import { memo } from "react";
import { test } from "node:test";
import { defineComponents } from "neoteric-barebone-react";

const Hero = () => null;

test("a component is named after its file, or the folder of an index", () => {
    const components = defineComponents({
        "./content/HeroBlock.tsx": { HeroBlock: Hero, other: 1 },
        "./content/ArticlePage/ArticlePage.component.tsx": { default: Hero },
        "./content/QuoteBlock/index.tsx": { default: memo(Hero) },
        Header: Hero,
    });

    for (const name of ["ArticlePage", "Header", "HeroBlock", "QuoteBlock"]) {
        assert.ok(components.find(name), name);
    }
});

test("the export with the right name goes before the default", () => {
    const components = defineComponents({
        "./HeroBlock.tsx": { default: () => null, HeroBlock: Hero },
    });

    assert.equal(components.find("HeroBlock"), Hero);
});

test("a file without a component says what to export", () => {
    assert.throws(
        () => defineComponents({ "./HeroBlock.tsx": { Wrong: Hero } }),
        /HeroBlock\.tsx has no component.*named HeroBlock/,
    );
});

test("two components with the same name are not allowed", () => {
    const sources = {
        "./a/HeroBlock.tsx": { default: Hero },
        "./b/HeroBlock.tsx": { default: Hero },
    };

    assert.throws(
        () => defineComponents(sources),
        /b\/HeroBlock\.tsx is the second component named HeroBlock/,
    );
});

test("components are loaded when they are needed, and those that fail say why", async (t) => {
    const hero = t.mock.fn(async () => ({ HeroBlock: Hero }));
    const components = defineComponents({
        "./HeroBlock.tsx": hero,
        "./MapBlock.tsx": async () => {
            throw new Error("window is not defined");
        },
        "./WrongBlock.tsx": async () => ({ Wrong: Hero }),
    });

    assert.throws(() => components.find("HeroBlock"), /has not been loaded/);
    await components.load(["HeroBlock", "Unknown"]);
    await components.load(["HeroBlock"]);
    assert.equal(components.find("HeroBlock"), Hero);
    assert.equal(hero.mock.callCount(), 1);

    await assert.rejects(components.load(["WrongBlock"]), /WrongBlock\.tsx has no component/);
    await assert.rejects(components.load(["MapBlock"]), /window is not defined/);
    assert.throws(() => components.find("MapBlock"), /has not been loaded/);
});
