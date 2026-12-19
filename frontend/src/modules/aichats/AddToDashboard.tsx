import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogControls } from "@elements/DialogControls";

export type AnswerVisual = { key: string; title: string; widget: VPTypeAIChats.AnswerWidget; featured: boolean };

/** Every visual in an answer that can become a widget: the report's charts first, then the evidence steps. */
export const answerVisuals = (chunks: Array<any>): Array<AnswerVisual> => {
    const out: Array<AnswerVisual> = [],
        seen = new Set<string>(),
        take = (c: any, featured: boolean) => {
            if (c?.type != "tabs") return;
            // answers saved before visuals carried their widget recipe: rebuild it from the SQL tab and the chart shown
            if (!c.widget?.sql) {
                const sql = (c.data ?? []).find((x: any) => x?.type == "sql")?.data,
                    shown = (c.data ?? []).find((x: any) => ["chart", "map", "kpis"].includes(x?.type)),
                    chartType =
                        shown?.type == "map"
                            ? "map"
                            : shown?.type == "kpis"
                              ? "kpi"
                              : shown?.type == "chart"
                                ? String(shown.data?.option?.series?.[0]?.type ?? shown.data?.view?.type ?? "bar")
                                : "table";
                if (!sql) return;
                c = { ...c, widget: { sql, chartType, title: c.title } };
            }
            const title = (/^\[\d+\]\s*(.*)$/.exec(c.title ?? "")?.[1] ?? c.title ?? c.widget.title ?? "").trim() || c.widget.title || "PulseIQ answer";
            if (seen.has(c.widget.sql)) return;
            seen.add(c.widget.sql);
            // a KPI keeps the "vs previous 30 days" computed with the answer, so the pinned card shows the same change
            const compare = c.widget.chartType == "kpi" ? (c.data ?? []).find((x: any) => x?.type == "kpis")?.data?.[0]?.compare : undefined;
            out.push({ key: c.id ?? String(out.length), title, widget: { ...c.widget, title, ...(compare ? { compare } : {}) }, featured });
        };
    chunks.forEach((c) => (c?.type == "evidence" ? (c.data ?? []).forEach((e: any) => take(e, false)) : take(c, true)));
    return out;
};

const typeIcon = (t: string) =>
    t == "map"
        ? "vp:i-[hugeicons--maps-location-01]"
        : t == "table"
          ? "vp:i-[hugeicons--table-01]"
          : t == "kpi"
            ? "vp:i-[hugeicons--dashboard-speed-01]"
            : t == "line" || t == "area"
              ? "vp:i-[hugeicons--chart-line-data-01]"
              : t == "pie" || t == "donut"
                ? "vp:i-[hugeicons--pie-chart]"
                : "vp:i-[hugeicons--chart-column]";

interface AddToDashboard extends VPTypeApp.DialogAttributes {
    productId?: number | string;
    /** Explorer: the table the query was written on (its data product runs the widgets) */
    repositoryId?: string;
    title: string;
    visuals: Array<AnswerVisual>;
}

/**
 * PulseIQ → PulseBI: put an answer's visuals on a new dashboard or a new page of an existing one. The widgets keep
 * their SQL, so the dashboard refreshes them; nobody has to ask the question again.
 */
