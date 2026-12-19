import m from "mithril";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import type { OntologyReviewContext } from "@modules/products/OntologyReview";

/**
 * Ontology versions and branches: start a named branch from the certified ontology, edit it apart from the live
 * version, compare in plain words, propose, review (someone else approves), merge as a new certified version,
 * and restore an older version (a restore is a new version).
 */

export type BranchReviewEntry = { at: string; by: string; byId: number; kind: "comment" | "changes_requested" | "approved"; text?: string };
export type BranchInfo = {
    id: number;
    name: string;
    status: "open" | "in_review" | "merged" | "closed";
    baseVersion: number;
    liveVersion?: number;
    mainChanged?: boolean;
    createdBy: string;
    proposedBy?: string;
    proposedById?: number;
    proposalNote?: string;
    approvedBy?: string;
    approvedById?: number;
    mergedBy?: string;
    mergedVersion?: number;
    review: Array<BranchReviewEntry>;
};
type Change = { kind: string; id: string; name: string; change: string; sentence: string; before: Array<string>; after: Array<string> };
type Conflict = { key: string; kind: string; name: string; sentence: string; certified: Array<string>; branch: Array<string>; certifiedRemoved: boolean; branchRemoved: boolean };
type Compare = { added: Array<Change>; changed: Array<Change>; removed: Array<Change>; conflicts: Array<Conflict> };
type Impact = { key: string; kind: string; name: string; uses: string };
type Pick = { choice: "certified" | "branch" | "edit"; name?: string };

/** The branch being edited (null = the certified ontology). The Actions panel reads it to save to the branch. */
export const branchScope = { id: null as number | null };

const base = (productId: string | number) => `/products/${productId}/ontology`;
export const branchPath = (productId: string | number, branchId: number, tail: string) => `${base(productId)}/branches/${branchId}/${tail}`;

const api = <T,>(url: string, method: "GET" | "POST" | "PUT" = "GET", body?: object): Promise<T> =>
    $U.http.query<T>({ url, method, body, background: true } as any).then((r: any) => (r?.data ?? r) as T);

const reason = (e: any) => e?.response?.message || "Something went wrong. Try again.";
const when = (iso?: string | null) => (iso ? new Date(iso).toLocaleString() : "");
const me = () => Number(($V.user as any)?.me?.id ?? 0);

/* ------------------------------------------------------------------ header: Branch / Versions buttons and the banner */

export const OntologyBranchButtons: m.ClosureComponent<{ ctx: OntologyReviewContext }> = () => ({
    view: ({ attrs: { ctx } }) => {
        const certified = ctx.data?.certification?.status == "certified";
        return [
            ctx.canEdit() && certified && !ctx.branch && (
                <button type="button" class="vp:btn vp:btn-xs" data-branch-start onclick={() => $U.dialog.open(StartBranchDialog, { ctx })}>
                    <i class="vp:i-[hugeicons--git-branch]" />
                    Branch
                </button>
            ),
            !ctx.branch && (
                <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" data-branch-list onclick={() => $U.dialog.open(BranchesDialog, { ctx })}>
                    <i class="vp:i-[hugeicons--git-merge]" />
                    Versions and branches
                </button>
            ),
        ];
    },
});

export const OntologyBranchBanner: m.ClosureComponent<{ ctx: OntologyReviewContext }> = () => ({
    view: ({ attrs: { ctx } }) => {
        const b = ctx.branch;
        if (!b) return null;
        const label = { open: "Open", in_review: "In review", merged: "Merged", closed: "Closed" }[b.status];
        return (
            <div class="OntologyBranchBanner vp:flex vp:flex-wrap vp:items-center vp:gap-2 vp:text-xs" data-branch-banner data-status={b.status} role="status">
                <i class="vp:i-[hugeicons--git-branch]" />
                <span>
                    You are editing branch <b>{b.name}</b> <em data-branch-status>{label}</em>. Questions, MCP and automations still use certified version{" "}
                    {b.liveVersion ?? b.baseVersion}.
                </span>
                {b.status == "in_review" && <span>It is read-only while it is in review.</span>}
                <button type="button" class="vp:btn vp:btn-primary vp:btn-xs" data-branch-open onclick={() => $U.dialog.open(BranchDialog, { ctx })}>
                    Compare and review
                </button>
                <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" data-branch-leave onclick={() => ctx.leaveBranch?.()}>
                    Back to certified version
                </button>
            </div>
        );
    },
});

