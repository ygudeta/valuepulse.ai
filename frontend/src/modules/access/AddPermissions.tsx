import m from "mithril";
import { $L } from "@core/locales";
import { $V } from "@core/values";
import { $A } from "@core/associatives";

export type PermissionArea = { key: string; label: string; permissions: Array<{ key: string; label: string; description: string }> };

export const permKey = (scope: string, perm: string) => `${scope}:${perm}`;
export const scopesToKeys = (scopes: Record<string, Array<string>> | null | undefined) =>
    Object.entries(scopes ?? {}).flatMap(([s, ps]) => ps.map((p) => permKey(s, p)));
export const keysToScopes = (keys: Array<string>) => {
    const out: Record<string, Array<string>> = {};
    for (const k of new Set(keys)) {
        const [s, p] = k.split(":");
        (out[s] ??= []).push(p);
    }
    return out;
};

interface AddPermissions {
    title: string;
    catalog: Array<PermissionArea>;
    /** already held: shown ticked and disabled ("Already has") */
    held: Set<string>;
    /** people: optional end date and reason on the review step */
    withExpiry?: boolean;
    onclose: () => void;
    onsubmit: (keys: Array<string>, expiresAt?: string | null, reason?: string | null) => Promise<unknown>;
}

/**
 * The Add Permissions wizard (after MuleSoft's): 1. Select — areas you open, a Select all per area, each permission
 * with a plain-words explanation; 2. Review — what will be added (and, for people, until when and why) — then Add.
 * Permissions you don't hold yourself are shown locked: the server would refuse them anyway (no escalation).
 */
