import "@vitejs/plugin-react/preamble";
import { start } from "neoteric-barebone-react/client";
import { components } from "./components";
import "./styles/site.css";

void start(components);
