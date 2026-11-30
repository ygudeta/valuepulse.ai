// Search hub isolation: enterprise search and a product-scoped chat, as a given user. Prints JSON.
import { createRequire } from "module";
const require = createRequire(process.cwd() + "/package.json");
const signalR = require("@microsoft/signalr"); const fs = require("fs");
const [tokFile, query, product] = process.argv.slice(2);
const tok = fs.readFileSync(tokFile, "utf8").trim();
const conn = new signalR.HubConnectionBuilder().withUrl("http://localhost:5276/hubs/search", { accessTokenFactory: () => tok }).configureLogging(signalR.LogLevel.None).build();
conn.serverTimeoutInMilliseconds = 300000;
await conn.start();
const out = {};
const r = await conn.invoke("PerformSearch", { sessionId: "iso-" + Date.now(), query, mode: 1, keep: false, research: false });
out.enterprise = JSON.stringify(r?.chunks ?? []);
if (product) {
  try {
    const p = await conn.invoke("PerformSearch", { sessionId: "iso-p-" + Date.now(), query: "How many patients are in this product?", mode: 0, keep: false, research: false, source: { from: "product", entity: product } });
    out.product = JSON.stringify(p?.chunks ?? []).slice(0, 3000);
  } catch (e) { out.product = "ERROR " + String(e.message || e).slice(0, 200); }
}
console.log(JSON.stringify(out));
process.exit(0);