export const AddPermissions: m.ClosureComponent<AddPermissions> = () => {
    let step: 1 | 2 = 1,
        q = "",
        open = new Set<string>(),
        picked = new Set<string>(),
        expiresAt = "",
        reason = "",
        busy = false,
        error = "";
    const mine = () => new Set<string>((($V.user.me as any)?.effective as Array<string>) ?? []);
    return {
        view: ({ attrs }) => {
            const held = attrs.held,
                own = mine(),
                text = q.trim().toLowerCase(),
                areas = attrs.catalog
                    .map((a) => ({
                        area: a,
                        perms: a.permissions.filter((p) => !text || `${a.label} ${p.label} ${p.description}`.toLowerCase().includes(text)),
                    }))
                    .filter((x) => x.perms.length),
                selectable = (k: string) => !held.has(k) && own.has(k);
            const close = () => !busy && attrs.onclose();
            // the backdrop handler must not return false: Mithril would preventDefault every click inside (checkboxes never tick)
            return (
                <div data-am-modal onclick={(e: Event) => { if (e.target == e.currentTarget) close(); }}>
                    <section data-wide data-wizard>
                        <header>
                            <span data-modal-icon>
                                <i class="vp:i-[hugeicons--key-01]" />
                            </span>
                            <div>
                                <h3>{attrs.title}</h3>
                                <p>{step == 1 ? $L.l4403 : picked.size == 1 ? $L.l6420 : $L.l4408.replace("%n%", String(picked.size))}</p>
                            </div>
                            <button type="button" data-modal-close title={$L.l4312} onclick={close}>
                                <i class={$A.icons.ui.cancelX} />
                            </button>
                        </header>
                        <div data-wizard-body>
                            <ol data-steps>
                                <li data-current={step == 1 ? "" : undefined} data-done={step > 1 ? "" : undefined}>
                                    <span>1</span> {$L.l4401}
                                </li>
                                <li data-current={step == 2 ? "" : undefined}>
                                    <span>2</span> {$L.l4402}
                                </li>
                            </ol>
                            {step == 1 ? (
                                <div data-step-body>
                                    <label data-modal-search>
                                        <i class={$A.icons.ui.searchBold} />
                                        <input type="search" placeholder={$L.l4404} value={q} oninput={(e: Event) => (q = (e.target as HTMLInputElement).value)} />
                                    </label>
                                    <ul data-wizard-areas>
                                        {areas.map(({ area, perms }) => {
                                            const expanded = open.has(area.key) || !!text,
                                                free = perms.map((p) => permKey(area.key, p.key)).filter(selectable),
                                                n = perms.filter((p) => picked.has(permKey(area.key, p.key))).length;
                                            return (
                                                <li>
                                                    <div data-area-row>
                                                        <button type="button" onclick={() => (open.has(area.key) ? open.delete(area.key) : open.add(area.key))}>
                                                            <i class={expanded ? $A.icons.ui.chevronDown : $A.icons.ui.chevronRight} />
                                                            {area.label}
                                                            {n > 0 && <small>{n}</small>}
                                                        </button>
                                                        {free.length > 0 && (
                                                            <a
                                                                onclick={() => {
                                                                    const all = free.every((k) => picked.has(k));
                                                                    free.forEach((k) => (all ? picked.delete(k) : picked.add(k)));
                                                                    open.add(area.key);
                                                                }}
                                                            >
                                                                {free.every((k) => picked.has(k)) ? $L.l4405 : $L.l4406}
                                                            </a>
                                                        )}
                                                    </div>
                                                    {expanded && (
                                                        <ul>
                                                            {perms.map((p) => {
                                                                const k = permKey(area.key, p.key),
                                                                    has = held.has(k),
                                                                    locked = !has && !own.has(k);
                                                                return (
                                                                    <li data-dim={has || locked ? "" : undefined}>
                                                                        <span>
                                                                            {p.label}
                                                                            <i class="vp:i-[hugeicons--information-circle]" title={p.description} />
                                                                            <small>{p.description}</small>
                                                                        </span>
                                                                        {has ? (
                                                                            <em>{$L.l4407}</em>
                                                                        ) : locked ? (
                                                                            <em title={$L.l4305}>
                                                                                <i class="vp:i-[hugeicons--lock]" />
                                                                            </em>
                                                                        ) : null}
                                                                        <input
                                                                            type="checkbox"
                                                                            class="vp:checkbox vp:checkbox-sm vp:checkbox-primary"
                                                                            checked={has || picked.has(k)}
                                                                            disabled={has || locked}
                                                                            onchange={() => (picked.has(k) ? picked.delete(k) : picked.add(k))}
                                                                        />
                                                                    </li>
                                                                );
                                                            })}
                                                        </ul>
                                                    )}
                                                </li>
                                            );
                                        })}
                                    </ul>
                                </div>
                            ) : (
                                <div data-step-body>
                                    {/* the count is already in the header subtitle */}
                                    <ul data-review>
                                        {attrs.catalog
                                            .map((a) => ({ a, ps: a.permissions.filter((p) => picked.has(permKey(a.key, p.key))) }))
                                            .filter((x) => x.ps.length)
                                            .map(({ a, ps }) => (
                                                <li>
                                                    <b>{a.label}</b>
                                                    <ul>
                                                        {ps.map((p) => (
                                                            <li>
                                                                <span>{p.label}</span>
                                                                <small>{p.description}</small>
                                                                <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" onclick={() => picked.delete(permKey(a.key, p.key))}>
                                                                    <i class={$A.icons.ui.cancelX} />
                                                                </button>
                                                            </li>
                                                        ))}
                                                    </ul>
                                                </li>
                                            ))}
                                    </ul>
                                    {attrs.withExpiry && (
                                        <div data-review-extra>
                                            <label>
                                                <span>{$L.l4295}</span>
                                                <input
                                                    type="date"
                                                    class="vp:input vp:input-sm"
                                                    value={expiresAt}
                                                    min={new Date(Date.now() + 86400000).toISOString().slice(0, 10)}
                                                    oninput={(e: Event) => (expiresAt = (e.target as HTMLInputElement).value)}
                                                />
                                                <small>{$L.l4409}</small>
                                            </label>
                                            <label>
                                                <span>{$L.l4410}</span>
                                                <input class="vp:input vp:input-sm vp:w-full" placeholder={$L.l4296} value={reason} oninput={(e: Event) => (reason = (e.target as HTMLInputElement).value)} />
                                            </label>
                                        </div>
                                    )}
                                    {error && <p data-error>{error}</p>}
                                </div>
                            )}
                        </div>
                        <footer>
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={close}>
                                {$L.l4312}
                            </button>
                            {step == 2 && (
                                <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost vp:mr-auto" onclick={() => (step = 1)}>
                                    ← {$L.l4411}
                                </button>
                            )}
                            {step == 1 ? (
                                <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" disabled={!picked.size} onclick={() => (step = 2)}>
                                    {$L.l4412} →
                                </button>
                            ) : (
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-sm vp:btn-primary"
                                    disabled={!picked.size || busy}
                                    onclick={() => {
                                        busy = true;
                                        error = "";
                                        attrs
                                            .onsubmit([...picked], expiresAt ? new Date(expiresAt + "T23:59:59").toISOString() : null, reason || null)
                                            .then(attrs.onclose)
                                            .catch((e: any) => (error = e?.response?.message || e?.message || $L.l104))
                                            .finally(() => ((busy = false), m.redraw()));
                                    }}
                                >
                                    {busy && <i class={$A.icons.ui.spinnerRing} />} {$L.l4413.replace("%n%", String(picked.size))}
                                </button>
                            )}
                        </footer>
                    </section>
                </div>
            );
        },
    };
};
