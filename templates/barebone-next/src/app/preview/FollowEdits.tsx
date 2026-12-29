"use client";

import { useRouter } from "next/navigation";
import { useEffect } from "react";

/**
 * Shows the draft again when the editor has saved. The CMS says so twice: when it has saved, with the address of the
 * draft, and when Graph has it. NextPreviewComponent in the SDK would wait five seconds if the content is not laid out in
 * Visual Builder.
 */
export function FollowEdits() {
    const router = useRouter();

    useEffect(() => {
        let address = location.href;

        function show({ detail }: CustomEvent<Record<string, unknown>>) {
            // The token that comes with the second is not the editor's.
            const isFromEditor = ["successful", "sectionId", "nodeIds"].some((name) => name in detail);
            if (isFromEditor && typeof detail.previewUrl === "string") {
                address = detail.previewUrl;
            }
            const { pathname, search } = new URL(address, location.href);
            if (search === location.search) {
                router.refresh();
            } else {
                router.replace(pathname + search, { scroll: false });
            }
        }

        addEventListener("optimizely:cms:contentSaved", show as EventListener);
        return () => removeEventListener("optimizely:cms:contentSaved", show as EventListener);
    }, [router]);

    return null;
}
