import type { NextConfig } from "next";

const config: NextConfig = {
    // As the CMS writes its addresses.
    trailingSlash: true,

    // Where your start page is.
    redirects: async () => [{ source: "/", destination: "/en/", permanent: false }],

    headers: async () => [
        {
            source: "/preview/",
            headers: [
                // Drafts are for the editor alone, and only the CMS can show them in a frame.
                { key: "X-Robots-Tag", value: "noindex" },
                { key: "Referrer-Policy", value: "no-referrer" },
                {
                    key: "Content-Security-Policy",
                    value: `frame-ancestors 'self' ${process.env.CMS_URL ?? ""}`,
                },
            ],
        },
    ],
};

export default config;