export const AddToDashboard: m.ClosureComponent<AddToDashboard> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        // the report's own charts are picked; evidence steps can be added too
        picked = new Set(attrs.visuals.filter((v) => v.featured).map((v) => v.key)),
        form = { mode: "new" as "new" | "existing", name: attrs.title, boardId: "", page: attrs.title, search: "" },
        status = { busy: false },
        boards = $U.http.collection<{ id: string; name: string; description?: string; counts?: { widgets?: number } }>({
            path: $V.api.endpoints.bi.collection,
        });
    let done = undefined as undefined | { id: string; name: string; added: number; refreshed: boolean };
    if (!picked.size) attrs.visuals.forEach((v) => picked.add(v.key));
    dialog._screen.size = "medium";
    boards.get();
    const valid = () => picked.size > 0 && (form.mode == "new" ? form.name.trim() != "" : form.boardId != ""),
        submit = () => {
            if (!valid() || status.busy) return;
            status.busy = true;
            $U.http
                .query<any>({
                    method: "POST",
                    url: $V.api.endpoints.bi.fromAnswer,
                    background: true,
                    body: {
                        boardId: form.mode == "existing" ? form.boardId : undefined,
                        name: form.mode == "new" ? form.name.trim() : undefined,
                        page: form.page.trim() || attrs.title,
                        productId: Number(attrs.productId) || 0,
                        repositoryId: attrs.repositoryId,
                        widgets: attrs.visuals.filter((v) => picked.has(v.key)).map((v) => v.widget),
                    },
                } as any)
                .then((res: any) => (done = res?.data ?? res))
                .catch((e: any) => $U.toast.open({ type: "warning", message: e?.response?.message ?? e?.message ?? $L.l1923 }))
                .finally(() => ((status.busy = false), m.redraw()));
        };
    return {
        view: () => {
            const needle = form.search.trim().toLowerCase(),
                list = (boards.data || []).filter((b) => !needle || (b.name || "").toLowerCase().includes(needle));
            return (
                <article class="AddToDashboard">
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l1904}</h3>
                            <small class="vp:opacity-70">{$L.l1913}</small>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    {done ? (
                        <section data-add-done>
                            <i class={$A.icons.ui.checkCircle} />
                            <p>
                                {$L.l1922} <b>{done.name}</b> · {done.added} widget{done.added == 1 ? "" : "s"}
                            </p>
                            {m(
                                m.route.Link,
                                {
                                    class: "vp:btn vp:btn-primary",
                                    href: $V.routes.list.biboard,
                                    params: { id: done.id },
                                    onclick: () => $U.dialog.close(attrs),
                                },
                                [<i class="vp:i-[hugeicons--dashboard-square-02]" />, $L.l1921],
                            )}
                        </section>
                    ) : (
                        <fieldset disabled={status.busy}>
                            {/** Which visuals */}
                            <ul data-add-visuals>
                                {attrs.visuals.map((v) => (
                                    <li>
                                        <label>
                                            <input
                                                type="checkbox"
                                                class="vp:checkbox vp:checkbox-sm vp:checkbox-primary"
                                                checked={picked.has(v.key)}
                                                onchange={() => (picked.has(v.key) ? picked.delete(v.key) : picked.add(v.key))}
                                            />
                                            <i class={typeIcon(v.widget.chartType)} />
                                            <span>
                                                <b>{v.title}</b>
                                                <small>{v.widget.chartType == "table" ? $L.l1926 : v.widget.chartType}</small>
                                            </span>
                                        </label>
                                    </li>
                                ))}
                            </ul>
                            {/** Where */}
                            <div role="tablist" class="vp:tabs vp:tabs-box vp:tabs-sm" data-add-mode>
                                <button type="button" role="tab" class={`vp:tab ${form.mode == "new" ? "vp:tab-active" : ""}`} onclick={() => (form.mode = "new")}>
                                    {$L.l1914}
                                </button>
                                <button
                                    type="button"
                                    role="tab"
                                    class={`vp:tab ${form.mode == "existing" ? "vp:tab-active" : ""}`}
                                    onclick={() => (form.mode = "existing")}
                                >
                                    {$L.l1915}
                                </button>
                            </div>
                            {form.mode == "new" ? (
                                <label class="vp:floating-label">
                                    <span>{$L.l1916}</span>
                                    <input
                                        class="vp:input vp:w-full"
                                        value={form.name}
                                        placeholder={$L.l1916}
                                        oninput={(e: InputEvent) => (form.name = (e.target as HTMLInputElement).value)}
                                    />
                                </label>
                            ) : (
                                <div data-add-boards>
                                    <label class="vp:input vp:input-sm vp:w-full">
                                        <i class={$A.icons.ui.searchLens} />
                                        <input
                                            type="search"
                                            placeholder={$L.l1924}
                                            value={form.search}
                                            oninput={(e: InputEvent) => (form.search = (e.target as HTMLInputElement).value)}
                                        />
                                    </label>
                                    <ul>
                                        {boards.loading && !boards.data?.length ? (
                                            <li data-add-empty>
                                                <i class={`${$A.icons.ui.spinnerRing} vp:animate-spin`} />
                                            </li>
                                        ) : !list.length ? (
                                            <li data-add-empty>{$L.l1925}</li>
                                        ) : (
                                            list.map((b) => (
                                                <li>
                                                    <button
                                                        type="button"
                                                        aria-pressed={form.boardId == b.id ? "true" : "false"}
                                                        onclick={() => (form.boardId = b.id)}
                                                    >
                                                        <i class={form.boardId == b.id ? $A.icons.ui.checkCircle : $A.icons.ui.circle} />
                                                        <span>
                                                            <b>{b.name}</b>
                                                            {b.counts?.widgets != undefined && <small>{b.counts.widgets} widgets</small>}
                                                        </span>
                                                    </button>
                                                </li>
                                            ))
                                        )}
                                    </ul>
                                    <label class="vp:floating-label">
                                        <span>{$L.l1918}</span>
                                        <input
                                            class="vp:input vp:input-sm vp:w-full"
                                            value={form.page}
                                            oninput={(e: InputEvent) => (form.page = (e.target as HTMLInputElement).value)}
                                        />
                                    </label>
                                    <small class="vp:opacity-60">{$L.l1919}</small>
                                </div>
                            )}
                        </fieldset>
                    )}
                    {!done && (
                        <footer>
                            <button type="button" class="vp:btn vp:btn-ghost" onclick={() => $U.dialog.close(attrs)}>
                                {$L.l1900}
                            </button>
                            <button type="button" class="vp:btn vp:btn-primary" disabled={!valid() || status.busy} onclick={submit}>
                                <i class={status.busy ? `${$A.icons.ui.spinnerRing} vp:animate-spin` : "vp:i-[hugeicons--dashboard-square-add]"} />
                                {$L.l1920} ({picked.size})
                            </button>
                        </footer>
                    )}
                </article>
            );
        },
    };
};
