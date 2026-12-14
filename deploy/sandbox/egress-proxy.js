// The only way out of a sandbox with the network policy "Allow list" or "Open".
// Refuses every address that is not public (host, other containers, application services, cloud metadata), and on an
// allow list every host that is not named. It connects to the address it checked, so a name can't change in between.
"use strict";
const http = require("node:http");
const net = require("node:net");
const dns = require("node:dns");

const blocked = new net.BlockList();
for (const [address, prefix] of [
    ["0.0.0.0", 8], ["10.0.0.0", 8], ["100.64.0.0", 10], ["127.0.0.0", 8], ["169.254.0.0", 16], ["172.16.0.0", 12],
    ["192.0.0.0", 24], ["192.0.2.0", 24], ["192.168.0.0", 16], ["198.18.0.0", 15], ["198.51.100.0", 24], ["203.0.113.0", 24],
    ["224.0.0.0", 4], ["240.0.0.0", 4],
])
    blocked.addSubnet(address, prefix, "ipv4");

/** IPv4 only: the sandbox networks have no IPv6, so anything else is refused. */
const isPublic = (address) => net.isIPv4(address) && !blocked.check(address, "ipv4");

/** Names separated by commas, spaces or lines. "*.example.org" covers its subdomains, not the name itself. */
const parseAllowed = (text) => String(text || "").toLowerCase().split(/[\s,]+/).filter(Boolean);

const isAllowedName = (mode, allowed, host) => {
    if (mode === "open") return true;
    const name = String(host).toLowerCase().replace(/\.$/, "");
    return allowed.some((a) => (a.startsWith("*.") ? name.endsWith(a.slice(1)) : name === a));
};

/** The address to connect to, or an error saying why not. */
const resolve = async (mode, allowed, host, port, lookup = dns.promises.lookup) => {
    if (!isAllowedName(mode, allowed, host)) throw new Error("This host is not on the template's allow list.");
    if (mode !== "open" && port !== 80 && port !== 443) throw new Error("Only ports 80 and 443 are open on an allow list.");
    const found = await lookup(host, { all: true, family: 4 });
    if (!found.length || !found.every((f) => isPublic(f.address))) throw new Error("This address is not reachable from a sandbox.");
    return found[0].address;
};

const serve = (mode, allowed, port = 3128) => {
    const server = http.createServer(async (req, res) => {
        try {
            const url = new URL(req.url);
            if (url.protocol !== "http:") throw new Error("Not supported.");
            const target = Number(url.port || 80);
            const address = await resolve(mode, allowed, url.hostname, target);
            const headers = { ...req.headers, host: url.host };
            delete headers["proxy-authorization"];
            delete headers["proxy-connection"];
            const out = http.request({ host: address, port: target, method: req.method, path: url.pathname + url.search, headers }, (answer) => {
                res.writeHead(answer.statusCode, answer.headers);
                answer.pipe(res);
            });
            out.on("error", () => res.destroy());
            req.pipe(out);
        } catch (e) {
            res.writeHead(403, { "content-type": "text/plain" });
            res.end(e.message + "\n");
        }
    });
    server.on("connect", async (req, client, head) => {
        client.on("error", () => {});
        try {
            const [, host, target] = /^([^:]+):(\d+)$/.exec(req.url) || [];
            if (!host) throw new Error("Not supported.");
            const address = await resolve(mode, allowed, host, Number(target));
            const upstream = net.connect(Number(target), address, () => {
                client.write("HTTP/1.1 200 Connection Established\r\n\r\n");
                upstream.write(head);
                upstream.pipe(client);
                client.pipe(upstream);
            });
            upstream.on("error", () => client.destroy());
            client.on("close", () => upstream.destroy());
        } catch {
            client.end("HTTP/1.1 403 Forbidden\r\n\r\n");
        }
    });
    return server.listen(port, "0.0.0.0");
};

module.exports = { isPublic, parseAllowed, isAllowedName, resolve };

if (require.main === module) serve(process.env.VP_MODE === "open" ? "open" : "allowlist", parseAllowed(process.env.VP_ALLOWED));
