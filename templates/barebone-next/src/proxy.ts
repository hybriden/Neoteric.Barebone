import { type NextRequest, NextResponse } from "next/server";

/**
 * The addresses this front end shows. Everything else comes from the CMS site, at the same address, so that you can move
 * one part of a site at a time: `[/^\/en\/articles\//]`. The last step is to delete this file.
 */
const moved = [/^\//];

export function proxy({ nextUrl }: NextRequest) {
    if (moved.some((address) => address.test(nextUrl.pathname))) {
        return NextResponse.next();
    }
    const inCms = new URL(process.env.CMS_URL ?? "");
    inCms.pathname = nextUrl.pathname;
    inCms.search = nextUrl.search;
    return NextResponse.rewrite(inCms);
}

export const config = { matcher: "/((?!_next/|preview/).*)" };
