import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { DialogControls } from "@elements/DialogControls";


type Person = { id: number; name: string; email?: string; image?: string; viewedAt?: string; views?: number };
type Share = {
    link: boolean;
    linkExpires?: string | null;
    linkActive?: boolean;
    owner?: Person;
    people: Array<Person>;
    viaLink: Array<Person>;
    questions: number;
};

interface ShareThread extends VPTypeApp.DialogAttributes {
    id: string;
    name?: string;
    /** called after a change is saved (the sidebar shows the shared mark) */
    onShared?: (shared: boolean) => void;
}

export const threadLink = (id: string) => `${location.origin}/?thread=${encodeURIComponent(id)}`;

const ago = (when?: string | null) => {
    if (!when) return null;
    const s = Math.max(0, (Date.now() - new Date(when).getTime()) / 1000);
    if (s < 60) return $L.l2360;
    if (s < 3600) return `${Math.round(s / 60)} ${$L.l2854}`;
    if (s < 86400) return `${Math.round(s / 3600)} ${$L.l2855}`;
    const d = Math.round(s / 86400);
    return d == 1 ? $L.l2856 : `${d} ${$L.l2857}`;
};

const Avatar: m.Component<{ p: Person }> = {
    view: ({ attrs: { p } }) =>
        p.image ? (
            <img data-share-avatar src={p.image} alt="" />
        ) : (
            <span data-share-avatar style={{ "--hue": String((Number(p.id) * 47) % 360) } as any}>
                {(p.name || p.email || "?")
                    .split(/[\s@.]+/)
                    .filter(Boolean)
                    .slice(0, 2)
                    .map((w) => w[0]?.toUpperCase())
                    .join("")}
            </span>
        ),
};

/**
 * Share a PulseIQ chat. People are added as chips; each person shows whether and when they opened it; the link can
 * be limited to the people added or opened to anyone in the company, and can expire. Changes save as they are made.
 * Viewers see the chat live (new answers appear); asking further continues in their own copy.
 */
