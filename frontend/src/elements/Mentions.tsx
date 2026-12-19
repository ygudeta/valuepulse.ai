import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { usageText } from "@modules/products/Trust";

/**
 * "@" in every PulseIQ composer (the main chat and the in-context panels): one list with two groups, Data (360 and
 * asset products, plus whatever else the host can search) and People (colleagues and teams). ↑/↓ move, Enter or
 * Tab picks, Esc closes. Picking writes "@Name " into the text; the host decides what else a pick means (a product
 * becomes the request's data context, a person stays a mention in the text).
 */
export type MentionHit = {
    group: "data" | "people";
    /** product | asset | dashboard | kpi | table | file | person | team */
    kind: string;
    id: string;
    name: string;
    subtitle?: string;
    route?: string;
    /** trust signals of an asset or data product (counts only): certified first, deprecated marked */
    certified?: boolean;
    deprecated?: VPTypeProducts.Deprecation | null;
    usage?: VPTypeProducts.Usage | null;
};
export type MentionState = { at: number; q: string; hits: Array<MentionHit>; index: number; loading: boolean };

const ICON: Record<string, string> = {
    product: "vp:i-[solar--widget-6-bold-duotone] vp:text-primary",
    asset: "vp:i-[solar--database-bold-duotone] vp:text-info",
    dashboard: "vp:i-[solar--chart-square-bold-duotone] vp:text-secondary",
    kpi: "vp:i-[solar--graph-up-bold-duotone] vp:text-success",
    table: "vp:i-[solar--server-square-bold-duotone] vp:text-warning",
    file: "vp:i-[solar--file-text-bold-duotone] vp:text-base-content/60",
    person: "vp:i-[solar--user-circle-bold-duotone] vp:text-accent",
    team: "vp:i-[solar--users-group-rounded-bold-duotone] vp:text-accent",
};
const LABEL = (kind: string) =>
    ({
        product: $L.l2825,
        asset: $L.l3012,
        dashboard: $L.l3013,
        kpi: $L.l3014,
        table: $L.l2165,
        file: $L.l3015,
        person: $L.l6362,
        team: $L.l6363,
    })[kind] ?? kind;

const list = (r: any): Array<any> => (Array.isArray(r) ? r : Array.isArray(r?.data) ? r.data : []);

/** Data: the 360 and asset products the person may find (the catalog search behind WorkIQ's "@") */
/** the catalog search needs three letters: "@" or "@ac" lists the 360 products whose name has what was typed */
export const catalogQuery = (q: string) => {
    const t = q.trim();
    return t.length < 3
        ? { q: "360", keep: (name: string) => !t || name.toLowerCase().includes(t.toLowerCase()) }
        : { q: t, keep: () => true };
};
export const searchData = async (q: string): Promise<Array<MentionHit>> => {
    const c = catalogQuery(q);
    const hits = await $U.http
        .query({ method: "GET", url: "/workiq/mentions", params: { q: c.q }, background: true } as any)
        .catch(() => []);
    return list(hits)
        .filter((h) => (h?.kind == "product" || h?.kind == "asset") && h?.id && h?.name && c.keep(h.name))
        .slice(0, 6)
        .map((h) => ({
            group: "data",
            kind: h.kind,
            id: String(h.id),
            name: h.name,
            subtitle: h.subtitle,
            route: h.route,
            certified: !!h.certified,
            deprecated: h.deprecated ?? null,
            usage: h.usage ?? null,
        }));
};

let teamsCache: Array<{ key: string; name: string; members: number }> | null = null;
/** People: colleagues (never the support account or integrations) and the teams the person may see */
export const searchPeople = async (q: string): Promise<Array<MentionHit>> => {
    const t = q.trim().toLowerCase();
    const [people, teams] = await Promise.all([
        $U.http
            .query({ method: "GET", url: "/workiq/people", params: t ? { q: t } : {}, background: true } as any)
            .catch(() => []),
        teamsCache
            ? Promise.resolve(teamsCache)
            : $U.http
                  .query({ method: "GET", url: "/workiq/teams", background: true } as any)
                  .then((r) => (teamsCache = list(r)))
                  .catch(() => []),
    ]);
    return [
        ...list(people)
            .filter((p) => p?.id && p?.name && !/^valuepulse support/i.test(p.name))
            .slice(0, 5)
            .map((p) => ({ group: "people" as const, kind: "person", id: String(p.id), name: p.name, subtitle: p.email })),
        ...list(teams)
            .filter((x) => x?.name && (!t || String(x.name).toLowerCase().includes(t)))
            .slice(0, 3)
            .map((x) => ({
                group: "people" as const,
                kind: "team",
                id: String(x.key),
                name: x.name,
                subtitle: `${x.members ?? 0} ${x.members == 1 ? $L.l6462 : $L.l6364}`, // "1 person", not "1 people"
            })),
    ];
};

