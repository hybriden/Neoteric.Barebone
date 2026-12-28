import { Composition } from "neoteric-barebone-react";
import type { ExperiencePage as Props } from "../content";

export function ExperiencePage({ composition }: Props) {
    return composition && <Composition node={composition} />;
}
