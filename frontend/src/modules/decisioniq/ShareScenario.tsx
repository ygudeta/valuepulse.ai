import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { DialogControls } from "@elements/DialogControls";

type Level = "view" | "run";
type Person = {
    id: number;
    name: string;
    email?: string;
    image?: string;
    level?: Level | "owner";
    viewedAt?: string | null;
};
type Share = {
    access: "product" | "restricted";
    generalLevel: Level;
    product: string;
    owner?: Person;
    people: Array<Person>;
    canManage: boolean;
    myAccess?: string;
};

interface ShareScenario extends VPTypeApp.DialogAttributes {
    productId: string | number;
    scenarioKey: string;
    name: string;
    onShared?: (count: number) => void;
}

export const scenarioLink = (productId: string | number, key: string) =>
    `${location.origin}/decisioniq/${productId}/${key}`;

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

const levelLabel = (l?: string) => (l == "owner" ? $L.l4166 : l == "run" ? $L.l4160 : $L.l4161);

/**
 * Share a DecisionIQ scenario: people get "Can view" (setup, results, runs) or "Can run & edit" (change levers, run,
 * publish); everyone with access to the data product can be given view or run, or be kept out. The owner and managers of
 * the product change it. Product permissions still apply: sharing never opens data someone can't already read.
 */
