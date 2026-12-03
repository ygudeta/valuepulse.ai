// Scroll smoothness test: open Maya's latest chat, glide down and up the answer, write raw.mp4.
//   FFMPEG=… node demo/scroll-test.mjs <token file> <out dir>
import { open, glide } from "./harness.mjs";
const [tok, out] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const { browser, ctx, page, finish } = await open({ base: BASE, tokenFile: tok, video: out, width: 1440, height: 810 });
await page.goto(BASE + "/", { waitUntil: "load" });
await page.waitForTimeout(3000);
await page.getByText(/^Delayed Departures/).first().click();
await page.waitForTimeout(6000);
await glide(page, 1100, 500, 900);
await page.waitForTimeout(800);
await glide(page, 1100, 500, -900);
await page.waitForTimeout(800);
console.log("video", await finish(process.env.FFMPEG));
await ctx.close(); await browser.close(); process.exit(0);
