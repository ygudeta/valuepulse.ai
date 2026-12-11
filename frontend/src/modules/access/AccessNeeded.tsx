import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { RequestForm } from "@modules/access/DataAccess";

/**
 * "Access needed" panel: shown in place of a page (Explorer on a product or table, a product's data tabs) when the
 * person can't read the data. Names what is locked and why in one sentence, offers one prefilled action (request,
 * withdraw, request again), the owner by name, and something useful they can still open. Calm info styling: nothing
 * went wrong, access just hasn't been given yet. State comes from GET /access/data/state.
 */
type State = {
    state: "ok" | "not-found" | "technical" | "confidential" | "restricted" | "no-data-role" | "pending" | "ended";
    canRead: boolean;
    canRequest: boolean;
    product?: {
        id: number;
        name: string;
        kit: string;
        sensitivity: string;
        domain?: { id: string; name: string; symbol?: string; color?: string };
    };
    owner?: { id: number; name: string; email?: string };
    maxDays: number;
    request?: { id: number; created: string };
    endedAt?: string;
};

const api = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http
        .query<any>({ url, method, ...(body !== undefined ? { body } : {}), background: true } as any)
        .then((r: any) => (r?.data !== undefined && !Array.isArray(r) ? r.data : r) as T);
const fmt = (s?: string) =>
    s ? new Date(s).toLocaleDateString(undefined, { month: "short", day: "numeric", year: "numeric" }) : "";
const sensLabel = (v: string) => (v == "restricted" ? $L.l960 : v == "confidential" ? $L.l1469 : $L.l1468);
const sensIcon = (v: string) =>
    v == "restricted"
        ? "vp:i-[hugeicons--square-lock-02]"
        : v == "confidential"
          ? "vp:i-[hugeicons--view-off-slash]"
          : "vp:i-[hugeicons--building-03]";

/** Fetch the access state for a product or table (null while loading). */
export const accessState = (q: { productId?: number | string; tableId?: string }) =>
    api<State>(
        `/access/data/state?${q.productId != null ? `productId=${q.productId}` : `tableId=${encodeURIComponent(q.tableId ?? "")}`}`,
    );

export const AccessNeeded: m.ClosureComponent<{
    productId?: number | string;
    tableId?: string;
    /** inside the product's own drawer: no link to its description (the Details tab is right there) */
    inProduct?: boolean;
    /** called when access turns out to be fine (e.g. after an approval), so the page can load normally */
    onok?: () => void;
}> = ({ attrs }) => {
    let st: State | null = null,
        form = false,
        busy = false;
    const load = () =>
        accessState(attrs)
            .then((r) => {
                st = r;
                if (r.canRead || r.state == "ok") attrs.onok?.();
            })
            .catch(() => (st = { state: "not-found" } as State))
            .finally(() => m.redraw());
    load();
    const openDesc = async () => {
        const { ProductRecords } = await import("@modules/products/ProductRecords");
        $U.dialog.open(ProductRecords, {
            entity: { id: String(st!.product!.id), name: st!.product!.name } as any,
            tab: "details",
        });
    };
    return {
        view: () => {
            if (!st) return <div class="AccessNeeded" data-loading="true" />;
            const p = st.product,
                reason =
                    st.state == "confidential"
                        ? $L.l5201.replace("%days%", String(st.maxDays))
                        : st.state == "restricted"
                          ? $L.l5202.replace("%days%", String(st.maxDays))
                          : st.state == "no-data-role"
                            ? $L.l5203
                            : st.state == "pending"
                              ? $L.l5204
                                    .replace("%date%", fmt(st.request?.created))
                                    .replace("%owner%", st.owner?.name ?? "")
                              : st.state == "ended"
                                ? st.endedAt
                                    ? $L.l5205.replace("%date%", fmt(st.endedAt))
                                    : $L.l5206
                                : st.state == "technical"
                                  ? $L.l5207
                                  : $L.l5208;
            return (
                <div class="AccessNeeded" data-state={st.state}>
                    <span data-an-icon>
                        <i class="vp:i-[hugeicons--square-lock-02]" />
                    </span>
                    {p ? (
                        <h3>
                            <b>{p.name}</b>
                            {p.domain && (
                                <span data-an-domain>
                                    {p.domain.symbol && (
                                        <i
                                            class={p.domain.symbol}
                                            style={p.domain.color ? `color:${p.domain.color}` : undefined}
                                        />
                                    )}
                                    {p.domain.name}
                                </span>
                            )}
                            <span data-card-sens={p.sensitivity}>
                                <i class={sensIcon(p.sensitivity)} />
                                {sensLabel(p.sensitivity)}
                            </span>
                        </h3>
                    ) : (
                        <h3>
                            <b>{$L.l5200}</b>
                        </h3>
                    )}
                    <p>{reason}</p>
                    <div data-an-actions>
                        {st.state == "pending" ? (
                            [
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-sm"
                                    disabled={busy}
                                    onclick={() => {
                                        busy = true;
                                        api(`/access/data/requests/${st!.request!.id}/withdraw`, "POST", {})
                                            .then(() => {
                                                $U.toast.open({ type: "info", message: $L.l5218 });
                                                return load();
                                            })
                                            .finally(() => ((busy = false), m.redraw()));
                                    }}
                                >
                                    {$L.l5211}
                                </button>,
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-ghost vp:btn-sm"
                                    onclick={() => m.route.set("/access/requests")}
                                >
                                    {$L.l5212}
                                </button>,
                            ]
                        ) : st.canRequest && p ? (
                            <button type="button" class="vp:btn vp:btn-primary vp:btn-sm" onclick={() => (form = true)}>
                                <i class="vp:i-[hugeicons--key-01]" />
                                {st.state == "ended" ? $L.l5210 : $L.l5209}
                            </button>
                        ) : st.state == "technical" ? (
                            <button
                                type="button"
                                class="vp:btn vp:btn-primary vp:btn-sm"
                                onclick={() => m.route.set("/")}
                            >
                                <i class="vp:i-[hugeicons--ai-magic]" />
                                {$L.l5215}
                            </button>
                        ) : (
                            <button type="button" class="vp:btn vp:btn-sm" onclick={() => m.route.set("/products")}>
                                {$L.l5216}
                            </button>
                        )}
                        {st.owner?.email && p && st.state != "not-found" && (
                            <a
                                class="vp:btn vp:btn-ghost vp:btn-sm"
                                href={`mailto:${st.owner.email}?subject=${encodeURIComponent($L.l5219.replace("%name%", p.name))}`}
                            >
                                <i class="vp:i-[hugeicons--mail-01]" />
                                {$L.l5213.replace("%name%", st.owner.name)}
                            </a>
                        )}
                    </div>
                    {p && !attrs.inProduct && st.state != "not-found" && (
                        <button type="button" data-an-link onclick={openDesc}>
                            {$L.l5214} →
                        </button>
                    )}
                    {st.state == "technical" && (
                        <button type="button" data-an-link onclick={() => m.route.set("/products")}>
                            {$L.l5216} →
                        </button>
                    )}
                    {form &&
                        p &&
                        m(RequestForm, {
                            product: { id: p.id, name: p.name, kit: p.kit },
                            close: () => (form = false),
                            done: () => {
                                form = false;
                                $U.toast.open({ type: "success", message: $L.l5217 });
                                load();
                            },
                        })}
                </div>
            );
        },
    };
};
