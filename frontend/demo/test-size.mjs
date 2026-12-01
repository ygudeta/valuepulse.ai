import { open } from "./harness.mjs";
const [tok, out, w, h] = process.argv.slice(2);
const { ctx, page } = await open({ base: "https://azure.valuepulse.ai", tokenFile: tok, video: out, width: +w, height: +h });
await page.goto("https://azure.valuepulse.ai/", { waitUntil: "domcontentloaded" });
await page.waitForTimeout(5000);
console.log("inner", await page.evaluate(() => [innerWidth, innerHeight]));
const v = page.video(); await ctx.close(); console.log(await v.path());
