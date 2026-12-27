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

    assert.deepEqual(Object.keys(components).toSorted(), [
        "ArticlePage",
        "Header",
        "HeroBlock",
        "QuoteBlock",
    ]);
});

test("the export with the right name goes before the default", () => {
    const { HeroBlock } = defineComponents({
        "./HeroBlock.tsx": { default: () => null, HeroBlock: Hero },
    });

    assert.equal(HeroBlock, Hero);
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
