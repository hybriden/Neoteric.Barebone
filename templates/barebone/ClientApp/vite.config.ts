import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";

export default defineConfig(({ command, isSsrBuild }) => ({
    base: command === "build" ? "/dist/" : "/",
    plugins: [react()],
    server: { port: 5173, strictPort: true, origin: "http://localhost:5173", cors: true },
    build: isSsrBuild
        ? {}
        : {
              outDir: "../wwwroot/dist",
              emptyOutDir: true,
              manifest: true,
              rollupOptions: { input: "src/main.ts" },
          },
    ssr: command === "build" ? { noExternal: true } : {},
}));
