import type { Metadata } from "next";
import { notFound } from "next/navigation";
import { getPage } from "../../cms";
import { View } from "../../View";

interface Props {
    params: Promise<{ path?: string[] }>;
}

/** How many seconds a page is kept. The first visitor after that still gets the old one, while a new one is made. */
export const revalidate = 60;

/** Pages are made the first time somebody visits them. */
export const generateStaticParams = () => [];

export async function generateMetadata({ params }: Props): Promise<Metadata> {
    return { title: (await getPage(await addressOf(params)))?.title };
}

export default async function Page({ params }: Props) {
    const page = await getPage(await addressOf(params));
    return page ? <View componentName={page.componentName} props={page.props} /> : notFound();
}

async function addressOf(params: Props["params"]) {
    const { path = [] } = await params;
    return ["", ...path, ""].join("/");
}
