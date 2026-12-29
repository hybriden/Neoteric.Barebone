import type { ReactNode } from "react";
import "../site.css";

/** What is around every page. With several languages, make a layout for each, so that `lang` is right. */
export default function Layout({ children }: { children: ReactNode }) {
    return (
        <html lang="en">
            <body>{children}</body>
        </html>
    );
}
