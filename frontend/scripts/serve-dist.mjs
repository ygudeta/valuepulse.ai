// Serve the production build (frontend/dist) over https with /local-api proxied to a backend, for scripts/measure-load.mjs.
//   node scripts/serve-dist.mjs --port 7831 --api http://localhost:5330
// Local measurement only: the production deployment is served by its own web server.
import { preview } from "vite";

const arg = (n, d) => { const i = process.argv.indexOf("--" + n); return i > -1 ? process.argv[i + 1] : d; };
const port = Number(arg("port", "7831"));
const api = arg("api", "http://localhost:5330");

const server = await preview({
    preview: {
        port,
        strictPort: true,
        host: "localhost",
        proxy: { "/local-api": { target: api, changeOrigin: true, ws: true, rewrite: (p) => p.replace(/^\/local-api/, "") } },
    },
});
server.printUrls();