/* ------------------------------------------------------------------ start */

const StartBranchDialog: m.ClosureComponent<VPTypeApp.DialogAttributes & { ctx: OntologyReviewContext }> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.size = "medium";
    let name = "",
        busy = false,
        error = "";
    return {
        view: () => (
            <form
                class="vp:flex vp:flex-col vp:gap-3 vp:p-4"
                onsubmit={(e: Event) => {
                    e.preventDefault();
                    busy = true;
                    error = "";
                    api<BranchInfo>(`${base(attrs.ctx.productId())}/branches`, "POST", { name })
                        .then((b) => {
                            $U.dialog.close(attrs);
                            attrs.ctx.enterBranch?.(b);
                        })
                        .catch((err) => (error = reason(err)))
                        .finally(() => ((busy = false), m.redraw()));
                }}
            >
                <h2 class="vp:text-lg vp:font-semibold">Start a branch</h2>
                <p class="vp:text-sm">
                    A branch is a private copy of the certified ontology. Change it freely: questions, MCP and automations keep using the certified version until
                    a branch is merged.
                </p>
                <label class="vp:flex vp:flex-col vp:gap-1 vp:text-sm">
                    Branch name
                    <input
                        class="vp:input vp:input-sm vp:w-full"
                        data-branch-name
                        value={name}
                        maxlength={120}
                        placeholder="For example: rename Customer to Client"
                        oninput={(e: Event) => (name = (e.target as HTMLInputElement).value)}
                    />
                </label>
                {error && (
                    <p role="alert" class="vp:text-error vp:text-sm" data-branch-error>
                        {error}
                    </p>
                )}
                <div class="vp:flex vp:justify-end vp:gap-2">
                    <button type="button" class="vp:btn vp:btn-sm" onclick={() => $U.dialog.close(attrs)}>
                        Cancel
                    </button>
                    <button type="submit" class="vp:btn vp:btn-primary vp:btn-sm" data-branch-confirm disabled={busy || !name.trim()}>
                        Start branch
                    </button>
                </div>
            </form>
        ),
    };
};

/* ------------------------------------------------------------------ versions and branches list */

type VersionRow = { version: number; kind: string; by?: string; at: string; note?: string; restoredFrom?: number; isCurrent: boolean };

const kindWords: Record<string, string> = { base: "Certified", certify: "Certified", merge: "Merged branch", restore: "Restored" };

