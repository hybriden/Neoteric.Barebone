import { notFound } from "next/navigation";
import Script from "next/script";
import { getPreview, type Preview } from "../../cms";
import { View } from "../../View";
import { FollowEdits } from "./FollowEdits";

/** What an editor sees in the CMS. */
export default async function PreviewPage(props: { searchParams: Promise<Preview> }) {
    const content = await getPreview(await props.searchParams);
    return content ? (
        <>
            <Script src={`${process.env.CMS_URL}/util/javascript/communicationinjector.js`} />
            <FollowEdits />
            <View {...content} />
        </>
    ) : (
        notFound()
    );
}
