import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogControls } from "@elements/DialogControls";

type Issue = { key: string; title: string; severity: string; since: string; lastSeen?: string; column?: string; tableId?: string; table?: string; tablePath?: string; kind?: string; status?: string; snoozedUntil?: string | null; breaches?: number };
const isOpen = (i: Issue) => i.status != "Closed";

let mine: Issue[] | undefined;
const load = () =>
    $U.http
        .query({ url: $V.api.endpoints.repository.issuesMine, background: true } as any)
        .then((r: any) => (mine = Array.isArray(r) ? r : r?.data ?? []))
        .catch(() => (mine = mine ?? []))
        .finally(() => m.redraw());

// loaded on click: the user menu (every page) shouldn't pull in the repository modules at start
const openTable = (i: Issue) =>
    i.tableId &&
    import("@modules/repositories/RepositoryRecords").then(({ RepositoryRecords }) =>
        $U.dialog.open(RepositoryRecords, { entity: { id: i.tableId, name: i.table ?? "", type: "table" } as any, tab: i.kind == "monitor" ? "monitor" : "quality" }),
    );

/** The quality issues assigned to me: the notification a check's owner gets. */
const QualityInboxDialog: m.ClosureComponent<VPTypeApp.DialogAttributes> = ({ attrs }) => {
    (attrs as any)._screen.size = "medium";
    load();
    return {
        view: () => (
            <article data-inbox>
                <header>
                    <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l1634}</h3>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <div data-inbox-body>
                    {!mine ? (
                        <span class="vp:loading vp:loading-dots vp:loading-sm" />
                    ) : !mine.length ? (
                        <p data-checks-empty>{$L.l1635}</p>
                    ) : (
                        <ul data-checks-list>
                            {mine.map((i) => (
                                <li data-check={isOpen(i) ? "Failed" : "Success"} data-sev={i.severity == "Critical" ? "blocking" : "warning"} data-issue={i.kind ?? "check"} data-issue-status={i.status ?? "Open"}>
                                    <i class={isOpen(i) ? "vp:i-[tabler--x]" : "vp:i-[tabler--check]"} />
                                    <span>
                                        <b>{i.table}</b> <small>{i.tablePath}</small>
                                        {i.severity == "Critical" && <em>{$L.l1528}</em>}
                                        <span>{i.title}</span>
                                        {i.kind == "monitor" && (
                                            <small data-issue-state>
                                                {isOpen(i) ? "Open" : "Closed on recovery"}
                                                {isOpen(i) && i.snoozedUntil ? ` · snoozed until ${new Date(i.snoozedUntil + "Z").toLocaleString()}` : ""}
                                            </small>
                                        )}
                                        <small>{$U.date.humanized(i.lastSeen ?? i.since)}</small>
                                    </span>
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-xs"
                                        onclick={() => ($U.dialog.close(attrs), openTable(i))}
                                    >
                                        {$L.l1636}
                                    </button>
                                </li>
                            ))}
                        </ul>
                    )}
                </div>
            </article>
        ),
    };
};

/** The Inbox entry of the user menu: how many quality issues are assigned to me. */
export const QualityInboxItem: m.ClosureComponent = () => ({
    oninit: () => void load(),
    view: () => (
        <button onclick={() => $U.dialog.open(QualityInboxDialog, {})}>
            <i class={$A.icons.ui.inbox} />
            {$L.l459}
            {!!mine?.filter(isOpen).length && <span class="vp:badge vp:px-1 vp:badge-xs vp:badge-info">{mine.filter(isOpen).length}</span>}
        </button>
    ),
});