const BranchesDialog: m.ClosureComponent<VPTypeApp.DialogAttributes & { ctx: OntologyReviewContext }> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.size = "big";
    const pid = attrs.ctx.productId();
    let versions: Array<VersionRow> = [],
        branches: Array<BranchInfo> = [],
        restoring: number | null = null,
        why = "",
        busy = false,
        error = "",
        loaded = false;
    const load = () =>
        Promise.all([api<any>(`${base(pid)}/versions`), api<any>(`${base(pid)}/branches`)])
            .then(([v, b]) => ((versions = v.versions ?? []), (branches = b.branches ?? [])))
            .catch((e) => (error = reason(e)))
            .finally(() => ((loaded = true), m.redraw()));
    load();
    const canManage = () => attrs.ctx.canCertify();
    return {
        view: () => (
            <div class="vp:flex vp:flex-col vp:gap-4 vp:p-4" data-versions-dialog>
                <h2 class="vp:text-lg vp:font-semibold">Versions and branches</h2>
                {error && (
                    <p role="alert" class="vp:text-error vp:text-sm">
                        {error}
                    </p>
                )}
                <section aria-labelledby="branches-h">
                    <h3 id="branches-h" class="vp:font-medium vp:mb-1">
                        Branches
                    </h3>
                    {!loaded ? (
                        <p class="vp:text-sm">Loading…</p>
                    ) : branches.length == 0 ? (
                        <p class="vp:text-sm" data-branches-empty>
                            No branches yet.
                        </p>
                    ) : (
                        <ul class="vp:flex vp:flex-col vp:gap-1" data-branch-list-items>
                            {branches.map((b) => (
                                <li class="vp:flex vp:items-center vp:gap-2 vp:text-sm" data-branch-row={b.name}>
                                    <b>{b.name}</b>
                                    <em data-pill={b.status}>{{ open: "Open", in_review: "In review", merged: "Merged", closed: "Closed" }[b.status]}</em>
                                    <small>
                                        {b.createdBy}
                                        {b.status == "merged" && b.mergedVersion ? ` · merged as version ${b.mergedVersion}` : ""}
                                    </small>
                                    {(b.status == "open" || b.status == "in_review") && (
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-xs vp:ml-auto"
                                            data-branch-enter
                                            onclick={() => {
                                                $U.dialog.close(attrs);
                                                attrs.ctx.enterBranch?.(b);
                                            }}
                                        >
                                            Open
                                        </button>
                                    )}
                                </li>
                            ))}
                        </ul>
                    )}
                </section>
                <section aria-labelledby="versions-h">
                    <h3 id="versions-h" class="vp:font-medium vp:mb-1">
                        Versions
                    </h3>
                    {loaded && versions.length == 0 && <p class="vp:text-sm">The ontology has no certified version yet.</p>}
                    <ol class="vp:flex vp:flex-col vp:gap-2" data-version-list>
                        {versions.map((v) => (
                            <li class="vp:flex vp:flex-col vp:gap-1 vp:text-sm" data-version-row={v.version}>
                                <div class="vp:flex vp:items-center vp:gap-2">
                                    <b>Version {v.version}</b>
                                    {v.isCurrent && <em data-pill="current">Current</em>}
                                    <span>
                                        {kindWords[v.kind] ?? v.kind}
                                        {v.restoredFrom ? ` from version ${v.restoredFrom}` : ""} · {v.by ?? "Unknown"} · {when(v.at)}
                                    </span>
                                    {canManage() && !v.isCurrent && (
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-xs vp:ml-auto"
                                            data-version-restore={v.version}
                                            onclick={() => ((restoring = restoring == v.version ? null : v.version), (why = ""))}
                                        >
                                            Restore
                                        </button>
                                    )}
                                </div>
                                {v.note && <small data-version-note>{v.note}</small>}
                                {restoring == v.version && (
                                    <div class="vp:flex vp:flex-col vp:gap-2" data-restore-form>
                                        <label class="vp:flex vp:flex-col vp:gap-1 vp:text-xs">
                                            Why are you restoring version {v.version}? Restoring makes a new version; nothing is deleted.
                                            <input
                                                class="vp:input vp:input-sm"
                                                data-restore-reason
                                                value={why}
                                                oninput={(e: Event) => (why = (e.target as HTMLInputElement).value)}
                                            />
                                        </label>
                                        <div>
                                            <button
                                                type="button"
                                                class="vp:btn vp:btn-primary vp:btn-sm"
                                                data-restore-confirm
                                                disabled={busy || !why.trim()}
                                                onclick={() => {
                                                    busy = true;
                                                    error = "";
                                                    api<any>(`${base(pid)}/versions/${v.version}/restore`, "POST", { reason: why })
                                                        .then(() => {
                                                            restoring = null;
                                                            $U.toast.open({ type: "success", message: `Version ${v.version} restored as a new version.` });
                                                            attrs.ctx.reload();
                                                            return load();
                                                        })
                                                        .catch((e) => (error = reason(e)))
                                                        .finally(() => ((busy = false), m.redraw()));
                                                }}
                                            >
                                                Restore as a new version
                                            </button>
                                        </div>
                                    </div>
                                )}
                            </li>
                        ))}
                    </ol>
                </section>
                <div class="vp:flex vp:justify-end">
                    <button type="button" class="vp:btn vp:btn-sm" onclick={() => $U.dialog.close(attrs)}>
                        Close
                    </button>
                </div>
            </div>
        ),
    };
};

