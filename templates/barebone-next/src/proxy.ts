import { type NextRequest, NextResponse } from "next/server";

/**
 * The addresses this front end shows. Everything else comes from the CMS site, at the same address, so that you can move
 * one part of a site at a time: `[/^\/en\/articles\//]`. The last step is to delete this file.
 */
const moved = [/^\//];

export function proxy({ nextUrl }: NextRequest) {
    return moved.some((address) => address.test(nextUrl.pathname))
        ? NextResponse.next()
        : NextResponse.rewrite(new URL(nextUrl.pathname + nextUrl.search, process.env.CMS_URL));
}

export const config = { matcher: "/((?!_next/|preview/).*)" };