export const ShareScenario: m.ClosureComponent<ShareScenario> = ({ attrs }) => {
    let share: Share = { access: "product", generalLevel: "view", product: "", people: [], canManage: false },
        loading = true,
        saving = false,
        saved = false,
        copied = false,
        error = "",
        q = "",
        found: Array<Person> = [],
        picked: Array<Person> = [],
        pickLevel: Level = "run",
        active = 0,
        timer = 0,
        input: HTMLInputElement | null = null;
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        base = `/products/${attrs.productId}/decisioniq/scenarios/${encodeURIComponent(attrs.scenarioKey)}/share`,
        load = () =>
            $U.http
                .query({ url: base, background: true } as any)
                .then((res: any) => (share = { ...share, ...(res?.data ?? res) }))
                .catch((e: any) => (error = e?.response?.message || $L.l104))
                .finally(() => ((loading = false), m.redraw())),
        save = async () => {
            saving = true;
            error = "";
            m.redraw();
            try {
                const res: any = await $U.http.query({
                    url: base,
                    method: "PUT",
                    body: {
                        access: share.access,
                        generalLevel: share.generalLevel,
                        people: share.people.map((p) => ({ id: p.id, level: p.level ?? "view" })),
                    },
                } as any);
                share = { ...share, ...(res?.data ?? res) };
                attrs.onShared?.(share.people.length);
                saved = true;
                setTimeout(() => ((saved = false), m.redraw()), 1800);
            } catch (e: any) {
                error = e?.response?.message || $L.l104;
            } finally {
                saving = false;
                m.redraw();
            }
        },
        search = () => {
            clearTimeout(timer);
            timer = window.setTimeout(async () => {
                if (!q.trim()) return ((found = []), m.redraw());
                const res: any = await $U.http
                    .query({ url: `/workiq/people?q=${encodeURIComponent(q.trim())}`, background: true } as any)
                    .catch(() => []);
                const taken = new Set(
                    [...share.people, ...picked, ...(share.owner ? [share.owner] : [])].map((p) => p.id),
                );
                found = ((Array.isArray(res) ? res : res?.data) ?? [])
                    .filter((p: Person) => !taken.has(p.id))
                    .slice(0, 6);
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
            share.people = [...share.people, ...picked.map((p) => ({ ...p, level: pickLevel }))];
            const n = picked.length;
            picked = [];
            await save();
            if (!error)
                $U.toast.open({ type: "success", message: (n == 1 ? $L.l4167 : $L.l4168).replace("%n%", String(n)) });
        },
        copy = async () => {
            const link = scenarioLink(attrs.productId, attrs.scenarioKey);
            try {
                await navigator.clipboard.writeText(link);
                copied = true;
                setTimeout(() => ((copied = false), m.redraw()), 2000);
            } catch {
                $U.toast.open({ type: "warning", message: link });
            }
        };
    dialog._screen.size = "small";
    load();

    return {
        view: () => {
            const manage = share.canManage,
                restricted = share.access == "restricted";
            return (
                <article class="ShareScenario" data-loading={loading ? "" : undefined}>
                    <header>
                        <span data-share-icon>
                            <i class="vp:i-[solar--share-linear]" />
                        </span>
                        <div>
                            <h3>{$L.l4159}</h3>
                            <small title={attrs.name}>{attrs.name}</small>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <div data-share-body>
                        {manage && (
                            <div data-share-invite>
                                <div data-share-field onclick={() => input?.focus()}>
                                    {picked.map((p) => (
                                        <span data-share-chip>
                                            {m(Avatar, { p })}
                                            {p.name}
                                            <button
                                                type="button"
                                                onclick={(e: Event) => (
                                                    e.stopPropagation(),
                                                    (picked = picked.filter((x) => x.id != p.id))
                                                )}
                                            >
                                                ✕
                                            </button>
                                        </span>
                                    ))}
                                    <input
                                        oncreate={({ dom }) => ((input = dom as HTMLInputElement), input.focus())}
                                        placeholder={picked.length ? "" : $L.l2042}
                                        value={q}
                                        oninput={(e: InputEvent) => (
                                            (q = (e.target as HTMLInputElement).value),
                                            search()
                                        )}
                                        onkeydown={(e: KeyboardEvent) => {
                                            if (e.key == "ArrowDown" && found.length)
                                                (e.preventDefault(), (active = (active + 1) % found.length));
                                            else if (e.key == "ArrowUp" && found.length)
                                                (e.preventDefault(),
                                                    (active = (active - 1 + found.length) % found.length));
                                            else if (e.key == "Enter")
                                                (e.preventDefault(), found[active] ? pick(found[active]) : invite());
                                            else if (e.key == "Backspace" && !q && picked.length)
                                                picked = picked.slice(0, -1);
                                        }}
                                    />
                                    {picked.length > 0 && (
                                        <select
                                            data-share-level
                                            value={pickLevel}
                                            onclick={(e: Event) => e.stopPropagation()}
                                            onchange={(e: Event) =>
                                                (pickLevel = (e.target as HTMLSelectElement).value as Level)
                                            }
                                        >
                                            <option value="run">{$L.l4160}</option>
                                            <option value="view">{$L.l4161}</option>
                                        </select>
                                    )}
                                </div>
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-primary vp:btn-sm"
                                    disabled={!picked.length || saving}
                                    onclick={invite}
                                >
                                    {$L.l1976}
                                </button>
                                {!!found.length && (
                                    <ul data-share-found>
                                        {found.map((p, k) => (
                                            <li>
                                                <button
                                                    type="button"
                                                    data-active={k == active}
                                                    onmouseenter={() => (active = k)}
                                                    onclick={() => pick(p)}
                                                >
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
                        )}

                        <section data-share-section>
                            <h4>{$L.l2044}</h4>
                            <ul data-share-people>
                                {share.owner && (
                                    <li>
                                        {m(Avatar, { p: share.owner })}
                                        <span data-share-who>
                                            <b>{share.owner.name}</b>
                                            <small>{share.owner.email}</small>
                                        </span>
                                        <span data-share-role>{$L.l4166}</span>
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
                                            {p.viewedAt ? $L.l4162 : $L.l2861}
                                        </span>
                                        {manage ? (
                                            <select
                                                data-share-level
                                                value={p.level}
                                                onchange={(e: Event) => (
                                                    (p.level = (e.target as HTMLSelectElement).value as Level),
                                                    save()
                                                )}
                                            >
                                                <option value="run">{$L.l4160}</option>
                                                <option value="view">{$L.l4161}</option>
                                            </select>
                                        ) : (
                                            <span data-share-role>{levelLabel(p.level)}</span>
                                        )}
                                        {manage && (
                                            <button
                                                type="button"
                                                data-share-remove
                                                title={$L.l2046}
                                                onclick={() => (
                                                    (share.people = share.people.filter((x) => x.id != p.id)),
                                                    save()
                                                )}
                                            >
                                                ✕
                                            </button>
                                        )}
                                    </li>
                                ))}
                            </ul>
                            {/* sharing never opens the product: someone without product access saw only "Nothing to see here" */}
                            {share.people.length > 0 && (
                                <p class="vp:text-xs vp:opacity-70 vp:mt-2" data-share-product-note>
                                    {$L.l6458.replace("%product%", share.product || "the data product")}
                                </p>
                            )}
                        </section>

                        <section data-share-section>
                            <h4>{$L.l1994}</h4>
                            <div data-share-general data-open={restricted ? undefined : ""}>
                                <span data-share-general-icon>
                                    <i
                                        class={
                                            restricted
                                                ? "vp:i-[solar--lock-keyhole-minimalistic-linear]"
                                                : "vp:i-[solar--buildings-2-linear]"
                                        }
                                    />
                                </span>
                                <div data-share-general-text>
                                    <div data-share-general-line>
                                        <select
                                            data-share-access
                                            disabled={!manage}
                                            value={share.access}
                                            onchange={(e: Event) => (
                                                (share.access = (e.target as HTMLSelectElement)
                                                    .value as Share["access"]),
                                                save()
                                            )}
                                        >
                                            <option value="restricted">{$L.l4163}</option>
                                            <option value="product">{$L.l4164}</option>
                                        </select>
                                        {!restricted && (
                                            <select
                                                data-share-expiry
                                                disabled={!manage}
                                                value={share.generalLevel}
                                                onchange={(e: Event) => (
                                                    (share.generalLevel = (e.target as HTMLSelectElement)
                                                        .value as Level),
                                                    save()
                                                )}
                                            >
                                                <option value="view">{$L.l4161}</option>
                                                <option value="run">{$L.l4160}</option>
                                            </select>
                                        )}
                                    </div>
                                    <small>
                                        {restricted
                                            ? $L.l4165
                                            : (share.generalLevel == "run" ? $L.l4169 : $L.l4170).replace(
                                                  "%p%",
                                                  share.product || "the data product",
                                              )}
                                    </small>
                                </div>
                            </div>
                        </section>

                        {error && <div class="vp:alert vp:text-sm vp:alert-error">{error}</div>}
                        <p data-share-note>
                            <i class="vp:i-[solar--info-circle-linear]" />
                            <span>
                                {manage ? $L.l4171 : $L.l4172.replace("%l%", levelLabel(share.myAccess).toLowerCase())}
                            </span>
                        </p>
                    </div>
                    <footer>
                        <button
                            type="button"
                            class="vp:btn vp:btn-outline vp:btn-sm"
                            data-share-copy
                            data-copied={copied ? "" : undefined}
                            onclick={copy}
                        >
                            <i class={copied ? "vp:i-[solar--check-circle-linear]" : "vp:i-[solar--link-linear]"} />
                            {copied ? $L.l2001 : $L.l2000}
                        </button>
                        <small data-share-status>{saving ? $L.l1990 : saved ? $L.l1989 : ""}</small>
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary vp:btn-sm"
                            onclick={() => $U.dialog.close(attrs)}
                        >
                            {$L.l2049}
                        </button>
                    </footer>
                </article>
            );
        },
    };
};
