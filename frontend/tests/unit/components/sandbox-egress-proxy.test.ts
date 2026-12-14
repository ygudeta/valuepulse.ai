import { describe, expect, it } from "vitest";
// @ts-ignore: a plain Node script that runs inside the sandbox's proxy container
import proxy from "../../../../deploy/sandbox/egress-proxy.js";

const { isPublic, parseAllowed, isAllowedName, resolve } = proxy;
const answers =
    (...addresses: string[]) =>
    async () =>
        addresses.map((address) => ({ address }));

describe("sandbox egress proxy", () => {
    it("never reaches private, loopback, link-local or metadata addresses", () => {
        for (const a of ["127.0.0.1", "10.1.2.3", "172.17.0.1", "192.168.65.2", "169.254.169.254", "100.64.0.1", "0.0.0.0", "::1", "::ffff:127.0.0.1"])
            expect(isPublic(a), a).toBe(false);
        expect(isPublic("93.184.216.34")).toBe(true);
    });

    it("reaches only the named hosts on an allow list; a wildcard covers subdomains only", () => {
        const allowed = parseAllowed("registry.example.org,\n*.example.net");
        expect(isAllowedName("allowlist", allowed, "Registry.Example.org.")).toBe(true);
        expect(isAllowedName("allowlist", allowed, "a.example.net")).toBe(true);
        for (const host of ["example.net", "evilexample.net", "example.com"]) expect(isAllowedName("allowlist", allowed, host), host).toBe(false);
    });

    it("refuses an allowed name that points at a private address, also when open", async () => {
        await expect(resolve("allowlist", ["a.example.org"], "a.example.org", 443, answers("10.0.0.5"))).rejects.toThrow();
        await expect(resolve("open", [], "a.example.org", 443, answers("93.184.216.34", "127.0.0.1"))).rejects.toThrow();
    });

    it("keeps other ports closed on an allow list and open when the network is open", async () => {
        await expect(resolve("allowlist", ["a.example.org"], "a.example.org", 5432, answers("93.184.216.34"))).rejects.toThrow();
        await expect(resolve("open", [], "a.example.org", 5432, answers("93.184.216.34"))).resolves.toBe("93.184.216.34");
    });
});