/** One composer's "@" state: find it before the caret, search, keys, and the text after a pick. */
export const createMentions = (search: { data?: (q: string) => Promise<Array<MentionHit>>; people?: boolean } = {}) => {
    let state: MentionState | null = null,
        timer: number | undefined;
    const api = {
        get state() {
            return state;
        },
        close: () => void (state = null),
        /** after typing or moving the caret: "@name…" right before it opens the list */
        find: (box: HTMLTextAreaElement) => {
            const before = box.value.slice(0, box.selectionStart ?? box.value.length);
            const mt = before.match(/(^|\s)@([^@\n]{0,40})$/);
            if (!mt) return void (state = null);
            const q = mt[2]!;
            state = { at: before.length - q.length - 1, q, hits: state?.hits ?? [], index: 0, loading: true };
            clearTimeout(timer);
            timer = window.setTimeout(async () => {
                const [data, people] = await Promise.all([
                    (search.data ?? searchData)(q).catch(() => []),
                    search.people === false ? Promise.resolve([]) : searchPeople(q).catch(() => []),
                ]);
                if (state?.q != q) return;
                // Data first, then People: the order the list shows them in (the index walks the same order)
                state.hits = [...data.map((h) => ({ ...h, group: "data" as const })), ...people];
                state.index = 0;
                state.loading = false;
                m.redraw();
            }, 160);
        },
        /** ↑/↓, Enter/Tab, Esc while the list is open; true when the key was the list's */
        key: (e: KeyboardEvent, pick: (hit: MentionHit) => void) => {
            const s = state;
            if (!s) return false;
            if (e.key == "Escape") return (e.preventDefault(), (state = null), true);
            if (!s.hits.length) return false;
            if (e.key == "ArrowDown" || e.key == "ArrowUp") {
                e.preventDefault();
                s.index = (s.index + (e.key == "ArrowDown" ? 1 : s.hits.length - 1)) % s.hits.length;
                return true;
            }
            if (e.key == "Enter" || e.key == "Tab") {
                e.preventDefault();
                pick(s.hits[s.index]!);
                return true;
            }
            return false;
        },
        /** the text with "@q" replaced by "@Name " and where the caret goes */
        apply: (value: string, hit: MentionHit) => {
            const s = state!;
            const after = value.slice(s.at + 1 + s.q.length).replace(/^\s+/, "");
            state = null;
            return { value: `${value.slice(0, s.at)}@${hit.name} ${after}`, caret: s.at + hit.name.length + 2 };
        },
    };
    return api;
};

/** The list: "Data" and "People" headers, the active row highlighted (role=listbox for screen readers). */
export const MentionList: m.Component<{ state: MentionState | null; onPick: (hit: MentionHit) => void }> = {
    view: ({ attrs: { state, onPick } }) => {
        if (!state) return null;
        const row = (h: MentionHit) => {
            const i = state.hits.indexOf(h);
            return (
                <button
                    type="button"
                    role="option"
                    aria-selected={i == state.index ? "true" : "false"}
                    data-active={i == state.index ? "" : undefined}
                    data-kind={h.kind}
                    onmousedown={(e: Event) => (e.preventDefault(), onPick(h))}
                >
                    <i class={ICON[h.kind] ?? ICON.file} />
                    <span>
                        <b>
                            {h.name}
                            {h.certified && <em data-mention-badge="certified">{$L.l141}</em>}
                            {h.deprecated && <em data-mention-badge="deprecated">{$L.l14231}</em>}
                        </b>
                        <small>
                            {LABEL(h.kind)}
                            {h.subtitle && h.subtitle != h.name ? ` · ${h.subtitle}` : ""}
                        </small>
                        {h.deprecated && (
                            <small data-mention-deprecation>
                                {h.deprecated.reason}
                                {h.deprecated.replacementName ? ` · ${$L.l14245.replace("%name%", h.deprecated.replacementName)}` : ""}
                            </small>
                        )}
                        {h.usage && <small data-mention-usage>{usageText(h.usage)}</small>}
                    </span>
                </button>
            );
        };
        const data = state.hits.filter((h) => h.group == "data"),
            people = state.hits.filter((h) => h.group == "people");
        return (
            <div data-mention-list data-chat-mentions role="listbox" aria-label={$L.l6365}>
                {state.loading && !state.hits.length ? (
                    <small>{$L.l3018}</small>
                ) : !state.hits.length ? (
                    <small>
                        {$L.l3020} “{state.q}”
                    </small>
                ) : (
                    <>
                        {data.length > 0 && <small data-mention-group>{$L.l6366}</small>}
                        {data.map(row)}
                        {people.length > 0 && <small data-mention-group>{$L.l6367}</small>}
                        {people.map(row)}
                    </>
                )}
            </div>
        );
    },
};
