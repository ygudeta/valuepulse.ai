import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { DialogControls } from "@elements/DialogControls";

type Connection = { id: number; name: string; platform: string };
type Suggestion = { connectionId: number | null; target: string; connections: Array<Connection> };
type Choice = { connectionId: number; target: string; sheet: string };

interface Attrs extends VPTypeApp.DialogAttributes {
    suggestion: Suggestion;
    sheets: Array<string>;
    sheet: string;
    done: (choice: Choice | null) => void;
}

/** File › Save sheet to database: which connection, which sheet, under what name. */
const SaveToDatabaseDialog: m.ClosureComponent<Attrs> = ({ attrs }) => {
    (attrs as Required<VPTypeApp.DialogAttributes>)._screen.size = "small";
    const s = attrs.suggestion;
    let connectionId = s.connectionId ?? s.connections[0]?.id ?? 0,
        target = s.target,
        sheet = attrs.sheet,
        chosen = false;
    const ok = () => {
        if (!connectionId || !target.trim()) return;
        chosen = true;
        $U.dialog.close(attrs);
        attrs.done({ connectionId, target: target.trim(), sheet });
    };
    return {
        onremove: () => chosen || attrs.done(null),
        view: () => (
            <article data-save-to-db>
                <header>
                    <h3 class="vp:text-xl">{$L.l2527}</h3>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <div>
                    <p>{$L.l2528}</p>
                    <label>
                        <span>{$L.l2529}</span>
                        <select onchange={(e: Event) => (connectionId = +(e.target as HTMLSelectElement).value)}>
                            {s.connections.map((c) => (
                                <option value={c.id} selected={c.id == connectionId}>
                                    {c.name} ({c.platform})
                                </option>
                            ))}
                        </select>
                    </label>
                    {attrs.sheets.length > 1 && (
                        <label>
                            <span>{$L.l2530}</span>
                            <select onchange={(e: Event) => (sheet = (e.target as HTMLSelectElement).value)}>
                                {attrs.sheets.map((n) => (
                                    <option value={n} selected={n == sheet}>
                                        {n}
                                    </option>
                                ))}
                            </select>
                        </label>
                    )}
                    <label>
                        <span>{$L.l2531}</span>
                        <input
                            type="text"
                            value={target}
                            placeholder="schema.table_name"
                            oninput={(e: InputEvent) => (target = (e.target as HTMLInputElement).value)}
                            onkeydown={(e: KeyboardEvent) => void (e.key == "Enter" && ok())}
                        />
                    </label>
                    <small>{$L.l2532}</small>
                </div>
                <footer>
                    <button type="button" class="vp:btn vp:btn-ghost" onclick={() => $U.dialog.close(attrs)}>
                        {$L.l080}
                    </button>
                    <button
                        type="button"
                        class="vp:btn vp:btn-primary"
                        disabled={!connectionId || !target.trim()}
                        onclick={ok}
                    >
                        {$L.l2533}
                    </button>
                </footer>
            </article>
        ),
    };
};

type Editor = { execute: (c: string, p?: any) => Promise<any> };

/**
 * Sigma-style input table: the chosen sheet — including the columns and formulas added in WorkIQ — is saved by the
 * server from the stored file into the chosen connection as a table (created, or replaced if this file made it).
 */
export const saveSheetToDatabase = async (
    fileId: string,
    editor: () => Editor | undefined,
    saveFirst: () => Promise<void>,
) => {
    const api = `${$V.api.endpoints.root}/workiq/files/${fileId}/to-database`;
    const suggestion = (await fetch(api, { credentials: "include" }).then((r) => r.json())) as Suggestion;
    if (!suggestion?.connections?.length) return $U.toast.open({ type: "error", message: $L.l2534 });
    const doc = await editor()
        ?.execute("document.inspect", {})
        .catch(() => null);
    const sheets: Array<string> = (doc?.sheets ?? []).map((x: any) => String(x.name ?? x)).filter(Boolean);
    const active = String(doc?.activeSheet ?? doc?.sheet ?? sheets[0] ?? "");
    const choice = await new Promise<Choice | null>((done) =>
        $U.dialog.open(SaveToDatabaseDialog, { suggestion, sheets, sheet: active, done } as Attrs),
    );
    if (!choice) return;
    $U.toast.open({ type: "info", message: `${$L.l2535} ${choice.target}…` });
    try {
        await saveFirst();
        const res = await fetch(api, {
            method: "POST",
            credentials: "include",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify(choice),
        });
        const out = await res.json().catch(() => null);
        if (!res.ok) throw new Error(out?.message ?? res.statusText);
        $U.toast.open({
            type: "success",
            message: `${out.replaced ? $L.l2536 : $L.l2537} ${out.target} · ${Number(out.rows).toLocaleString()} ${$L.l2492} × ${out.columns.length}`,
        });
    } catch (e) {
        $U.toast.open({ type: "error", message: String((e as Error)?.message ?? e) });
    }
};
