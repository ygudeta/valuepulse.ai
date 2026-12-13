#!/usr/bin/env node
// Loads an agent organization folder into ValuePulse (Access management → Agents).
//   VP_TOKEN=<your own sign-in token> node scripts/import-agents.mjs <folder> <api url> [--apply]
// Without --apply it is a dry run that writes nothing. It reads only bots/<bot>/{profile.json,charter.md,avatar.png},
// ORG.md and routing.json: never identity or secret folders. The token is never stored or printed.
import { existsSync, lstatSync, readdirSync, readFileSync } from "node:fs";
import { join } from "node:path";

const [folder, api, flag] = process.argv.slice(2);
const token = process.env.VP_TOKEN;
if (!folder || !api || !token) {
    console.error("Usage: VP_TOKEN=<your sign-in token> node scripts/import-agents.mjs <folder> <api url> [--apply]");
    process.exit(2);
}
const url = new URL("/access/agents/import", api);
if (url.protocol != "https:" && !["localhost", "127.0.0.1"].includes(url.hostname)) {
    console.error("Use https, so your token is not sent in the clear.");
    process.exit(2);
}

// plain files only: a link could point at something this script must not send
const read = (path, encoding = "utf8") => (existsSync(path) && lstatSync(path).isFile() ? readFileSync(path, encoding) : null);

const bots = readdirSync(join(folder, "bots"), { withFileTypes: true })
    .filter((d) => d.isDirectory())
    .flatMap((d) => {
        const dir = join(folder, "bots", d.name);
        const profileJson = read(join(dir, "profile.json"));
        if (!profileJson) return [];
        const p = JSON.parse(profileJson);
        const avatar = read(join(dir, "avatar.png"), "base64");
        return [{
            bot: p.bot ?? d.name,
            name: p.name,
            title: p.title,
            role: p.role,
            platformWork: p.platform_work,
            trendTopics: p.trend_topics,
            trendSources: p.trend_sources,
            displayName: p.display_name,
            kind: p.kind,
            charter: read(join(dir, "charter.md")),
            avatar: avatar ? `data:image/png;base64,${avatar}` : null,
            profileJson,
        }];
    });

const routing = read(join(folder, "routing.json"));
const res = await fetch(url, {
    method: "POST",
    redirect: "error",
    headers: { "Content-Type": "application/json", Authorization: `Bearer ${token}` },
    body: JSON.stringify({ bots, org: read(join(folder, "ORG.md")), routing: routing ? JSON.parse(routing) : null, dryRun: flag != "--apply" }),
});
console.log(res.status, JSON.stringify(await res.json().catch(() => null), null, 2));
process.exit(res.ok ? 0 : 1);
