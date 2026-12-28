import type { ReactNode } from "react";

/** A link, or only what is in it if there is nowhere to go. */
export function MaybeLink({ href, title, children }: { href: string | null; title: string | null; children: ReactNode }) {
    return href ? (
        <a href={href} title={title ?? undefined}>
            {children}
        </a>
    ) : (
        children
    );
}
