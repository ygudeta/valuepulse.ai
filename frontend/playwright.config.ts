import { defineConfig, devices } from "@playwright/test";

const PORT = process.env.VITE_SERVER_PORT || "7771";

export default defineConfig({
    testDir: "./tests/e2e",
    fullyParallel: true,
    forbidOnly: !!process.env.CI,
    retries: process.env.CI ? 2 : 0,
    workers: process.env.CI ? 1 : undefined,
    reporter: [["list"], ["html", { open: "never", outputFolder: "playwright-report" }]],
    use: {
        baseURL: `https://localhost:${PORT}`,
        ignoreHTTPSErrors: true,
        trace: "on-first-retry",
        screenshot: "only-on-failure",
        // Optional: set PW_CHANNEL=chrome or PW_CHANNEL=msedge to use a system browser.
        ...(process.env.PW_CHANNEL ? { channel: process.env.PW_CHANNEL } : {}),
    },
    projects: [{ name: "chromium", use: { ...devices["Desktop Chrome"] } }],
    webServer: {
        command: "npm run dev",
        url: `https://localhost:${PORT}`,
        reuseExistingServer: !process.env.CI,
        timeout: 120_000,
        ignoreHTTPSErrors: true,
    },
});