export const ShareThread: m.ClosureComponent<ShareThread> = ({ attrs }) => {
    let share: Share = { link: false, people: [], viaLink: [], questions: 0 },
        loading = true,
        saving = false,
        saved = false,
        copied = false,
        q = "",
        found: Array<Person> = [],
        picked: Array<Person> = [],
        active = 0,
        timer = 0,
        input: HTMLInputElement | null = null;
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        base = `${$V.api.endpoints.threads.collection}/${encodeURIComponent(attrs.id)}/share`,
        load = () =>
            $U.http
                .query({ url: base, background: true } as any)
                .then((res: any) => (share = { ...share, ...res }))
                .finally(() => ((loading = false), m.redraw())),
        save = async (linkDays?: number) => {
            saving = true;
            m.redraw();
            try {
                await $U.http.query({
                    url: base,
                    method: "PUT",
                    body: { link: share.link, people: share.people.map((p) => p.id), ...(linkDays != null ? { linkDays } : {}) },
                } as any);
                attrs.onShared?.(share.link || share.people.length > 0);
                await load();
                saved = true;
                setTimeout(() => ((saved = false), m.redraw()), 1800);
            } finally {
                saving = false;
                m.redraw();
            }
        },
        search = () => {
            clearTimeout(timer);
            timer = window.setTimeout(async () => {
                if (!q.trim()) return ((found = []), m.redraw());
                const res: any = await $U.http.query({ url: `/workiq/people?q=${encodeURIComponent(q.trim())}`, background: true } as any).catch(() => []);
                const taken = new Set([...share.people, ...picked].map((p) => p.id));
                found = ((Array.isArray(res) ? res : res?.data) ?? []).filter((p: Person) => !taken.has(p.id)).slice(0, 6);
                active = 0;
                m.redraw();
            }, 160);
        },
        pick = (p: Person) => {
            picked = [...picked, p];
            found = [];
            q = "";
            input?.focus();
        },
        invite = async () => {
            if (!picked.length) return;
            share.people = [...share.people, ...picked];
            const n = picked.length;
            picked = [];
            await save();
            $U.toast.open({ type: "success", message: n == 1 ? $L.l2858 : `${$L.l2041} ${n} ${$L.l2441}` });
        },
        copy = async () => {
            try {
                await navigator.clipboard.writeText(threadLink(attrs.id));
                copied = true;
                setTimeout(() => ((copied = false), m.redraw()), 2000);
            } catch {
                $U.toast.open({ type: "warning", message: threadLink(attrs.id) });
            }
        },
        expiryDays = () => {
            if (!share.linkExpires) return 0;
            const d = Math.round((new Date(share.linkExpires).getTime() - Date.now()) / 86400000);
            return d <= 1 ? 1 : d <= 7 ? 7 : 30;
        };
    dialog._screen.size = "small";
    load();

    return {
        view: () => {
            const restricted = !share.link,
                expired = share.link && share.linkActive === false;
            return (
                <article class="ShareThread" data-loading={loading ? "" : undefined}>
                    <header>
                        <span data-share-icon>
                            <i class="vp:i-[solar--share-linear]" />
                        </span>
                        <div>
                            <h3>{$L.l2832}</h3>
                            <small title={attrs.name}>{attrs.name}</small>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>

                    {/* invite */}
                    <div data-share-invite>
                        <div data-share-field onclick={() => input?.focus()}>
                            {picked.map((p) => (
                                <span data-share-chip>
                                    {m(Avatar, { p })}
                                    {p.name}
                                    <button type="button" title={$L.l2838} onclick={(e: Event) => (e.stopPropagation(), (picked = picked.filter((x) => x.id != p.id)))}>
                                        ✕
                                    </button>
                                </span>
                            ))}
                            <input
                                oncreate={({ dom }) => ((input = dom as HTMLInputElement), input.focus())}
                                placeholder={picked.length ? "" : $L.l2042}
                                value={q}
                                oninput={(e: InputEvent) => ((q = (e.target as HTMLInputElement).value), search())}
                                onkeydown={(e: KeyboardEvent) => {
                                    if (e.key == "ArrowDown" && found.length) (e.preventDefault(), (active = (active + 1) % found.length));
                                    else if (e.key == "ArrowUp" && found.length) (e.preventDefault(), (active = (active - 1 + found.length) % found.length));
                                    else if (e.key == "Enter") (e.preventDefault(), found[active] ? pick(found[active]) : invite());
                                    else if (e.key == "Backspace" && !q && picked.length) picked = picked.slice(0, -1);
                                }}
                            />
                        </div>
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" disabled={!picked.length || saving} onclick={invite}>
                            {$L.l1976}
                        </button>
                        {!!found.length && (
                            <ul data-share-found>
                                {found.map((p, k) => (
                                    <li>
                                        <button type="button" data-active={k == active} onmouseenter={() => (active = k)} onclick={() => pick(p)}>
                                            {m(Avatar, { p })}
                                            <span>
                                                <b>{p.name}</b>
                                                <small>{p.email}</small>
                                            </span>
                                        </button>
                                    </li>
                                ))}
                            </ul>
                        )}
                    </div>

                    {/* people with access */}
                    <section data-share-section>
                        <h4>{$L.l2044}</h4>
                        <ul data-share-people>
                            {share.owner && (
                                <li>
                                    {m(Avatar, { p: share.owner })}
                                    <span data-share-who>
                                        <b>
                                            {share.owner.name} <em>({$L.l2859})</em>
                                        </b>
                                        <small>{share.owner.email}</small>
                                    </span>
                                    <span data-share-role>{$L.l2040}</span>
                                </li>
                            )}
                            {share.people.map((p) => (
                                <li>
                                    {m(Avatar, { p })}
                                    <span data-share-who>
                                        <b>{p.name}</b>
                                        <small>{p.email}</small>
                                    </span>
                                    <span data-share-seen data-seen={p.viewedAt ? "" : undefined}>
                                        {p.viewedAt ? `${$L.l2860} ${ago(p.viewedAt)}` : $L.l2861}
                                    </span>
                                    <span data-share-role>{$L.l2837}</span>
                                    <button
                                        type="button"
                                        data-share-remove
                                        title={$L.l2046}
                                        onclick={() => ((share.people = share.people.filter((x) => x.id != p.id)), save())}
                                    >
                                        ✕
                                    </button>
                                </li>
                            ))}
                        </ul>
                        {!!share.viaLink.length && (
                            <p data-share-vialink>
                                <i class="vp:i-[solar--link-linear]" />
                                {$L.l2862}:{" "}
                                {share.viaLink.map((p, k) => (
                                    <span>
                                        {k ? ", " : ""}
                                        <b>{p.name}</b> {ago(p.viewedAt)}
                                    </span>
                                ))}
                            </p>
                        )}
                    </section>

                    {/* general access */}
                    <section data-share-section>
                        <h4>{$L.l1994}</h4>
                        <div data-share-general data-open={share.link ? "" : undefined}>
                            <span data-share-general-icon>
                                <i class={restricted ? "vp:i-[solar--lock-keyhole-minimalistic-linear]" : "vp:i-[solar--buildings-2-linear]"} />
                            </span>
                            <div>
                                <select
                                    value={share.link ? "link" : "restricted"}
                                    onchange={(e: Event) => ((share.link = (e.target as HTMLSelectElement).value == "link"), save(share.link ? expiryDays() : undefined))}
                                >
                                    <option value="restricted">{$L.l2321}</option>
                                    <option value="link">{$L.l2834}</option>
                                </select>
                                <small>
                                    {restricted
                                        ? $L.l2863
                                        : expired
                                          ? $L.l2864
                                          : share.linkExpires
                                            ? `${$L.l2865} ${new Date(share.linkExpires).toLocaleDateString(undefined, { month: "short", day: "numeric" })}.`
                                            : $L.l2866}
                                </small>
                            </div>
                            {share.link && (
                                <select data-share-expiry value={String(expired ? 0 : expiryDays())} onchange={(e: Event) => save(Number((e.target as HTMLSelectElement).value))}>
                                    <option value="0">{$L.l2867}</option>
                                    <option value="1">{$L.l2868}</option>
                                    <option value="7">{$L.l2869}</option>
                                    <option value="30">{$L.l2870}</option>
                                </select>
                            )}
                        </div>
                    </section>

                    <p data-share-note>
                        <i class="vp:i-[solar--info-circle-linear]" />
                        <span>
                            {$L.l2871}
                            {share.questions ? ` (${share.questions} ${share.questions == 1 ? $L.l2872 : $L.l2873} so far)` : ""}.{" "}
                            {$L.l2874}
                        </span>
                    </p>

                    <footer>
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-outline" data-share-copy data-copied={copied ? "" : undefined} onclick={copy}>
                            <i class={copied ? "vp:i-[solar--check-circle-linear]" : "vp:i-[solar--link-linear]"} />
                            {copied ? $L.l2001 : $L.l2000}
                        </button>
                        <small data-share-status>{saving ? $L.l1990 : saved ? $L.l1989 : ""}</small>
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" onclick={() => $U.dialog.close(attrs)}>
                            {$L.l2049}
                        </button>
                    </footer>
                </article>
            );
        },
    };
};
