import { defineComponents } from "neoteric-barebone-react";

export const components = defineComponents(import.meta.glob("./content/**/*.tsx", { eager: true }));
