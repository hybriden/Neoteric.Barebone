import type { ReactNode } from "react";

type Props = {
    href: string | null;
    title: string | null;
    target?: string | null;
    children: ReactNode;
};

/** A link, or only what is in it if there is nowhere to go. */
export function MaybeLink({ href, title, target, children }: Props) {
    return href ? (
        <a href={href} title={title ?? undefined} target={target ?? undefined}>
            {children}
        </a>
    ) : (
        children
    );
}
