import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { WorkIqMenu, type WorkIqMenuItem } from "@modules/workiq/WorkIqMenu";

/**
 * "Document tabs" on the left of a document, as in Google Docs. Each tab is its own Word file inside the document
 * (the document itself is the first tab), so a tab opens on its own, with its own page setup, history and comments.
 * Under each tab, its headings: the open tab's come live from the editor, the others' from the server.
 */
export type DocTab = {
    id: string;
    name: string;
    first: boolean;
    version: number;
    headings: Array<{ text: string; level: number }>;
};

const api = <T,>(method: string, url: string, body?: unknown) =>
    $U.http.query<T>({ method: method as any, url, body: body as any, background: true });

export const DocTabs: m.ClosureComponent<{
    docId: string;
    /** the open tab (its file id) */
    current: string;
    editor: () => any;
    canEdit: boolean;
    /** switch the editor to another tab (after saving), then optionally jump to a heading there */
    open: (tabId: string, heading?: string) => unknown;
    ask: (title: string, value?: string) => Promise<string | null>;
    confirm: (title: string, message: string, ok: string) => Promise<boolean>;
    close: () => void;
    /** the tabs, whenever they change (menus use the count) */
    changed?: (tabs: Array<DocTab>) => void;
}> = ({ attrs }) => {
    /** the latest attributes (a closure component's `attrs` stay those it was created with) */
    let A = attrs;
    let tabs: Array<DocTab> = [];
    let live: Array<{ block: number; level: number; text: string }> = [];
    let at = -1;
    let menu = "";
    let busy = false;
    let lastLive = "";
    let shown = A.current;

    const load = async () => {
        try {
            tabs = (await api<Array<DocTab>>("GET", `/workiq/files/${A.docId}/tabs`)) ?? [];
            A.changed?.(tabs);
        } catch {
            tabs = [];
        }
        m.redraw();
    };
    /** the open tab's headings and where the cursor is, straight from the editor */
    const poll = async () => {
        const e = A.editor();
        if (!e?.execute || document.hidden) return;
        const [t, d]: [any, any] = await Promise.all([
            e.execute("link.targets", {}).catch(() => null),
            e.docInspect?.({}).catch(() => null),
        ]);
        live = (t?.headings ?? []).filter((h: any) => h.level <= 3 && String(h.text ?? "").trim());
        at = d?.selection?.anchor?.story == "body" ? (d.selection.anchor.path?.[0] ?? -1) : at;
        const key = JSON.stringify([live, at]);
        if (key != lastLive) ((lastLive = key), m.redraw());
    };
    load();
    const timer = window.setInterval(poll, 1500);
    // other people's edits (and this tab's saves) reach the other tabs' headings
    const slow = window.setInterval(() => !document.hidden && load(), 30000);

    const go = async (block: number) => {
        const e = A.editor();
        // come from the end so the editor scrolls the spot to the top of the screen
        await e?.execute("caret.docEnd", {}).catch(() => null);
        await e?.execute("caret.set", { pos: { story: "body", path: [block], off: 0 } }).catch(() => null);
        poll();
    };
    const run = async (f: () => Promise<unknown>) => {
        busy = true;
        try {
            await f();
        } catch (e: any) {
            $U.toast.open({ type: "info", message: e?.response?.message ?? String(e?.message ?? e) });
        } finally {
            busy = false;
            await load();
        }
    };
    const add = () =>
        run(async () => {
            const t = await api<DocTab>("POST", `/workiq/files/${A.docId}/tabs`, {});
            if (t?.id) A.open(t.id);
        });
    const rename = async (t: DocTab) => {
        const name = (await A.ask($L.l5016, t.name))?.trim();
        if (name && name != t.name) run(() => api("PATCH", `/workiq/files/${A.docId}/tabs/${t.id}`, { name }));
    };
    const move = (t: DocTab, by: number) =>
        run(() => api("PATCH", `/workiq/files/${A.docId}/tabs/${t.id}`, { move: by }));
    const remove = async (t: DocTab) => {
        if (!(await A.confirm($L.l5017.replace("%name%", t.name), $L.l5018, $L.l045))) return;
        run(async () => {
            await api("DELETE", `/workiq/files/${A.docId}/tabs/${t.id}`);
            if (t.id == A.current) A.open(A.docId);
        });
    };

    return {
        onremove: () => (clearInterval(timer), clearInterval(slow)),
        // another tab opened: the one left behind may have new headings (its save just went in)
        onupdate: ({ attrs: a }) => {
            A = a;
            if (a.current != shown) ((shown = a.current), (live = []), setTimeout(load, 1500));
        },
        view: ({ attrs: latest }) => {
            A = latest;
            const later = tabs.filter((t) => !t.first);
            return (
                <nav data-doc-tabs aria-label={$L.l5013}>
                    <header>
                        <button type="button" data-tabs-close title={$L.l5020} aria-label={$L.l5020} onclick={A.close}>
                            <i class="vp:i-[solar--arrow-left-linear]" />
                        </button>
                    </header>
                    <div data-tabs-title>
                        <b>{$L.l5013}</b>
                        {A.canEdit && (
                            <button type="button" title={$L.l5021} aria-label={$L.l5021} onclick={add} disabled={busy}>
                                <i class="vp:i-[solar--add-circle-linear]" />
                            </button>
                        )}
                    </div>
                    <ul>
                        {tabs.map((t) => {
                            const open = t.id == A.current;
                            const heads = open ? live : t.headings.map((h) => ({ ...h, block: -1 }));
                            const i = later.findIndex((x) => x.id == t.id);
                            // the heading the cursor is in or below
                            const here = open ? heads.filter((h) => h.block <= at).pop()?.block : undefined;
                            return (
                                <li data-tab aria-current={open ? "true" : undefined}>
                                    <div data-tab-row>
                                        <button
                                            type="button"
                                            data-tab-name
                                            onclick={() => (open ? go(0) : A.open(t.id))}
                                            ondblclick={() => A.canEdit && rename(t)}
                                        >
                                            <i class="vp:i-[solar--document-text-linear]" />
                                            <span class="vp:truncate">{t.name}</span>
                                        </button>
                                        {A.canEdit && (
                                            <div class="vp:relative">
                                                <button
                                                    type="button"
                                                    data-tab-more
                                                    title={$L.l4668}
                                                    aria-label={$L.l4668}
                                                    onclick={() => (menu = menu == t.id ? "" : t.id)}
                                                >
                                                    <i class="vp:i-[solar--menu-dots-bold] vp:rotate-90" />
                                                </button>
                                                {menu == t.id &&
                                                    m(
                                                        "div[data-tab-menu]",
                                                        m(WorkIqMenu, {
                                                            close: () => (menu = ""),
                                                            items: [
                                                                {
                                                                    label: $L.l5022,
                                                                    icon: "vp:i-[solar--pen-new-square-linear]",
                                                                    run: () => rename(t),
                                                                },
                                                                !t.first && i > 0
                                                                    ? {
                                                                          label: $L.l5027,
                                                                          icon: "vp:i-[solar--arrow-up-linear]",
                                                                          run: () => move(t, -1),
                                                                      }
                                                                    : false,
                                                                !t.first && i < later.length - 1
                                                                    ? {
                                                                          label: $L.l5028,
                                                                          icon: "vp:i-[solar--arrow-down-linear]",
                                                                          run: () => move(t, 1),
                                                                      }
                                                                    : false,
                                                                !t.first
                                                                    ? {
                                                                          label: $L.l5024,
                                                                          icon: "vp:i-[solar--trash-bin-minimalistic-linear]",
                                                                          danger: true,
                                                                          run: () => remove(t),
                                                                      }
                                                                    : false,
                                                            ] as Array<WorkIqMenuItem | false>,
                                                        }),
                                                    )}
                                            </div>
                                        )}
                                    </div>
                                    {heads.length > 0 && (
                                        <ol data-tab-headings>
                                            {heads.map((h) => (
                                                <li data-level={h.level}>
                                                    <button
                                                        type="button"
                                                        aria-current={open && h.block == here ? "true" : undefined}
                                                        onclick={() => (open ? go(h.block) : A.open(t.id, h.text))}
                                                    >
                                                        {h.text}
                                                    </button>
                                                </li>
                                            ))}
                                        </ol>
                                    )}
                                </li>
                            );
                        })}
                    </ul>
                    {tabs.length == 1 && !live.length && <p data-tabs-hint>{$L.l5025}</p>}
                </nav>
            );
        },
    };
};

/** After a tab opens: wait for its editor, then put the cursor on the heading with this text. */
export const jumpToHeading = async (editor: () => any, text: string) => {
    for (let i = 0; i < 40; i++) {
        await new Promise((r) => setTimeout(r, 300));
        const e = editor();
        const t: any = await e?.execute?.("link.targets", {}).catch(() => null);
        const h = (t?.headings ?? []).find((x: any) => String(x.text).trim() == text.trim());
        if (h) {
            await e.execute("caret.docEnd", {}).catch(() => null);
            await e.execute("caret.set", { pos: { story: "body", path: [h.block], off: 0 } }).catch(() => null);
            return;
        }
    }
};
