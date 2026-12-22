import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// The React dev server forwards /api calls to the C# API on port 5080.
export default defineConfig({
  plugins: [react()],
  server: { port: 5173, proxy: { "/api": "http://localhost:5080" } },
});
