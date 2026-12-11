// PulseIQ pilot: chat answer with the live ontology path and a map, then Work mode (brief + deck), then WorkIQ on your storage.
//   node demo/record-pulseiq.mjs <maya token file> <out dir>
import fs from "fs";
import { open, click, type, glide, zoom } from "./harness.mjs";
const [tokFile, out] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const { browser, ctx, page, segments, fast, captions, say, finish } = await open({ base: BASE, tokenFile: tokFile, video: out, width: 1440, height: 810 });
const pause = (ms) => page.waitForTimeout(ms);
const idle = async (timeout = 400000) => {
    // the composer stops saying "Working…" when an answer or a file is done
    await page.waitForFunction(() => !/Working|Writing|Researching/i.test(document.querySelector("textarea")?.placeholder || ""), null, { timeout });
};

/** "@Airline 360 …": type @ and part of the name, pick the product from the suggestions, then the question */
const askAbout = async (product, rest, delay = 38) => {
    await type(page, "textarea", "@" + product.split(" ")[0], 70);
    await page.waitForSelector("[data-chat-mentions] button", { timeout: 15000 });
    await pause(900);
    const hit = page.locator("[data-chat-mentions] button").filter({ hasText: product }).first();
    await (await hit.count() ? hit : page.locator("[data-chat-mentions] button").first()).dispatchEvent("mousedown");
    await pause(700);
    await page.locator("textarea").first().pressSequentially(rest, { delay });
};
const step = (name) => console.log(new Date().toISOString().slice(11, 19), "▸", name);
try {
await page.goto(BASE + "/", { waitUntil: "load" });
await pause(3500);
await pause(1500);
await say("Name a data product with @ and ask in plain English", 1500);

step("chat");
// 1. Chat: airports on a map, with the ontology path shown while it thinks
await askAbout("Airline 360", process.env.Q1 || "show me delayed departures by airport on a map");
await pause(600);
await page.keyboard.press("Enter");
await say("⏩ Routing to the Airline 360 data product (sped up)");
// the ontology path shows while it thinks; a quick (or cached) answer can arrive first
const first = await fast(6, () => Promise.race([
    page.waitForSelector("[data-onto-node]", { timeout: 300000 }).then(() => "graph"),
    page.waitForSelector("[data-ranking], [data-chunk-tabs]", { timeout: 300000 }).then(() => "answer"),
]));
if (first == "graph") {
    await say("Live: the question traced through the Airline 360 ontology");
    await pause(5000);
    await say("⏩ Querying Databricks (sped up)");
    await fast(8, async () => { await page.waitForSelector("[data-ranking], [data-chunk-tabs]", { timeout: 300000 }); await idle(); });
} else {
    await idle();
}
await pause(800);
await say("The answer, with key figures and the data it is based on", 4500);
// the traced answer opens on the map when the question asks for one; the classic answer has a Map tab
const rankMap = page.locator("[data-ranking-map]").first();
if (!(await rankMap.count())) {
    const mapTab = page.locator("[data-chunk-tabs] nav button", { hasText: "Map" }).first();
    if (await mapTab.count()) await click(page, mapTab);
}
await pause(1000);
// the traced answer already shows the map large; the map's canvas sits over its expand button, so no expand
const mapArea = page.locator("[data-ranking-map], [data-chunk-tabs] [data-tab-active]").first();
if (await mapArea.count()) { await mapArea.scrollIntoViewIfNeeded(); await page.mouse.move(1415, 300, { steps: 24 }); }
await say("Airports plotted on a map from their latitude and longitude", 1200);
if (await mapArea.count()) { await zoom(page, mapArea, 1.35); await pause(4200); await zoom(page, null); }
if (first != "graph") {
    const head = page.locator("button", { hasText: /Ontology path|Reasoning|thought process/i }).first();
    if (await head.count()) {
        await head.scrollIntoViewIfNeeded();
        await click(page, head);
        await pause(1200);
        if (await page.locator("[data-onto-node]").count()) {
            await page.locator("[data-onto-node]").first().scrollIntoViewIfNeeded();
            await say("The question was traced through the Airline 360 ontology", 5500);
        }
    }
}
// how the answer was traced: the entities and counts along the ontology path
const traced = page.getByText("How we traced it", { exact: false }).first();
if (await traced.count()) {
    await traced.scrollIntoViewIfNeeded();
    await page.mouse.move(700, 450, { steps: 12 });
}

} catch (e) {
    console.log("FAILED:", String(e.message || e).split("\n")[0]);
    await page.screenshot({ path: `${out}/failed.png` }).catch(() => {});
}
await say("");
fs.writeFileSync(`${out}/segments.json`, JSON.stringify(segments, null, 1));
fs.writeFileSync(`${out}/captions.json`, JSON.stringify(captions, null, 1));
console.log("video", await finish(process.env.FFMPEG));
await ctx.close();
await browser.close();
process.exit(0);
