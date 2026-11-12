import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";

type Check = NonNullable<VPTypeRepositories.RepositoryQuality["checks"]>[number];

let people: Array<{ id: number; name: string }> | undefined;
const loadPeople = (tableId: any) =>
    people
        ? Promise.resolve(people)
        : $U.http
              .query({ url: $V.api.endpoints.repository.checksPeople, params: { id: tableId }, background: true } as any)
              .then((r: any) => (people = Array.isArray(r) ? r : r?.data ?? []))
              .catch(() => (people = []));

/**
 * A failing check's issue: who looks after it (they see it in their Inbox), or that it's accepted as expected (with
 * the reason and until when). Accepting needs a reason and an end date: it stops counting against the table and its
 * dashboards until then, after which it's a live issue again.
 */
export const QualityIssue: m.ClosureComponent<{ check: Check; tableId: any; onChange?: () => void }> = () => {
    let mode: "" | "assign" | "accept" = "",
        reason = "",
        days = 30,
        busy = false;
    return {
        view: ({ attrs: { check: c, tableId, onChange } }) => {
            const issue = c.issue,
                act = (body: Record<string, any>) => {
                    busy = true;
                    $U.http
                        .query({ method: "POST", url: $V.api.endpoints.repository.checksIssue, params: { id: tableId }, body: { ruleId: c.ruleId, ...body }, background: true } as any)
                        .then(() => {
                            mode = "";
                            reason = "";
                            $U.toast.open({ type: "success", message: body.action == "accept" ? $L.l1620 : body.action == "reopen" ? $L.l1621 : $L.l1622 });
                            onChange?.();
                        })
                        .catch((e: any) => $U.toast.open({ type: "warning", message: e?.response?.message ?? $L.l104 }))
                        .finally(() => ((busy = false), m.redraw()));
                };
            if (!c.ruleId) return null;
            if (c.status == "Accepted" && issue)
                return (
                    <div data-issue="accepted">
                        <span>
                            {$L.l1623
                                .replace("%until%", new Date(issue.acceptedUntil!).toLocaleDateString())
                                .replace("%by%", issue.acceptedBy || "—")}
                            {issue.acceptReason && <q data-reason>{issue.acceptReason}</q>}
                        </span>
                        <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost" disabled={busy} onclick={() => act({ action: "reopen" })}>
                            {$L.l1624}
                        </button>
                    </div>
                );
            if (c.status != "Failed") return null;
            return (
                <div data-issue="open">
                    <span data-owner={issue?.ownerName ? "true" : undefined}>
                        <i class="vp:i-[tabler--user]" />
                        {issue?.ownerName ? $L.l1625.replace("%n%", issue.ownerName) : $L.l1626}
                    </span>
                    <button
                        type="button"
                        class="vp:btn vp:btn-xs vp:btn-ghost"
                        onclick={() => ((mode = mode == "assign" ? "" : "assign"), loadPeople(tableId).then(() => m.redraw()))}
                    >
                        {$L.l1627}
                    </button>
                    <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost" onclick={() => (mode = mode == "accept" ? "" : "accept")}>
                        {$L.l1628}
                    </button>
                    {mode == "assign" && (
                        <span data-issue-form>
                            <select
                                class="vp:select vp:select-xs vp:w-auto"
                                disabled={busy || !people}
                                onchange={(e: Event) => {
                                    const id = Number((e.target as HTMLSelectElement).value);
                                    id && act({ action: "assign", ownerId: id });
                                }}
                            >
                                <option value="">{people ? $L.l1629 : "…"}</option>
                                {(people ?? []).map((p) => (
                                    <option value={p.id} selected={issue?.ownerId == p.id}>
                                        {p.name}
                                    </option>
                                ))}
                            </select>
                        </span>
                    )}
                    {mode == "accept" && (
                        <span data-issue-form>
                            <input
                                class="vp:input vp:input-xs vp:w-64"
                                placeholder={$L.l1630}
                                value={reason}
                                oninput={(e: Event) => (reason = (e.target as HTMLInputElement).value)}
                            />
                            <select class="vp:select vp:select-xs vp:w-auto" onchange={(e: Event) => (days = Number((e.target as HTMLSelectElement).value))}>
                                {[7, 30, 90].map((d) => (
                                    <option value={d} selected={days == d}>
                                        {$L.l1631.replace("%d%", String(d))}
                                    </option>
                                ))}
                            </select>
                            <button
                                type="button"
                                class="vp:btn vp:btn-xs vp:btn-primary"
                                disabled={busy || !reason.trim()}
                                onclick={() => act({ action: "accept", reason, days })}
                            >
                                {$L.l1632}
                            </button>
                        </span>
                    )}
                </div>
            );
        },
    };
};
