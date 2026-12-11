import { open } from "./harness.mjs";
const [tokFile, out, path] = process.argv.slice(2);
const { browser, page } = await open({ base: "https://azure.valuepulse.ai", tokenFile: tokFile });
await page.goto("https://azure.valuepulse.ai" + (path || "/"), { waitUntil: "load" });
await page.waitForTimeout(5000);
console.log("theme:", await page.evaluate(() => document.documentElement.dataset.theme));
await page.screenshot({ path: out });
await browser.close();
