"use strict";
const test = require("node:test");
const assert = require("node:assert");
const { isPublic, parseAllowed, isAllowedName, resolve } = require("./egress-proxy.js");

const answers = (...addresses) => async () => addresses.map((address) => ({ address }));

test("private, loopback, link-local and metadata addresses are never reachable", () => {
    for (const a of ["127.0.0.1", "10.1.2.3", "172.17.0.1", "192.168.65.2", "169.254.169.254", "100.64.0.1", "0.0.0.0", "::1", "::ffff:127.0.0.1"])
        assert.strictEqual(isPublic(a), false, a);
    assert.strictEqual(isPublic("93.184.216.34"), true);
});

test("an allow list names hosts; a wildcard covers subdomains only", () => {
    const allowed = parseAllowed("registry.example.org,\n*.example.net");
    assert.strictEqual(isAllowedName("allowlist", allowed, "Registry.Example.org."), true);
    assert.strictEqual(isAllowedName("allowlist", allowed, "a.example.net"), true);
    assert.strictEqual(isAllowedName("allowlist", allowed, "example.net"), false);
    assert.strictEqual(isAllowedName("allowlist", allowed, "evilexample.net"), false);
    assert.strictEqual(isAllowedName("allowlist", allowed, "example.com"), false);
});

test("an allowed name that points at a private address is refused, on an allow list and when open", async () => {
    await assert.rejects(resolve("allowlist", ["a.example.org"], "a.example.org", 443, answers("10.0.0.5")));
    await assert.rejects(resolve("open", [], "a.example.org", 443, answers("93.184.216.34", "127.0.0.1")));
});

test("other ports are closed on an allow list and open when the network is open", async () => {
    await assert.rejects(resolve("allowlist", ["a.example.org"], "a.example.org", 5432, answers("93.184.216.34")));
    assert.strictEqual(await resolve("open", [], "a.example.org", 5432, answers("93.184.216.34")), "93.184.216.34");
});
