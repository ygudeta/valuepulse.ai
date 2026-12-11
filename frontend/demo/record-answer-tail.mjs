// The Deep research answer of the compose chapter, opened from the saved chat (the live page didn't show it).
//   FFMPEG=… node demo/record-answer-tail.mjs <token> <out dir> <thread id>
import fs from "fs";
import { open, glide, zoom } from "./harness.mjs";
const [tok, out, thread] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const { browser, ctx, page, segments, captions, say, finish } = await open({ base: BASE, tokenFile: tok, video: out, width: 1440, height: 810 });
const pause = (ms) => page.waitForTimeout(ms);
try {
    await page.goto(`${BASE}/?thread=${thread}`, { waitUntil: "domcontentloaded" });
    await page.waitForFunction(() => (document.querySelector("main")?.textContent || "").length > 1500, null, { timeout: 60000 }).catch(() => {});
    await pause(5000);
    await say("A cited answer from the product built minutes ago, traced through its certified ontology", 4500);
    for (let i = 0; i < 6; i++) { await glide(page, 900, 450, 520); await pause(2300); }
    await say("With the figures, charts and the evidence behind them", 3000);
    for (let i = 0; i < 4; i++) { await glide(page, 900, 450, 520); await pause(2000); }
} catch (e) { console.log("FAILED:", String(e.message || e).split("\n")[0]); }
await say("");
fs.writeFileSync(`${out}/segments.json`, JSON.stringify(segments));
fs.writeFileSync(`${out}/captions.json`, JSON.stringify(captions, null, 1));
console.log("video", await finish(process.env.FFMPEG));
await ctx.close().catch(() => {}); await browser.close(); process.exit(0);
