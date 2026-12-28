/** What the CMS puts on the page while it is shown in the editor. */
interface Epi {
    subscribe(
        event: "contentSaved",
        listener: (saved: { successful?: boolean; previewUrl?: string }) => void,
    ): void;
}

declare global {
    interface Window {
        epi?: Partial<Epi>;
    }
}

interface Follower {
    /** Shows another version of the page. Returns false if the two have too little in common. */
    update(page: Document): Promise<boolean>;
    /** The CMS has put new elements on the page. */
    replaced(): Promise<void>;
}

/**
 * Keeps the preview in the editor up to date. The CMS leaves elements with `data-epi-edit` to us. When something without
 * one is changed, it replaces the whole page instead.
 */
export function followEdits(follower: Follower): void {
    // The CMS does not set up `window.epi` until everything on the page has loaded, such as images.
    if (document.readyState === "complete") {
        follow(follower);
    } else {
        window.addEventListener("load", () => follow(follower), { once: true });
    }
}

function follow(follower: Follower): void {
    let latest = 0;

    window.epi?.subscribe?.("contentSaved", ({ successful = true, previewUrl }) => {
        if (successful && previewUrl) {
            latest += 1;
            void showVersion(toUrl(previewUrl), latest);
        }
    });

    if (window.epi) {
        new MutationObserver(() => void follower.replaced()).observe(document.body, {
            childList: true,
        });
    }

    async function showVersion(url: string, version: number) {
        const response = await fetch(url);
        const page = new DOMParser().parseFromString(await response.text(), "text/html");

        // The editor may have saved again in the meantime.
        if (version === latest && !(response.ok && (await follower.update(page)))) {
            location.assign(url);
        }
    }
}

/** Keeps the project and the visitor group the editor is looking at. */
function toUrl(previewUrl: string): string {
    const url = new URL(previewUrl, location.href);
    for (const [name, value] of new URLSearchParams(location.search)) {
        if (["epiprojects", "visitorgroupsByID"].includes(name)) {
            url.searchParams.set(name, value);
        }
    }
    return url.href;
}