/* ------------------------------------------------------------------ the branch: compare, review, merge */

const Lines: m.Component<{ lines: Array<string>; empty: string }> = {
    view: ({ attrs: { lines, empty } }) =>
        lines.length ? (
            <ul class="vp:text-xs vp:flex vp:flex-col">
                {lines.map((l) => (
                    <li>{l}</li>
                ))}
            </ul>
        ) : (
            <p class="vp:text-xs vp:opacity-70">{empty}</p>
        ),
};

const BranchDialog: m.ClosureComponent<VPTypeApp.DialogAttributes & { ctx: OntologyReviewContext }> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.size = "mega";
    const ctx = attrs.ctx,
        pid = ctx.productId(),
        branch = () => ctx.branch as BranchInfo;
    let tab: "compare" | "review" | "merge" = "compare",
        compare: Compare | null = null,
        impact: Array<Impact> = [],
        picks: Record<string, Pick> = {},
        acked = new Set<string>(),
        note = "",
        comment = "",
        busy = false,
        error = "";
    const url = (tail: string) => branchPath(pid, branch().id, tail);
    const refreshBranch = () => api<BranchInfo>(`${base(pid)}/branches/${branch().id}`).then((b) => ctx.setBranch?.(b));
    const load = () =>
        Promise.all([api<Compare>(url("compare")), api<Array<Impact>>(url("impact")), refreshBranch()])
            .then(([c, i]) => ((compare = c), (impact = i)))
            .catch((e) => (error = reason(e)))
            .finally(m.redraw);
    load();
    const run = (p: Promise<any>, after?: () => void) => {
        busy = true;
        error = "";
        return p
            .then(() => (after?.(), load()))
            .catch((e) => (error = reason(e)))
            .finally(() => ((busy = false), m.redraw()));
    };
    const isProposer = () => me() == branch().proposedById;
    const conflicts = () => compare?.conflicts ?? [];
    const mergeReady = () =>
        conflicts().every((c) => picks[c.key] && (picks[c.key].choice != "edit" || (picks[c.key].name ?? "").trim())) && impact.every((i) => acked.has(i.key));

    const group = (title: string, items: Array<Change>, key: string) =>
        items.length > 0 && (
            <section aria-labelledby={`g-${key}`} data-compare-group={key}>
                <h3 id={`g-${key}`} class="vp:font-medium vp:mt-2">
                    {title} ({items.length})
                </h3>
                <ul class="vp:flex vp:flex-col vp:gap-2">
                    {items.map((c) => (
                        <li class="vp:border vp:rounded vp:p-2" data-compare-item={c.name}>
                            <p class="vp:text-sm" data-compare-sentence>
                                {c.sentence}
                            </p>
                            <div class="vp:grid vp:grid-cols-2 vp:gap-3 vp:mt-1">
                                <div>
                                    <h4 class="vp:text-xs vp:font-medium">Certified version</h4>
                                    {m(Lines, { lines: c.before, empty: "Not in the certified version." })}
                                </div>
                                <div>
                                    <h4 class="vp:text-xs vp:font-medium">This branch</h4>
                                    {m(Lines, { lines: c.after, empty: "Removed on this branch." })}
                                </div>
                            </div>
                        </li>
                    ))}
                </ul>
            </section>
        );

    return {
        view: () => {
            const b = branch();
            if (!b) return null;
            const tabBtn = (key: typeof tab, label: string) => (
                <button type="button" class={`vp:btn vp:btn-sm ${tab == key ? "vp:btn-primary" : ""}`} aria-pressed={tab == key} data-branch-tab={key} onclick={() => (tab = key)}>
                    {label}
                </button>
            );
            const none = compare && !compare.added.length && !compare.changed.length && !compare.removed.length;
            return (
                <div class="vp:flex vp:flex-col vp:gap-3 vp:p-4" data-branch-dialog>
                    <h2 class="vp:text-lg vp:font-semibold">
                        Branch: {b.name} <em class="vp:text-sm" data-branch-status>{{ open: "Open", in_review: "In review", merged: "Merged", closed: "Closed" }[b.status]}</em>
                    </h2>
                    <div class="vp:flex vp:gap-2" role="group" aria-label="Branch sections">
                        {tabBtn("compare", "Compare")}
                        {tabBtn("review", "Propose and review")}
                        {tabBtn("merge", "Merge")}
                    </div>
                    {error && (
                        <p role="alert" class="vp:text-error vp:text-sm" data-branch-error>
                            {error}
                        </p>
                    )}

                    {tab == "compare" && (
                        <div data-tab-panel="compare">
                            {!compare ? <p class="vp:text-sm">Loading…</p> : none ? <p class="vp:text-sm" data-compare-empty>No changes on this branch yet.</p> : null}
                            {compare && [group("Added", compare.added, "added"), group("Changed", compare.changed, "changed"), group("Removed", compare.removed, "removed")]}
                        </div>
                    )}

                    {tab == "review" && (
                        <div class="vp:flex vp:flex-col vp:gap-3" data-tab-panel="review">
                            {b.status == "open" && (
                                <div class="vp:flex vp:flex-col vp:gap-2">
                                    <label class="vp:flex vp:flex-col vp:gap-1 vp:text-sm">
                                        Note for the reviewer
                                        <textarea
                                            class="vp:textarea vp:w-full"
                                            data-propose-note
                                            rows={3}
                                            value={note}
                                            oninput={(e: Event) => (note = (e.target as HTMLTextAreaElement).value)}
                                        />
                                    </label>
                                    <div>
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-primary vp:btn-sm"
                                            data-propose
                                            disabled={busy}
                                            onclick={() => run(api(url("propose"), "POST", { note }), () => ($U.toast.open({ type: "success", message: "Proposed for review." }), (tab = "review")))}
                                        >
                                            Propose for review
                                        </button>
                                    </div>
                                </div>
                            )}
                            {b.status != "open" && (
                                <p class="vp:text-sm" data-proposal>
                                    Proposed by <b>{b.proposedBy}</b>
                                    {b.proposalNote ? `: ${b.proposalNote}` : "."}
                                </p>
                            )}
                            {b.status == "in_review" && (
                                <div class="vp:flex vp:flex-col vp:gap-2">
                                    {isProposer() ? (
                                        <p class="vp:text-sm" data-own-proposal>
                                            You proposed this change. Someone else with manage rights has to approve it.
                                        </p>
                                    ) : !ctx.canCertify() ? (
                                        <p class="vp:text-sm" data-no-manage>
                                            You need manage rights on this product to approve or merge a proposal. You can read the comparison here.
                                        </p>
                                    ) : (
                                        <div class="vp:flex vp:flex-col vp:gap-2">
                                            <label class="vp:flex vp:flex-col vp:gap-1 vp:text-sm">
                                                Comment
                                                <textarea
                                                    class="vp:textarea vp:w-full"
                                                    data-review-comment
                                                    rows={2}
                                                    value={comment}
                                                    oninput={(e: Event) => (comment = (e.target as HTMLTextAreaElement).value)}
                                                />
                                            </label>
                                            <div class="vp:flex vp:gap-2">
                                                <button
                                                    type="button"
                                                    class="vp:btn vp:btn-sm"
                                                    data-review-changes
                                                    disabled={busy || !comment.trim()}
                                                    onclick={() => run(api(url("review"), "POST", { action: "changes_requested", text: comment }), () => ((comment = ""), ctx.reloadBranch?.()))}
                                                >
                                                    Request changes
                                                </button>
                                                <button
                                                    type="button"
                                                    class="vp:btn vp:btn-primary vp:btn-sm"
                                                    data-review-approve
                                                    disabled={busy}
                                                    onclick={() => run(api(url("review"), "POST", { action: "approve", text: comment }), () => ((comment = ""), (tab = "merge")))}
                                                >
                                                    Approve
                                                </button>
                                            </div>
                                        </div>
                                    )}
                                    {b.approvedBy && (
                                        <p class="vp:text-sm" data-approved>
                                            Approved by <b>{b.approvedBy}</b>.
                                        </p>
                                    )}
                                </div>
                            )}
                            <section aria-labelledby="rv-h">
                                <h3 id="rv-h" class="vp:font-medium">
                                    Comments
                                </h3>
                                {b.review.length == 0 ? (
                                    <p class="vp:text-sm">No comments yet.</p>
                                ) : (
                                    <ul class="vp:flex vp:flex-col vp:gap-1" data-review-log>
                                        {b.review.map((r) => (
                                            <li class="vp:text-sm" data-review-entry={r.kind}>
                                                <b>{r.by}</b> {{ comment: "commented", changes_requested: "requested changes", approved: "approved" }[r.kind]} · {when(r.at)}
                                                {r.text ? <q class="vp:block">{r.text}</q> : null}
                                            </li>
                                        ))}
                                    </ul>
                                )}
                            </section>
                        </div>
                    )}

                    {tab == "merge" && (
                        <div class="vp:flex vp:flex-col vp:gap-3" data-tab-panel="merge">
                            {b.status == "merged" ? (
                                <p class="vp:text-sm" data-merged>
                                    Merged as certified version {b.mergedVersion} by {b.mergedBy}.
                                </p>
                            ) : b.status != "in_review" ? (
                                <p class="vp:text-sm">Propose the branch for review first. A second person with manage rights approves it, then it can be merged.</p>
                            ) : !ctx.canCertify() ? (
                                <p class="vp:text-sm" data-no-manage>
                                    You need manage rights on this product to merge. Ask someone who can approve and merge.
                                </p>
                            ) : (
                                <div class="vp:flex vp:flex-col vp:gap-3">
                                    {!b.approvedBy && <p class="vp:text-sm">This proposal has to be approved by someone else before it can be merged.</p>}
                                    {conflicts().length > 0 && (
                                        <section aria-labelledby="cf-h" data-conflicts>
                                            <h3 id="cf-h" class="vp:font-medium">
                                                Conflicts ({conflicts().length})
                                            </h3>
                                            <p class="vp:text-sm">The certified version changed after this branch started. These items changed on both sides; pick one for each.</p>
                                            <ul class="vp:flex vp:flex-col vp:gap-2">
                                                {conflicts().map((c) => (
                                                    <li class="vp:border vp:rounded vp:p-2" data-conflict={c.name}>
                                                        <p class="vp:text-sm">{c.sentence}</p>
                                                        <div class="vp:grid vp:grid-cols-2 vp:gap-3">
                                                            <div>
                                                                <h4 class="vp:text-xs vp:font-medium">Certified version now</h4>
                                                                {m(Lines, { lines: c.certified, empty: "Removed in the certified version." })}
                                                            </div>
                                                            <div>
                                                                <h4 class="vp:text-xs vp:font-medium">This branch</h4>
                                                                {m(Lines, { lines: c.branch, empty: "Removed on this branch." })}
                                                            </div>
                                                        </div>
                                                        <div class="vp:flex vp:flex-wrap vp:gap-3 vp:text-sm vp:mt-1">
                                                            {(["certified", "branch", "edit"] as const).map((choice) => (
                                                                <label class="vp:flex vp:items-center vp:gap-1">
                                                                    <input
                                                                        type="radio"
                                                                        name={`pick-${c.key}`}
                                                                        data-pick={`${c.name}:${choice}`}
                                                                        checked={picks[c.key]?.choice == choice}
                                                                        onchange={() => (picks[c.key] = { choice, name: picks[c.key]?.name })}
                                                                    />
                                                                    {{ certified: "Keep certified", branch: "Use branch", edit: "Edit" }[choice]}
                                                                </label>
                                                            ))}
                                                            {picks[c.key]?.choice == "edit" && (
                                                                <input
                                                                    class="vp:input vp:input-sm"
                                                                    aria-label={`New name for ${c.name}`}
                                                                    placeholder="New name"
                                                                    value={picks[c.key].name ?? ""}
                                                                    oninput={(e: Event) => (picks[c.key].name = (e.target as HTMLInputElement).value)}
                                                                />
                                                            )}
                                                        </div>
                                                    </li>
                                                ))}
                                            </ul>
                                        </section>
                                    )}
                                    <section aria-labelledby="im-h" data-impact>
                                        <h3 id="im-h" class="vp:font-medium">
                                            Used by removed items
                                        </h3>
                                        {impact.length == 0 ? (
                                            <p class="vp:text-sm" data-impact-none>
                                                No saved object sets, apps, automations or verified answers use an item this branch removes or renames.
                                            </p>
                                        ) : (
                                            <ul class="vp:flex vp:flex-col vp:gap-1">
                                                {impact.map((i) => (
                                                    <li class="vp:text-sm" data-impact-item={i.name}>
                                                        <label class="vp:flex vp:items-center vp:gap-2">
                                                            <input
                                                                type="checkbox"
                                                                data-impact-ack={i.name}
                                                                checked={acked.has(i.key)}
                                                                onchange={(e: Event) => ((e.target as HTMLInputElement).checked ? acked.add(i.key) : acked.delete(i.key))}
                                                            />
                                                            <span>
                                                                <b>{i.kind}</b> “{i.name}” uses {i.uses}. I have checked.
                                                            </span>
                                                        </label>
                                                    </li>
                                                ))}
                                            </ul>
                                        )}
                                    </section>
                                    <label class="vp:flex vp:flex-col vp:gap-1 vp:text-sm">
                                        Merge note (kept in the version history)
                                        <input class="vp:input vp:input-sm" data-merge-note value={note} oninput={(e: Event) => (note = (e.target as HTMLInputElement).value)} />
                                    </label>
                                    <div>
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-primary vp:btn-sm"
                                            data-merge
                                            disabled={busy || !b.approvedBy || !mergeReady() || isProposer()}
                                            onclick={() =>
                                                run(api<any>(url("merge"), "POST", { note, resolutions: picks, acknowledged: Array.from(acked) }), () => {
                                                    $U.toast.open({ type: "success", message: "Merged as a new certified version." });
                                                    ctx.leaveBranch?.();
                                                    $U.dialog.close(attrs);
                                                })
                                            }
                                        >
                                            Merge as a new certified version
                                        </button>
                                        {isProposer() && <small class="vp:ml-2">You proposed this, so someone else has to merge it.</small>}
                                    </div>
                                </div>
                            )}
                        </div>
                    )}
                    <div class="vp:flex vp:justify-end">
                        <button type="button" class="vp:btn vp:btn-sm" onclick={() => $U.dialog.close(attrs)}>
                            Close
                        </button>
                    </div>
                </div>
            );
        },
    };
};
