import { describe, expect, it } from "vitest";
import { LongPollingTransport } from "../../../node_modules/@microsoft/signalr/dist/esm/LongPollingTransport.js";
import { ServerSentEventsTransport } from "../../../node_modules/@microsoft/signalr/dist/esm/ServerSentEventsTransport.js";
import { WebSocketTransport } from "../../../node_modules/@microsoft/signalr/dist/esm/WebSocketTransport.js";
import { hubTransport } from "../../../src/core/hubTransport";

// a production build renames classes, so the real transports are also checked under a minified name
const minified = (Base: any) => {
    const a = class extends Base {};
    Object.defineProperty(a, "name", { value: "a" });
    return a as any;
};
const connectionWith = (transport: unknown) => ({ connection: { transport } }) as any;

describe("hubTransport", () => {
    const cases = [
        ["WebSockets", WebSocketTransport, [null, null, null, false, null, {}]],
        ["ServerSentEvents", ServerSentEventsTransport, [null, undefined, null, {}]],
        ["LongPolling", LongPollingTransport, [null, null, {}]],
    ] as const;

    for (const [name, Transport, args] of cases) {
        it(`names ${name} from the real SignalR transport`, () => {
            expect(hubTransport(connectionWith(new (Transport as any)(...args)))).toBe(name);
        });
        it(`still names ${name} after the class is minified`, () => {
            expect(hubTransport(connectionWith(new (minified(Transport))(...args)))).toBe(name);
        });
    }

    it("says unknown when there is no transport", () => {
        expect(hubTransport(connectionWith(undefined))).toBe("unknown");
    });
});
