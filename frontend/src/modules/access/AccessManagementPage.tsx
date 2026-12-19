import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { $V } from "@core/values";
import { PageWrapper } from "@elements/PageWrapper";
import { AddPermissions, permKey, scopesToKeys, keysToScopes } from "@modules/access/AddPermissions";
import type { PermissionArea } from "@modules/access/AddPermissions";
import { AccessRequestsSection, DataAccessSection, DepartmentsSection } from "@modules/access/DataAccess";
import { MfaSection } from "@modules/access/MfaSection";
import { IntegrationsSection } from "@modules/access/IntegrationsSection";
import { SecretsSection } from "@modules/access/SecretsSection";
import { AgentPage } from "@modules/access/AgentPage";
import { AgentVoicesSection, VoicePreviewSection } from "@modules/access/VoiceSection";
import { AgentsSection } from "@modules/access/AgentsSection";
import { AuditLogSection } from "@modules/access/AuditLogSection";
import { SupportAccessSection } from "@modules/access/SupportAccessSection";
import { AccessDefaultSetting } from "@modules/access/AccessDefaultSetting";
import { CertifiedSourcesSetting } from "@modules/access/CertifiedSourcesSetting";
import { entra, liveSearch, EntraChip, directoryIcon } from "@modules/access/EntraDirectory";
import type { EntraPerson, EntraGroupHit, DirectorySource } from "@modules/access/EntraDirectory";
import { UserUpsert } from "@modules/users/UserUpsert";
import { AccessRisk } from "@modules/governance/AccessRisk";
import { PagePlaceholder } from "@elements/PagePlaceholder";

/**
 * Access Management (after MuleSoft Anypoint): Users · Teams · Roles in one place.
 * A person's permissions = their roles (primary + additional) + their teams and what those inherit (Everyone
 * included) + permissions added for them. Every permission on a person's page says where it comes from.
 */

type Source = {
    kind: "role" | "team" | "added";
    id: string;
    name: string;
    via?: string;
    primary?: boolean;
    expiresAt?: string;
    by?: string;
    reason?: string;
};
type UserRow = {
    id: string;
    name: string;
    email: string;
    status: string;
    image?: string;
    you?: boolean;
    roles?: Array<{ id: string; name: string; primary: boolean }>;
    teams?: Array<{ key: string; name: string; type: string }>;
    permissions: number;
    added: number;
};
type UserDetail = {
    user: { id: string; name: string; email: string; status: string; image?: string; you?: boolean; kind?: string };
    roles: Array<{ id: string; name: string; description?: string; primary: boolean; permissions: number }>;
    /** their name can be changed by you (yours, or someone below you) */
    canRename?: boolean;
    /** you can deactivate / reactivate them (never yourself; the last administrator stays, checked by the server) */
    canChangeStatus?: boolean;
    teams: Array<{ key: string; name: string; type: string; direct: boolean; everyone: boolean; permissions: number }>;
    areas: Array<{
        key: string;
        label: string;
        permissions: Array<{
            key: string;
            label: string;
            description: string;
            sources: Array<Source>;
            canGrant: boolean;
        }>;
    }>;
    total: number;
    canEditRoles: boolean;
    canEditPermissions: boolean;
    canEditTeams: boolean;
    whyNot?: string;
    grants: Array<{
        id: string;
        kind: string;
        resource: string;
        via: string;
        permissions: Array<string>;
        expiry?: string;
        live: boolean;
    }>;
};
type TeamRow = {
    key: string;
    name: string;
    description?: string;
    parentKey?: string;
    everyone: boolean;
    members: number;
    maintainers: number;
    permissions: number;
    children: number;
    mine: boolean;
    linkedTo?: Array<{ id: string; name: string; source: DirectorySource }>;
};
type TeamDetail = {
    team: {
        key: string;
        name: string;
        description?: string;
        parentKey?: string;
        everyone: boolean;
        createdBy?: string;
    };
    path: Array<{ key: string; name: string }>;
    children: Array<{ key: string; name: string; members: number }>;
    members: Array<{
        id: string;
        name: string;
        email: string;
        status: string;
        type: "member" | "maintainer";
        addedBy?: string;
        /** "entra" = comes from a linked Entra group (managed: not removable by hand) */
        source?: string | null;
        groups?: Array<string> | null;
    }>;
    entraGroups?: Array<{
        id: string;
        name: string;
        linkedBy?: string;
        linkedAt?: string;
        memberCount: number;
        nested: number;
        lastSyncAt?: string;
        source?: DirectorySource;
    }>;
    permissions: Record<string, Array<string>>;
    inherited: Array<{ key: string; from: string; fromKey: string }>;
    catalog: Array<PermissionArea>;
    canEdit: boolean;
    canManageMembers: boolean;
    canDelete: boolean;
    whyNot?: string;
};
type RoleRow = {
    id: string;
    name: string;
    description?: string;
    members: number;
    permissions: number;
    technical: boolean;
    builtIn?: boolean;
};
type RoleDetail = {
    role: { id: string; name: string; description?: string; status: string; technical: boolean; builtIn?: boolean };
    members: Array<{ id: string; name: string; email: string; status: string; primary: boolean }>;
    permissions: Record<string, Array<string>>;
    catalog: Array<PermissionArea>;
    canEdit: boolean;
    canManageMembers: boolean;
    canDelete: boolean;
    whyNot?: string;
};

const api = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http
        .query<any>({ url, method, ...(body !== undefined ? { body } : {}), background: true } as any)
        .then((r: any) => (r?.data !== undefined && !Array.isArray(r) && Object.keys(r).length <= 2 ? r.data : r) as T);
const errorOf = (e: any) => e?.response?.message || e?.response?.title || e?.message || $L.l104;
const go = (path: string) => m.route.set(path);
const fmtDate = (s?: string | null) =>
    s ? new Date(s).toLocaleDateString(undefined, { month: "short", day: "numeric", year: "numeric" }) : "";
const initials = (n: string) =>
    n
        .split(/\s+/)
        .filter(Boolean)
        .slice(0, 2)
        .map((x) => x[0]?.toUpperCase())
        .join("");
const Avatar: m.Component<{ name: string }> = { view: ({ attrs }) => <span data-avatar>{initials(attrs.name)}</span> };

/** The one modal shell of Access Management: icon tile + title + subtitle, scrolling body, footer (primary action right) */
export const Modal: m.Component<{
    title: string;
    subtitle?: string;
    icon?: string;
    tone?: "danger";
    onclose: () => void;
    wide?: boolean;
    footer?: m.Children;
}> = {
    oncreate: ({ attrs, dom }) => {
        const esc = (e: KeyboardEvent) => e.key == "Escape" && attrs.onclose();
        (dom as any)._esc = esc;
        document.addEventListener("keydown", esc);
        (dom.querySelector("input:not([type=checkbox]):not([type=radio]), textarea") as HTMLElement | null)?.focus();
    },
    onremove: ({ dom }) => document.removeEventListener("keydown", (dom as any)._esc),
    // the backdrop handler must not return false: Mithril would preventDefault every click inside (checkboxes never tick)
    view: ({ attrs, children }) => (
        <div data-am-modal onclick={(e: Event) => { if (e.target == e.currentTarget) attrs.onclose(); }}>
            <section data-wide={attrs.wide ? "" : undefined} data-tone={attrs.tone} role="dialog" aria-modal="true">
                <header>
                    {attrs.icon && (
                        <span data-modal-icon>
                            <i class={attrs.icon} />
                        </span>
                    )}
                    <div>
                        <h3>{attrs.title}</h3>
                        {attrs.subtitle && <p>{attrs.subtitle}</p>}
                    </div>
                    <button type="button" data-modal-close title={$L.l4312} onclick={attrs.onclose}>
                        <i class={$A.icons.ui.cancelX} />
                    </button>
                </header>
                <div data-body>{children}</div>
                {attrs.footer && <footer>{attrs.footer}</footer>}
            </section>
        </div>
    ),
};

/** A search field for modal bodies */
const ModalSearch: m.Component<{ value: string; placeholder: string; oninput: (v: string) => void }> = {
    view: ({ attrs }) => (
        <label data-modal-search>
            <i class={$A.icons.ui.searchBold} />
            <input
                type="search"
                placeholder={attrs.placeholder}
                value={attrs.value}
                oninput={(e: Event) => attrs.oninput((e.target as HTMLInputElement).value)}
            />
        </label>
    ),
};

/** Choose a role to add to a person: search, role cards (business / technical, counts), already-held marked, optional "make primary" */
const RolePicker: m.ClosureComponent<{
    held: Set<string>;
    onpick: (roleId: string, primary: boolean) => Promise<unknown>;
    onclose: () => void;
}> = () => {
    let roles: Array<RoleRow> | null = null,
        q = "",
        picked = "",
        primary = false,
        busy = false,
        error = "";
    api<Array<RoleRow>>("/access/roles")
        .then((r) => (roles = r))
        .catch((e) => (error = errorOf(e)))
        .finally(m.redraw);
    return {
        view: ({ attrs }) => {
            // agent roles are only for AI agents (given under Integrations), never offered to people
            const list = (roles ?? []).filter(
                (r) => !r.name.startsWith("Agent · ") && (!q || `${r.name} ${r.description ?? ""}`.toLowerCase().includes(q.toLowerCase())),
            );
            return m(
                Modal,
                {
                    title: $L.l4345,
                    subtitle: $L.l4441,
                    icon: "vp:i-[hugeicons--user-shield-01]",
                    onclose: attrs.onclose,
                    footer: [
                        <label data-footer-check>
                            <input
                                type="checkbox"
                                class="vp:checkbox vp:checkbox-sm vp:checkbox-primary"
                                checked={primary}
                                onchange={() => (primary = !primary)}
                            />
                            {$L.l4442}
                        </label>,
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" onclick={attrs.onclose}>
                            {$L.l4312}
                        </button>,
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary vp:btn-sm"
                            disabled={!picked || busy}
                            onclick={() => {
                                busy = true;
                                error = "";
                                attrs
                                    .onpick(picked, primary)
                                    .then(attrs.onclose)
                                    .catch((e) => (error = errorOf(e)))
                                    .finally(() => ((busy = false), m.redraw()));
                            }}
                        >
                            {busy ? <i class={$A.icons.ui.spinnerRing} /> : <i class={$A.icons.ui.plus} />} {$L.l4345}
                        </button>,
                    ],
                },
                <div data-pick>
                    {m(ModalSearch, { value: q, placeholder: $L.l4443, oninput: (v) => (q = v) })}
                    {error && <p data-error>{error}</p>}
                    {!roles ? (
                        <div data-pick-skeleton>
                            {[1, 2, 3].map(() => (
                                <p class="vp:h-14 vp:skeleton vp:rounded-box" />
                            ))}
                        </div>
                    ) : (
                        <ul data-pick-list>
                            {list.map((r) => {
                                const has = attrs.held.has(r.id);
                                return (
                                    <li>
                                        <button
                                            type="button"
                                            data-pick-card
                                            aria-pressed={picked == r.id ? "true" : "false"}
                                            disabled={has}
                                            onclick={() => (picked = picked == r.id ? "" : r.id)}
                                        >
                                            <span data-pick-icon data-kind={r.technical ? "technical" : "business"}>
                                                <i
                                                    class={
                                                        r.technical
                                                            ? "vp:i-[hugeicons--database-02]"
                                                            : "vp:i-[hugeicons--user-shield-01]"
                                                    }
                                                />
                                            </span>
                                            <span data-pick-text>
                                                <b>
                                                    {r.name}
                                                    <em data-kind={r.technical ? "technical" : "business"}>
                                                        {r.technical ? $L.l4385 : $L.l4386}
                                                    </em>
                                                </b>
                                                <small>{r.description || $L.l4444}</small>
                                                <span data-pick-meta>
                                                    <span>
                                                        <i class="vp:i-[hugeicons--key-01]" /> {r.permissions}{" "}
                                                        {$L.l4346}
                                                    </span>
                                                    <span>
                                                        <i class="vp:i-[hugeicons--user-multiple]" /> {r.members}{" "}
                                                        {r.members == 1 ? $L.l4445 : $L.l4355}
                                                    </span>
                                                </span>
                                            </span>
                                            {has ? (
                                                <em data-has>{$L.l4446}</em>
                                            ) : (
                                                <i
                                                    data-check
                                                    class={
                                                        picked == r.id
                                                            ? "vp:i-[hugeicons--checkmark-circle-02]"
                                                            : "vp:i-[hugeicons--circle]"
                                                    }
                                                />
                                            )}
                                        </button>
                                    </li>
                                );
                            })}
                            {list.length == 0 && <li data-none>{$L.l4325}</li>}
                        </ul>
                    )}
                </div>,
            );
        },
    };
};

/** Pick people (for team and role members) */
const PeoplePicker: m.ClosureComponent<{
    title: string;
    exclude: Set<string>;
    withType?: boolean;
    onpick: (ids: Array<string>, type: string) => Promise<unknown>;
    onclose: () => void;
}> = () => {
    let people: Array<UserRow> | null = null,
        q = "",
        picked = new Set<string>(),
        type = "member",
        busy = false,
        error = "",
        directory = false;
    // people from the connected Entra directory, searched live; picking one creates their account if needed
    const fromEntra = liveSearch<EntraPerson>((x) => entra.searchUsers(x));
    const pickedEntra = new Map<string, EntraPerson>();
    entra.connected().then((c) => ((directory = c), m.redraw()));
    api<Array<UserRow>>("/access/users")
        // the provider's support account is never offered as a teammate (it is managed under Support access)
        .then((r) => (people = r.filter((p) => !/@support\.valuepulse\.invalid$/i.test(p.email ?? ""))))
        .catch((e) => (error = errorOf(e)))
        .finally(m.redraw);
    return {
        view: ({ attrs }) => {
            const list = (people ?? []).filter(
                (p) =>
                    !attrs.exclude.has(p.id) && (!q || `${p.name} ${p.email}`.toLowerCase().includes(q.toLowerCase())),
            );
            const shown = new Set(list.map((p) => p.id));
            const entraList = directory
                ? fromEntra.results.filter((e) => !e.userId || (!shown.has(e.userId) && !attrs.exclude.has(e.userId)))
                : [];
            const count = picked.size + pickedEntra.size;
            return m(
                Modal,
                {
                    title: attrs.title,
                    subtitle: attrs.withType ? $L.l4447 : $L.l4448,
                    icon: "vp:i-[hugeicons--user-add-01]",
                    onclose: attrs.onclose,
                    footer: [
                        <span data-footer-note>{count ? $L.l4449.replace("%n%", String(count)) : ""}</span>,
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" onclick={attrs.onclose}>
                            {$L.l4312}
                        </button>,
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary vp:btn-sm"
                            disabled={!count || busy}
                            onclick={() => {
                                busy = true;
                                error = "";
                                Promise.all(
                                    [...pickedEntra.values()].map((e) =>
                                        e.userId
                                            ? Promise.resolve(e.userId)
                                            : entra.resolve(e.id, e.source).then((u) => u.id),
                                    ),
                                )
                                    .then((ids) => attrs.onpick([...new Set([...picked, ...ids])], type))
                                    .then(attrs.onclose)
                                    .catch((e) => (error = errorOf(e)))
                                    .finally(() => ((busy = false), m.redraw()));
                            }}
                        >
                            {busy ? <i class={$A.icons.ui.spinnerRing} /> : <i class={$A.icons.ui.plus} />}{" "}
                            {$L.l4323.replace("%n%", String(count || ""))}
                        </button>,
                    ],
                },
                <div data-pick>
                    {m(ModalSearch, {
                        value: q,
                        placeholder: $L.l4324,
                        oninput: (v) => ((q = v), directory && fromEntra.run(v)),
                    })}
                    {attrs.withType && (
                        <div data-segment role="radiogroup">
                            {(["member", "maintainer"] as const).map((t) => (
                                <button
                                    type="button"
                                    role="radio"
                                    aria-checked={type == t ? "true" : "false"}
                                    onclick={() => (type = t)}
                                >
                                    <b>{t == "member" ? $L.l4321 : $L.l4322}</b>
                                    <small>{t == "member" ? $L.l4450 : $L.l4451}</small>
                                </button>
                            ))}
                        </div>
                    )}
                    {error && <p data-error>{error}</p>}
                    {!people ? (
                        <div data-pick-skeleton>
                            {[1, 2, 3].map(() => (
                                <p class="vp:h-12 vp:skeleton vp:rounded-box" />
                            ))}
                        </div>
                    ) : (
                        <ul data-pick-list>
                            {list.map((p) => (
                                <li>
                                    <button
                                        type="button"
                                        data-pick-card
                                        aria-pressed={picked.has(p.id) ? "true" : "false"}
                                        onclick={() => (picked.has(p.id) ? picked.delete(p.id) : picked.add(p.id))}
                                    >
                                        {m(Avatar, { name: p.name })}
                                        <span data-pick-text>
                                            <b>{p.name}</b>
                                            <small>{p.email}</small>
                                        </span>
                                        {p.roles?.find((r) => r.primary) && (
                                            <em data-role>{p.roles.find((r) => r.primary)!.name}</em>
                                        )}
                                        <i
                                            data-check
                                            class={
                                                picked.has(p.id)
                                                    ? "vp:i-[hugeicons--checkmark-square-02]"
                                                    : "vp:i-[hugeicons--square]"
                                            }
                                        />
                                    </button>
                                </li>
                            ))}
                            {entraList.map((e) => (
                                <li>
                                    <button
                                        type="button"
                                        data-pick-card
                                        aria-pressed={pickedEntra.has(`${e.source}:${e.id}`) ? "true" : "false"}
                                        onclick={() => {
                                            const k = `${e.source}:${e.id}`;
                                            pickedEntra.has(k) ? pickedEntra.delete(k) : pickedEntra.set(k, e);
                                        }}
                                    >
                                        {m(Avatar, { name: e.name })}
                                        <span data-pick-text>
                                            <b>{e.name}</b>
                                            <small>
                                                {e.email}
                                                {e.jobTitle && ` · ${e.jobTitle}`}
                                                {!e.userId && ` · ${$L.l5947}`}
                                            </small>
                                        </span>
                                        {m(
                                            EntraChip,
                                            e.guest ? { label: $L.l5938, source: e.source } : { source: e.source },
                                        )}
                                        <i
                                            data-check
                                            class={
                                                pickedEntra.has(`${e.source}:${e.id}`)
                                                    ? "vp:i-[hugeicons--checkmark-square-02]"
                                                    : "vp:i-[hugeicons--square]"
                                            }
                                        />
                                    </button>
                                </li>
                            ))}
                            {directory && fromEntra.loading && (
                                <li data-none>
                                    <i class={$A.icons.ui.spinnerRing} /> {$L.l5987}
                                </li>
                            )}
                            {list.length == 0 && entraList.length == 0 && !fromEntra.loading && (
                                <li data-none>{$L.l4325}</li>
                            )}
                        </ul>
                    )}
                </div>,
            );
        },
    };
};

/** Link a Microsoft Entra or Google Workspace group to a team: search the directories, see what it would change, then link and apply. */
type LinkPreview = {
    group: { id: string; name: string; description?: string };
    add: Array<{ id: string; name: string; email: string }>;
    remove: Array<{ id: string; name: string; email: string }>;
    wouldAdd: number;
    wouldRemove: number;
    groupMembers: number;
    notSignedUp: number;
    nestedGroups: number;
};
const EntraGroupLinker: m.ClosureComponent<{
    teamKey: string;
    /** "source:id" of the groups already linked */
    linked: Set<string>;
    sources: Record<DirectorySource, boolean>;
    onclose: () => void;
    onlinked: () => void;
}> = ({ attrs }) => {
    const search = liveSearch<EntraGroupHit>((q) => entra.searchGroups(q));
    let q = "",
        picked: EntraGroupHit | null = null,
        preview: LinkPreview | null = null,
        loading = false,
        busy = false,
        error = "";
    const pick = (g: EntraGroupHit) => {
        picked = g;
        preview = null;
        loading = true;
        error = "";
        api<LinkPreview>(`${entra.teamLinks(attrs.teamKey, g.source)}/preview?groupId=${g.id}`)
            .then((p) => (preview = p))
            .catch((e) => (error = errorOf(e)))
            .finally(() => ((loading = false), m.redraw()));
    };
    const names = (list: Array<{ name: string }>) =>
        list
            .slice(0, 8)
            .map((x) => x.name)
            .join(", ") + (list.length > 8 ? ` +${list.length - 8}` : "");
    return {
        view: () =>
            m(
                Modal,
                {
                    title:
                        attrs.sources.entra && attrs.sources.google
                            ? $L.l5988
                            : attrs.sources.google
                              ? $L.l5979
                              : $L.l5921,
                    subtitle: attrs.sources.google && !attrs.sources.entra ? $L.l5984 : $L.l5932,
                    icon:
                        attrs.sources.entra && attrs.sources.google
                            ? "vp:i-[hugeicons--user-group]"
                            : directoryIcon(attrs.sources.google ? "google" : "entra"),
                    onclose: attrs.onclose,
                    footer: [
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" onclick={attrs.onclose}>
                            {$L.l4312}
                        </button>,
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary vp:btn-sm"
                            disabled={!preview || busy}
                            onclick={() => {
                                busy = true;
                                error = "";
                                api(entra.teamLinks(attrs.teamKey, picked!.source), "POST", { groupId: picked!.id })
                                    .then(() => (attrs.onlinked(), attrs.onclose()))
                                    .catch((e) => (error = errorOf(e)))
                                    .finally(() => ((busy = false), m.redraw()));
                            }}
                        >
                            {busy ? <i class={$A.icons.ui.spinnerRing} /> : <i class="vp:i-[hugeicons--link-01]" />}{" "}
                            {$L.l5928}
                        </button>,
                    ],
                },
                <div data-pick>
                    {m(ModalSearch, {
                        value: q,
                        placeholder:
                            attrs.sources.entra && attrs.sources.google
                                ? $L.l5989
                                : attrs.sources.google
                                  ? $L.l5980
                                  : $L.l5922,
                        oninput: (v) => ((q = v), search.run(v)),
                    })}
                    {error && <p data-error>{error}</p>}
                    {search.error && <p data-error>{search.error}</p>}
                    <ul data-pick-list>
                        {search.q.length < 2 ? (
                            <li data-none>{$L.l5937}</li>
                        ) : search.loading ? (
                            <li data-none>
                                <i class={$A.icons.ui.spinnerRing} /> {$L.l5987}
                            </li>
                        ) : search.results.length == 0 ? (
                            <li data-none>{$L.l5934}</li>
                        ) : (
                            search.results.map((g) => (
                                <li>
                                    <button
                                        type="button"
                                        data-pick-card
                                        disabled={attrs.linked.has(`${g.source}:${g.id}`)}
                                        aria-pressed={
                                            picked?.id == g.id && picked?.source == g.source ? "true" : "false"
                                        }
                                        onclick={() => pick(g)}
                                    >
                                        <span data-avatar>
                                            <i class="vp:i-[hugeicons--user-group]" />
                                        </span>
                                        <span data-pick-text>
                                            <b>{g.name}</b>
                                            <small>
                                                {g.linkedTo.length
                                                    ? $L.l5935.replace(
                                                          "%name%",
                                                          g.linkedTo.map((t) => t.name).join(", "),
                                                      )
                                                    : g.description || g.mail || ""}
                                            </small>
                                        </span>
                                        {m(EntraChip, { source: g.source })}
                                    </button>
                                </li>
                            ))
                        )}
                    </ul>
                    {picked && (
                        <div data-entra-preview>
                            {loading ? (
                                <p class="vp:h-12 vp:skeleton vp:rounded-box" />
                            ) : (
                                preview && (
                                    <>
                                        <p>
                                            <b data-add>{$L.l5925.replace("%n%", String(preview.wouldAdd))}</b>
                                            {" · "}
                                            <b data-remove>{$L.l5926.replace("%n%", String(preview.wouldRemove))}</b>
                                        </p>
                                        {preview.add.length > 0 && <small>+ {names(preview.add)}</small>}
                                        {preview.remove.length > 0 && <small>− {names(preview.remove)}</small>}
                                        <small>
                                            {(picked.source == "google" ? $L.l5986 : $L.l5927)
                                                .replace("%n%", String(preview.groupMembers))
                                                .replace("%m%", String(preview.notSignedUp))}
                                            {preview.nestedGroups > 0 &&
                                                ` ${$L.l5942.replace("%n%", String(preview.nestedGroups))}.`}
                                        </small>
                                    </>
                                )
                            )}
                        </div>
                    )}
                </div>,
            ),
    };
};

/** Type-the-name confirmation for destructive actions */
const ConfirmDelete: m.ClosureComponent<{
    what: string;
    name: string;
    onconfirm: () => Promise<unknown>;
    onclose: () => void;
}> = () => {
    let typed = "",
        busy = false,
        error = "";
    return {
        view: ({ attrs }) =>
            m(
                Modal,
                {
                    title: $L.l4326.replace("%what%", attrs.what),
                    icon: "vp:i-[hugeicons--delete-02]",
                    tone: "danger",
                    onclose: attrs.onclose,
                    footer: [
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" onclick={attrs.onclose}>
                            {$L.l4312}
                        </button>,
                        <button
                            type="button"
                            class="vp:btn vp:btn-error vp:btn-sm"
                            disabled={typed.trim() != attrs.name || busy}
                            onclick={() => {
                                busy = true;
                                attrs.onconfirm().catch((e) => ((error = errorOf(e)), (busy = false), m.redraw()));
                            }}
                        >
                            {$L.l4327}
                        </button>,
                    ],
                },
                <div data-confirm>
                    <p>
                        {$L.l4328.split("%name%")[0]}
                        <code>{attrs.name}</code>
                        {$L.l4328.split("%name%")[1]}
                    </p>
                    <input
                        class="vp:input vp:w-full vp:input-sm"
                        value={typed}
                        oninput={(e: Event) => (typed = (e.target as HTMLInputElement).value)}
                        placeholder={attrs.name}
                    />
                    {error && <p data-error>{error}</p>}
                </div>,
            ),
    };
};

/** Permissions held by a role or team, grouped by area, with remove buttons (and inherited ones, read-only) */
const PermissionsTable: m.ClosureComponent<{
    catalog: Array<PermissionArea>;
    own: Record<string, Array<string>>;
    inherited?: Array<{ key: string; from: string }>;
    canEdit: boolean;
    onremove: (key: string) => void;
}> = () => {
    let q = "",
        showInherited = true;
    return {
        view: ({ attrs }) => {
            const own = new Set(scopesToKeys(attrs.own)),
                inh = new Map((attrs.inherited ?? []).map((x) => [x.key, x.from]));
            const rows = attrs.catalog
                .map((a) => ({
                    area: a,
                    perms: a.permissions.filter((p) => {
                        const k = permKey(a.key, p.key);
                        if (!own.has(k) && !(showInherited && inh.has(k))) return false;
                        return !q || `${a.label} ${p.label}`.toLowerCase().includes(q.toLowerCase());
                    }),
                }))
                .filter((r) => r.perms.length);
            return (
                <div data-perm-table>
                    <div data-tools>
                        <label class="vp:input vp:input-sm">
                            <i class={$A.icons.ui.searchBold} />
                            <input
                                type="search"
                                placeholder={$L.l4299}
                                value={q}
                                oninput={(e: Event) => (q = (e.target as HTMLInputElement).value)}
                            />
                        </label>
                        {attrs.inherited && (
                            <label data-toggle>
                                <input
                                    type="checkbox"
                                    class="vp:toggle vp:toggle-primary vp:toggle-sm"
                                    checked={showInherited}
                                    onchange={() => (showInherited = !showInherited)}
                                />
                                {$L.l4329}
                            </label>
                        )}
                    </div>
                    {rows.length == 0 ? (
                        <p data-none>{$L.l4330}</p>
                    ) : (
                        rows.map((r) => (
                            <section>
                                <h5>
                                    {r.area.label}
                                    <small>{r.perms.length}</small>
                                </h5>
                                <ul>
                                    {r.perms.map((p) => {
                                        const k = permKey(r.area.key, p.key),
                                            from = !own.has(k) ? inh.get(k) : undefined;
                                        return (
                                            <li data-inherited={from ? "" : undefined}>
                                                <span title={p.description}>
                                                    {p.label}
                                                    <i class="vp:i-[hugeicons--information-circle]" />
                                                </span>
                                                {from ? (
                                                    <em>{$L.l4331.replace("%team%", from)}</em>
                                                ) : (
                                                    attrs.canEdit && (
                                                        <button
                                                            type="button"
                                                            class="vp:btn vp:btn-ghost vp:btn-xs"
                                                            title={$L.l4332}
                                                            onclick={() => attrs.onremove(k)}
                                                        >
                                                            <i class={$A.icons.ui.cancelX} />
                                                        </button>
                                                    )
                                                )}
                                            </li>
                                        );
                                    })}
                                </ul>
                            </section>
                        ))
                    )}
                </div>
            );
        },
    };
};

// =============================================================== Users

const UsersSection: m.ClosureComponent = () => {
    let rows: Array<UserRow> | null = null,
        q = "",
        error = "";
    const load = () =>
        api<Array<UserRow>>("/access/users")
            .then((r) => (rows = r))
            .catch((e) => (error = errorOf(e)))
            .finally(m.redraw);
    load();
    return {
        view: () => {
            const list = (rows ?? []).filter(
                (u) =>
                    !q ||
                    `${u.name} ${u.email} ${u.roles?.map((r) => r.name).join(" ")}`
                        .toLowerCase()
                        .includes(q.toLowerCase()),
            );
            return (
                <div data-section>
                    <header data-section-head>
                        <h2>{$L.l037}</h2>
                        <label class="vp:input vp:input-sm">
                            <i class={$A.icons.ui.searchBold} />
                            <input
                                type="search"
                                placeholder={$L.l4333}
                                value={q}
                                oninput={(e: Event) => (q = (e.target as HTMLInputElement).value)}
                            />
                        </label>
                        {/** Add a person by hand: they sign in later with Google or Microsoft using this email */}
                        {$U.auth.can($A.permissions.userCreate, $A.scopes.users) && (
                            <button
                                class="vp:btn vp:btn-primary vp:btn-sm"
                                data-add-user
                                onclick={() => $U.dialog.open(UserUpsert, { callback: load })}
                            >
                                <i class={$A.icons.ui.plus} />
                                {$L.l046}
                            </button>
                        )}
                    </header>
                    {error && <p data-error>{error}</p>}
                    <table data-am-table>
                        <thead>
                            <tr>
                                <th>{$L.l064}</th>
                                <th>{$L.l036}</th>
                                <th>{$L.l4334}</th>
                                <th>{$L.l4291}</th>
                                <th>{$L.l4335}</th>
                            </tr>
                        </thead>
                        <tbody>
                            {!rows
                                ? [1, 2, 3, 4].map(() => (
                                      <tr>
                                          <td colspan="5">
                                              <p class="vp:h-6 vp:skeleton" />
                                          </td>
                                      </tr>
                                  ))
                                : list.map((u) => (
                                      <tr onclick={() => go(`/access/users/${u.id}`)}>
                                          <td>
                                              <span data-who>
                                                  {m(Avatar, { name: u.name })}
                                                  <span>
                                                      <b>
                                                          {u.name} {u.you && <small data-you>{$L.l4336}</small>}
                                                      </b>
                                                      <small>{u.email}</small>
                                                  </span>
                                              </span>
                                          </td>
                                          <td>
                                              <span data-chips>
                                                  {(u.roles ?? []).map((r) => (
                                                      <em data-primary={r.primary ? "" : undefined}>{r.name}</em>
                                                  ))}
                                              </span>
                                          </td>
                                          <td>
                                              <span data-chips>
                                                  {(u.teams ?? []).map((t) => (
                                                      <em>{t.name}</em>
                                                  ))}
                                              </span>
                                          </td>
                                          <td>
                                              <b>{u.permissions}</b>
                                              {u.added > 0 && (
                                                  <small data-added>
                                                      +{u.added} {$L.l4337}
                                                  </small>
                                              )}
                                          </td>
                                          <td>
                                              <span data-status={u.status}>{u.status}</span>
                                          </td>
                                      </tr>
                                  ))}
                        </tbody>
                    </table>
                </div>
            );
        },
    };
};

const UserPage: m.ClosureComponent<{ id: string }> = ({ attrs }) => {
    let d: UserDetail | null = null,
        error = "",
        tab = (m.route.param("tab") as string) || "permissions",
        filter: "all" | "has" | "missing" = "has",
        q = "",
        open = new Set<string>(),
        wizard = false,
        rolePicker = false,
        // account changes: the name being edited, and the deactivate / reactivate confirmation
        nameDraft: string | null = null,
        statusAsk = false,
        accountBusy = false,
        accountError = "";
    const setProfile = (body: { name?: string; status?: string }) => {
        accountBusy = true;
        accountError = "";
        return api<UserDetail>(`/access/users/${attrs.id}/profile`, "PUT", body)
            .then((r) => ((d = r), (nameDraft = null), (statusAsk = false)))
            .catch((e) => (accountError = errorOf(e)))
            .finally(() => ((accountBusy = false), m.redraw()));
    };
    const load = () =>
        api<UserDetail>(`/access/users/${attrs.id}`)
            .then((r) => (d = r))
            .catch((e) => (error = errorOf(e)))
            .finally(m.redraw);
    load();
    const addedKeys = () =>
        d!.areas.flatMap((a) =>
            a.permissions.filter((p) => p.sources.some((s) => s.kind == "added")).map((p) => permKey(a.key, p.key)),
        );
    const setAdded = (keys: Array<string>, expiresAt?: string | null, reason?: string | null) =>
        api<UserDetail>(`/access/users/${attrs.id}/permissions`, "PUT", { added: keys, expiresAt, reason }).then(
            (r) => ((d = r), m.redraw()),
        );
    const setRoles = (primary: string, extra: Array<string>) =>
        api<UserDetail>(`/access/users/${attrs.id}/roles`, "PUT", { primaryRoleId: primary, roleIds: extra })
            .then((r) => ((d = r), (error = "")))
            .catch((e) => (error = errorOf(e)))
            .finally(m.redraw);
    const sourceChip = (s: Source) =>
        s.kind == "role" ? (
            <em data-src="role" title={$L.l4338}>
                <i class="vp:i-[hugeicons--user-shield-01]" />
                {s.name}
            </em>
        ) : s.kind == "team" ? (
            <em data-src="team" title={s.via ? $L.l4339.replace("%team%", s.via) : $L.l4340}>
                <i class="vp:i-[hugeicons--user-group]" />
                {s.name}
                {s.via ? ` ← ${s.via}` : ""}
            </em>
        ) : (
            <em data-src="added" title={[s.by && `${$L.l4301} ${s.by}`, s.reason].filter(Boolean).join(" · ")}>
                <i class="vp:i-[hugeicons--key-01]" />
                {$L.l4302}
                {s.expiresAt ? ` · ${$L.l4303} ${fmtDate(s.expiresAt)}` : ""}
            </em>
        );
    return {
        view: () => {
            if (!d)
                return <div data-section>{error ? <p data-error>{error}</p> : <p class="vp:h-40 vp:skeleton" />}</div>;
            const u = d.user,
                held = (a: UserDetail["areas"][0]) => a.permissions.filter((p) => p.sources.length).length;
            return (
                <div data-section>
                    <nav data-crumbs>
                        <a onclick={() => go("/access/users")}>{$L.l037}</a> / <b>{u.name}</b>
                    </nav>
                    <header data-entity-head>
                        {m(Avatar, { name: u.name })}
                        <div>
                            <h2>
                                {u.name} {u.you && <small data-you>{$L.l4336}</small>}
                            </h2>
                            <small>
                                {u.email} · <span data-status={u.status}>{u.status}</span>
                            </small>
                        </div>
                        <dl>
                            <div>
                                <dt>{$L.l036}</dt>
                                <dd>{d.roles.length}</dd>
                            </div>
                            <div>
                                <dt>{$L.l4334}</dt>
                                <dd>{d.teams.length}</dd>
                            </div>
                            <div>
                                <dt>{$L.l4291}</dt>
                                <dd>{d.total}</dd>
                            </div>
                        </dl>
                        {(d.canRename || d.canChangeStatus) && (
                            <span data-head-actions>
                                {d.canRename && (
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-sm"
                                        onclick={() => ((nameDraft = u.name), (accountError = ""))}
                                    >
                                        <i class="vp:i-[hugeicons--edit-02]" /> {$L.l6000}
                                    </button>
                                )}
                                {d.canChangeStatus && (
                                    <button
                                        type="button"
                                        class={`vp:btn vp:btn-sm ${u.status == "active" ? "vp:btn-outline vp:btn-error" : ""}`}
                                        onclick={() => ((statusAsk = true), (accountError = ""))}
                                    >
                                        <i
                                            class={
                                                u.status == "active"
                                                    ? "vp:i-[hugeicons--user-block-01]"
                                                    : "vp:i-[hugeicons--user-check-01]"
                                            }
                                        />{" "}
                                        {u.status == "active" ? $L.l6001 : $L.l6002}
                                    </button>
                                )}
                            </span>
                        )}
                    </header>
                    {nameDraft != null &&
                        m(
                            Modal,
                            {
                                title: $L.l6017.replace("%name%", u.name),
                                icon: "vp:i-[hugeicons--edit-02]",
                                onclose: () => (nameDraft = null),
                                footer: [
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-ghost vp:btn-sm"
                                        onclick={() => (nameDraft = null)}
                                    >
                                        {$L.l4312}
                                    </button>,
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-primary vp:btn-sm"
                                        disabled={accountBusy || !nameDraft.trim() || nameDraft.trim() == u.name}
                                        onclick={() => setProfile({ name: nameDraft!.trim() })}
                                    >
                                        {accountBusy && <i class={$A.icons.ui.spinnerRing} />} {$L.l047}
                                    </button>,
                                ],
                            },
                            <div data-form>
                                <label>
                                    <span>{$L.l064}</span>
                                    <input
                                        class="vp:input vp:w-full vp:input-sm"
                                        maxlength={100}
                                        value={nameDraft}
                                        oninput={(e: Event) => (nameDraft = (e.target as HTMLInputElement).value)}
                                    />
                                    {!nameDraft.trim() && <small data-field-error>{$L.l6013}</small>}
                                </label>
                                <label>
                                    <span>{$L.l204}</span>
                                    <input class="vp:input vp:w-full vp:input-sm" value={u.email} disabled />
                                    {/* email is the sign-in identity (and the Entra / Google link): not editable here */}
                                    <small>{$L.l6007}</small>
                                </label>
                                {accountError && <p data-error>{accountError}</p>}
                            </div>,
                        )}
                    {statusAsk &&
                        m(
                            Modal,
                            {
                                title: (u.status == "active" ? $L.l6003 : $L.l6005).replace("%name%", u.name),
                                subtitle: u.status == "active" ? $L.l6004 : $L.l6006,
                                icon:
                                    u.status == "active"
                                        ? "vp:i-[hugeicons--user-block-01]"
                                        : "vp:i-[hugeicons--user-check-01]",
                                tone: u.status == "active" ? "danger" : undefined,
                                onclose: () => (statusAsk = false),
                                footer: [
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-ghost vp:btn-sm"
                                        onclick={() => (statusAsk = false)}
                                    >
                                        {$L.l4312}
                                    </button>,
                                    <button
                                        type="button"
                                        class={`vp:btn vp:btn-sm ${u.status == "active" ? "vp:btn-error" : "vp:btn-primary"}`}
                                        disabled={accountBusy}
                                        onclick={() => setProfile({ status: u.status == "active" ? "disabled" : "active" })}
                                    >
                                        {accountBusy && <i class={$A.icons.ui.spinnerRing} />}{" "}
                                        {u.status == "active" ? $L.l6001 : $L.l6002}
                                    </button>,
                                ],
                            },
                            accountError ? <p data-error>{accountError}</p> : null,
                        )}
                    <nav data-tabs>
                        {[
                            ["permissions", $L.l092],
                            ["roles", $L.l036],
                            ["teams", $L.l4334],
                            ["data", $L.l4306],
                        ].map(([k, l]) => (
                            <button type="button" aria-selected={tab == k ? "true" : "false"} onclick={() => (tab = k)}>
                                {l}
                            </button>
                        ))}
                    </nav>
                    {error && <p data-error>{error}</p>}
                    {!d.canEditRoles && d.whyNot && (
                        <p data-hint>
                            <i class="vp:i-[hugeicons--lock]" /> {d.whyNot}
                        </p>
                    )}

                    {tab == "permissions" && (
                        <div data-tab-body>
                            <p data-explain>{$L.l4341}</p>
                            <div data-tools>
                                <div role="tablist">
                                    {(["has", "missing", "all"] as const).map((f) => (
                                        <button
                                            type="button"
                                            role="tab"
                                            aria-selected={filter == f ? "true" : "false"}
                                            onclick={() => (filter = f)}
                                        >
                                            {{ all: $L.l4018, has: $L.l4297, missing: $L.l4298 }[f]}
                                        </button>
                                    ))}
                                </div>
                                <label class="vp:input vp:input-sm">
                                    <i class={$A.icons.ui.searchBold} />
                                    <input
                                        type="search"
                                        placeholder={$L.l4299}
                                        value={q}
                                        oninput={(e: Event) => (q = (e.target as HTMLInputElement).value)}
                                    />
                                </label>
                                {d.canEditPermissions && (
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-primary vp:btn-sm"
                                        onclick={() => (wizard = true)}
                                    >
                                        <i class={$A.icons.ui.plus} /> {$L.l4342}
                                    </button>
                                )}
                            </div>
                            <ul data-areas>
                                {d.areas.map((a) => {
                                    const perms = a.permissions.filter((p) => {
                                        const on = p.sources.length > 0;
                                        if (filter == "has" && !on) return false;
                                        if (filter == "missing" && on) return false;
                                        return !q || `${a.label} ${p.label}`.toLowerCase().includes(q.toLowerCase());
                                    });
                                    if (!perms.length) return null;
                                    const expanded = open.has(a.key) || !!q || filter == "has";
                                    return (
                                        <li data-area>
                                            <button
                                                type="button"
                                                data-area-head
                                                onclick={() => (open.has(a.key) ? open.delete(a.key) : open.add(a.key))}
                                            >
                                                <i
                                                    class={
                                                        expanded ? $A.icons.ui.chevronDown : $A.icons.ui.chevronRight
                                                    }
                                                />
                                                <b>{a.label}</b>
                                                <span data-meter>
                                                    <span style={`width:${(held(a) / a.permissions.length) * 100}%`} />
                                                </span>
                                                <small>
                                                    {held(a)}/{a.permissions.length}
                                                </small>
                                            </button>
                                            {expanded && (
                                                <ul data-perm-rows>
                                                    {perms.map((p) => {
                                                        const k = permKey(a.key, p.key),
                                                            added = p.sources.some((s) => s.kind == "added");
                                                        return (
                                                            <li data-on={p.sources.length ? "" : undefined}>
                                                                <i
                                                                    data-tick
                                                                    class={
                                                                        p.sources.length
                                                                            ? "vp:i-[hugeicons--checkmark-circle-02]"
                                                                            : "vp:i-[hugeicons--circle]"
                                                                    }
                                                                />
                                                                <span title={p.description}>{p.label}</span>
                                                                <span data-sources>
                                                                    {p.sources.map(sourceChip)}
                                                                    {added && d!.canEditPermissions && (
                                                                        <button
                                                                            type="button"
                                                                            class="vp:btn vp:btn-ghost vp:btn-xs"
                                                                            title={$L.l4343}
                                                                            onclick={() =>
                                                                                setAdded(
                                                                                    addedKeys().filter((x) => x != k),
                                                                                ).catch(
                                                                                    (e) => (
                                                                                        (error = errorOf(e)),
                                                                                        m.redraw()
                                                                                    ),
                                                                                )
                                                                            }
                                                                        >
                                                                            <i class={$A.icons.ui.cancelX} />
                                                                        </button>
                                                                    )}
                                                                </span>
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
                    )}

                    {tab == "roles" && (
                        <div data-tab-body>
                            <div data-tools>
                                <p data-explain>{$L.l4344}</p>
                                {d.canEditRoles && (
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-primary vp:btn-sm"
                                        onclick={() => (rolePicker = true)}
                                    >
                                        <i class={$A.icons.ui.plus} /> {$L.l4345}
                                    </button>
                                )}
                            </div>
                            <ul data-cards>
                                {d.roles.map((r) => (
                                    <li>
                                        <i class="vp:i-[hugeicons--user-shield-01]" />
                                        <div>
                                            <a onclick={() => go(`/access/roles/${r.id}`)}>
                                                <b>{r.name}</b>
                                            </a>
                                            <small>
                                                {r.permissions} {$L.l4346}
                                                {r.description ? ` · ${r.description}` : ""}
                                            </small>
                                        </div>
                                        {r.primary ? (
                                            <em data-badge>{$L.l4347}</em>
                                        ) : (
                                            d!.canEditRoles && [
                                                <button
                                                    type="button"
                                                    class="vp:btn vp:btn-ghost vp:btn-xs"
                                                    onclick={() => {
                                                        const prim = d!.roles.find((x) => x.primary)!;
                                                        setRoles(r.id, [
                                                            ...d!.roles
                                                                .filter((x) => !x.primary && x.id != r.id)
                                                                .map((x) => x.id),
                                                            prim.id,
                                                        ]);
                                                    }}
                                                >
                                                    {$L.l4348}
                                                </button>,
                                                <button
                                                    type="button"
                                                    class="vp:btn vp:btn-ghost vp:btn-xs"
                                                    title={$L.l4349}
                                                    onclick={() =>
                                                        setRoles(
                                                            d!.roles.find((x) => x.primary)!.id,
                                                            d!.roles
                                                                .filter((x) => !x.primary && x.id != r.id)
                                                                .map((x) => x.id),
                                                        )
                                                    }
                                                >
                                                    <i class={$A.icons.ui.cancelX} />
                                                </button>,
                                            ]
                                        )}
                                    </li>
                                ))}
                            </ul>
                        </div>
                    )}

                    {tab == "teams" && (
                        <div data-tab-body>
                            <p data-explain>{$L.l4350}</p>
                            <ul data-cards>
                                {d.teams.map((t) => (
                                    <li data-dim={t.direct ? undefined : ""}>
                                        <i class="vp:i-[hugeicons--user-group]" />
                                        <div>
                                            <a onclick={() => go(`/access/teams/${t.key}`)}>
                                                <b>{t.name}</b>
                                            </a>
                                            <small>
                                                {t.permissions} {$L.l4346}
                                            </small>
                                        </div>
                                        <em data-badge data-type={t.type}>
                                            {{ member: $L.l4321, maintainer: $L.l4322, inherited: $L.l4351 }[t.type] ??
                                                t.type}
                                        </em>
                                    </li>
                                ))}
                            </ul>
                        </div>
                    )}

                    {tab == "data" && (
                        <div data-tab-body>
                            <p data-explain>{$L.l4352}</p>
                            {d.grants.length == 0 ? (
                                <p data-none>{$L.l4307}</p>
                            ) : (
                                <ul data-cards>
                                    {d.grants.map((g) => (
                                        <li data-dim={g.live ? undefined : ""}>
                                            <i class="vp:i-[hugeicons--package]" />
                                            <div>
                                                <b>{g.resource}</b>
                                                <small>
                                                    {g.kind} · {g.via == "role" ? $L.l4353 : $L.l4309}
                                                    {g.expiry ? ` · ${$L.l4303} ${fmtDate(g.expiry)}` : ""}
                                                </small>
                                            </div>
                                            <span data-chips>
                                                {g.permissions.slice(0, 4).map((p) => (
                                                    <em>{p}</em>
                                                ))}
                                            </span>
                                        </li>
                                    ))}
                                </ul>
                            )}
                        </div>
                    )}

                    {wizard &&
                        m(AddPermissions, {
                            title: $L.l4354.replace("%name%", u.name),
                            catalog: d.areas.map((a) => ({
                                key: a.key,
                                label: a.label,
                                permissions: a.permissions.map((p) => ({
                                    key: p.key,
                                    label: p.label,
                                    description: p.description,
                                })),
                            })),
                            held: new Set(
                                d.areas.flatMap((a) =>
                                    a.permissions.filter((p) => p.sources.length).map((p) => permKey(a.key, p.key)),
                                ),
                            ),
                            withExpiry: true,
                            onclose: () => (wizard = false),
                            onsubmit: (keys, expiresAt, reason) =>
                                setAdded([...addedKeys(), ...keys], expiresAt, reason),
                        })}
                    {rolePicker &&
                        m(RolePicker, {
                            held: new Set(d.roles.map((x) => x.id)),
                            onclose: () => (rolePicker = false),
                            onpick: (id, makePrimary) => {
                                const prim = d!.roles.find((x) => x.primary)?.id ?? id,
                                    extras = d!.roles.filter((x) => !x.primary).map((x) => x.id);
                                return api<UserDetail>(
                                    `/access/users/${attrs.id}/roles`,
                                    "PUT",
                                    makePrimary
                                        ? { primaryRoleId: id, roleIds: [...extras, prim].filter((x) => x != id) }
                                        : { primaryRoleId: prim, roleIds: [...extras, id] },
                                ).then((r) => ((d = r), (error = ""), m.redraw()));
                            },
                        })}
                </div>
            );
        },
    };
};

// =============================================================== Teams

const TeamsSection: m.ClosureComponent = () => {
    let data: { teams: Array<TeamRow>; canCreate: boolean } | null = null,
        error = "",
        creating = false,
        form = { name: "", description: "", parentKey: "" };
    const load = () =>
        api<{ teams: Array<TeamRow>; canCreate: boolean }>("/access/teams")
            .then((r) => (data = r))
            .catch((e) => (error = errorOf(e)))
            .finally(m.redraw);
    load();
    const tree = (teams: Array<TeamRow>) => {
        const out: Array<{ t: TeamRow; depth: number }> = [];
        const walk = (parent: string | undefined, depth: number) =>
            teams
                .filter((t) => (t.parentKey ?? undefined) == parent)
                .forEach((t) => (out.push({ t, depth }), walk(t.key, depth + 1)));
        walk(undefined, 0);
        return out;
    };
    return {
        view: () => (
            <div data-section>
                <header data-section-head>
                    <h2>{$L.l4334}</h2>
                    {data?.canCreate && (
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary vp:btn-sm"
                            onclick={() => (
                                (creating = true),
                                (form = {
                                    name: "",
                                    description: "",
                                    parentKey: data!.teams.find((t) => t.everyone)?.key ?? "",
                                })
                            )}
                        >
                            <i class={$A.icons.ui.plus} /> {$L.l4356}
                        </button>
                    )}
                </header>
                <p data-explain>{$L.l4357}</p>
                {error && <p data-error>{error}</p>}
                <table data-am-table>
                    <thead>
                        <tr>
                            <th>{$L.l064}</th>
                            <th>{$L.l4358}</th>
                            <th>{$L.l092}</th>
                            <th>{$L.l4359}</th>
                            <th>{$L.l5920}</th>
                        </tr>
                    </thead>
                    <tbody>
                        {!data
                            ? [1, 2, 3].map(() => (
                                  <tr>
                                      <td colspan="5">
                                          <p class="vp:h-6 vp:skeleton" />
                                      </td>
                                  </tr>
                              ))
                            : tree(data.teams).map(({ t, depth }) => (
                                  <tr onclick={() => go(`/access/teams/${t.key}`)}>
                                      <td>
                                          <span data-tree style={`padding-left:${depth * 22}px`}>
                                              {depth > 0 && (
                                                  <i data-branch class="vp:i-[hugeicons--arrow-move-down-right]" />
                                              )}
                                              <i
                                                  class={
                                                      t.everyone
                                                          ? "vp:i-[hugeicons--building-03]"
                                                          : "vp:i-[hugeicons--user-group]"
                                                  }
                                              />
                                              <span>
                                                  <b>{t.name}</b>
                                                  {t.description && <small>{t.description}</small>}
                                              </span>
                                          </span>
                                      </td>
                                      <td>
                                          {t.members}
                                          {/* cell captions are their own line, so no leading "·"; singular for one */}
                                          {t.maintainers > 0 && (
                                              <small>
                                                  {t.maintainers}{" "}
                                                  {t.maintainers == 1 ? $L.l4322.toLowerCase() : $L.l4360}
                                              </small>
                                          )}
                                      </td>
                                      <td>{t.permissions}</td>
                                      <td>{t.children}</td>
                                      <td>
                                          <span data-linked-to>
                                              {(t.linkedTo ?? []).map((g) =>
                                                  m(EntraChip, { label: g.name, source: g.source }),
                                              )}
                                          </span>
                                      </td>
                                  </tr>
                              ))}
                    </tbody>
                </table>
                {creating &&
                    data &&
                    m(
                        Modal,
                        {
                            title: $L.l4356,
                            subtitle: $L.l4453,
                            icon: "vp:i-[hugeicons--user-group]",
                            onclose: () => (creating = false),
                            footer: [
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-ghost vp:btn-sm"
                                    onclick={() => (creating = false)}
                                >
                                    {$L.l4312}
                                </button>,
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-primary vp:btn-sm"
                                    disabled={form.name.trim().length < 2}
                                    onclick={() =>
                                        api<TeamDetail>("/access/teams", "POST", form)
                                            .then((r) => go(`/access/teams/${r.team.key}`))
                                            .catch((e) => ((error = errorOf(e)), (creating = false), m.redraw()))
                                    }
                                >
                                    {$L.l4361}
                                </button>,
                            ],
                        },
                        <div data-form>
                            <label>
                                <span>{$L.l064}</span>
                                <input
                                    class="vp:input vp:w-full vp:input-sm"
                                    value={form.name}
                                    oninput={(e: Event) => (form.name = (e.target as HTMLInputElement).value)}
                                    placeholder={$L.l4362}
                                />
                            </label>
                            <label>
                                <span>{$L.l4363}</span>
                                <input
                                    class="vp:input vp:w-full vp:input-sm"
                                    value={form.description}
                                    oninput={(e: Event) => (form.description = (e.target as HTMLInputElement).value)}
                                />
                            </label>
                            <label>
                                <span>{$L.l4364}</span>
                                <select
                                    class="vp:select vp:w-full vp:select-sm"
                                    value={form.parentKey}
                                    onchange={(e: Event) => (form.parentKey = (e.target as HTMLSelectElement).value)}
                                >
                                    {tree(data.teams).map(({ t, depth }) => (
                                        <option value={t.key}>{`${"  ".repeat(depth)}${t.name}`}</option>
                                    ))}
                                </select>
                                <small>{$L.l4365}</small>
                            </label>
                        </div>,
                    )}
            </div>
        ),
    };
};

const TeamPage: m.ClosureComponent<{ id: string }> = ({ attrs }) => {
    let d: TeamDetail | null = null,
        all: Array<TeamRow> = [],
        error = "",
        tab = "members",
        wizard = false,
        picker = false,
        linker = false,
        unlinking: { id: string; name: string; remove: number; source: DirectorySource } | null = null,
        confirm = false,
        form = { name: "", description: "", parentKey: "" };
    let directory = false,
        sources: Record<DirectorySource, boolean> = { entra: false, google: false };
    entra.sources().then((s) => ((sources = s), (directory = s.entra || s.google), m.redraw()));
    const load = () =>
        api<TeamDetail>(`/access/teams/${attrs.id}`)
            .then(
                (r) => (
                    (d = r),
                    (form = {
                        name: r.team.name,
                        description: r.team.description ?? "",
                        parentKey: r.team.parentKey ?? "",
                    })
                ),
            )
            .catch((e) => (error = errorOf(e)))
            .finally(m.redraw);
    load();
    api<{ teams: Array<TeamRow> }>("/access/teams")
        .then((r) => ((all = r.teams), m.redraw()))
        .catch(() => undefined);
    const save = (p: Promise<TeamDetail>) =>
        p
            .then((r) => ((d = r), (error = "")))
            .catch((e) => (error = errorOf(e)))
            .finally(m.redraw);
    const setMembers = (members: Array<{ userId: string; type: string }>) =>
        save(api<TeamDetail>(`/access/teams/${attrs.id}/members`, "PUT", { members }));
    const current = () => d!.members.map((x) => ({ userId: x.id, type: x.type }));
    return {
        view: () => {
            if (!d)
                return <div data-section>{error ? <p data-error>{error}</p> : <p class="vp:h-40 vp:skeleton" />}</div>;
            const t = d.team;
            return (
                <div data-section>
                    <nav data-crumbs>
                        <a onclick={() => go("/access/teams")}>{$L.l4334}</a>
                        {d.path.map((p, i) =>
                            i == d!.path.length - 1 ? (
                                <>
                                    {" / "}
                                    <b>{p.name}</b>
                                </>
                            ) : (
                                <>
                                    {" / "}
                                    <a onclick={() => go(`/access/teams/${p.key}`)}>{p.name}</a>
                                </>
                            ),
                        )}
                    </nav>
                    <header data-entity-head>
                        <span data-avatar>
                            <i class={t.everyone ? "vp:i-[hugeicons--building-03]" : "vp:i-[hugeicons--user-group]"} />
                        </span>
                        <div>
                            <h2>{t.name}</h2>
                            <small>{t.description}</small>
                        </div>
                        <dl>
                            <div>
                                <dt>{$L.l4358}</dt>
                                <dd>{d.members.length}</dd>
                            </div>
                            <div>
                                <dt>{$L.l092}</dt>
                                <dd>{scopesToKeys(d.permissions).length}</dd>
                            </div>
                            <div>
                                <dt>{$L.l4366}</dt>
                                <dd>{d.inherited.length}</dd>
                            </div>
                        </dl>
                    </header>
                    <nav data-tabs>
                        {[
                            ["members", $L.l4358],
                            ["permissions", $L.l092],
                            ["children", $L.l4359],
                            ["settings", $L.l4367],
                        ].map(([k, l]) => (
                            <button type="button" aria-selected={tab == k ? "true" : "false"} onclick={() => (tab = k)}>
                                {l}
                            </button>
                        ))}
                    </nav>
                    {error && <p data-error>{error}</p>}
                    {d.whyNot && (
                        <p data-hint>
                            <i class="vp:i-[hugeicons--information-circle]" /> {d.whyNot}
                        </p>
                    )}

                    {tab == "members" && (
                        <div data-tab-body>
                            <div data-tools>
                                <p data-explain>{$L.l4368}</p>
                                <span data-tools-actions>
                                    {d.canEdit && !t.everyone && (
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-sm"
                                            disabled={!directory}
                                            title={directory ? "" : $L.l6012}
                                            onclick={() => (linker = true)}
                                        >
                                            {sources.entra == sources.google ? (
                                                <>
                                                    <i class={directoryIcon("entra")} />
                                                    <i class={directoryIcon("google")} /> {$L.l5988}
                                                </>
                                            ) : sources.google ? (
                                                <>
                                                    <i class={directoryIcon("google")} /> {$L.l5979}
                                                </>
                                            ) : (
                                                <>
                                                    <i class={directoryIcon("entra")} /> {$L.l5921}
                                                </>
                                            )}
                                        </button>
                                    )}
                                    {d.canManageMembers && (
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-primary vp:btn-sm"
                                            onclick={() => (picker = true)}
                                        >
                                            <i class={$A.icons.ui.plus} /> {$L.l4369}
                                        </button>
                                    )}
                                </span>
                            </div>
                            {d.canEdit && !t.everyone && !directory && <small data-link-hint>{$L.l6012}</small>}
                            {(["entra", "google"] as const).map((src) => {
                                const links = (d!.entraGroups ?? []).filter((g) => (g.source ?? "entra") == src);
                                return (
                                    links.length > 0 && (
                                        <div data-entra-links data-source={src}>
                                            <h4>
                                                <i class={directoryIcon(src)} /> {src == "google" ? $L.l5983 : $L.l5931}
                                            </h4>
                                            <small>{src == "google" ? $L.l5984 : $L.l5932}</small>
                                            <ul>
                                                {links.map((g) => (
                                                    <li>
                                                        <b>{g.name}</b>
                                                        <small>
                                                            {$L.l5946.replace("%n%", String(g.memberCount))}
                                                            {g.nested > 0 &&
                                                                ` · ${$L.l5942.replace("%n%", String(g.nested))}`}
                                                            {g.linkedBy &&
                                                                ` · ${$L.l5941.replace("%who%", g.linkedBy)}`}
                                                        </small>
                                                        {d!.canEdit && (
                                                            <button
                                                                type="button"
                                                                class="vp:btn vp:btn-ghost vp:btn-xs"
                                                                onclick={() =>
                                                                    api<{ wouldRemove: number }>(
                                                                        `${entra.teamLinks(attrs.id, src)}/preview?groupId=${g.id}&unlink=true`,
                                                                    )
                                                                        .then(
                                                                            (p) => (
                                                                                (unlinking = {
                                                                                    id: g.id,
                                                                                    name: g.name,
                                                                                    remove: p.wouldRemove,
                                                                                    source: src,
                                                                                }),
                                                                                m.redraw()
                                                                            ),
                                                                        )
                                                                        .catch(
                                                                            (e) => ((error = errorOf(e)), m.redraw()),
                                                                        )
                                                                }
                                                            >
                                                                {$L.l5929}
                                                            </button>
                                                        )}
                                                    </li>
                                                ))}
                                            </ul>
                                        </div>
                                    )
                                );
                            })}
                            <table data-am-table>
                                <thead>
                                    <tr>
                                        <th>{$L.l064}</th>
                                        <th>{$L.l4370}</th>
                                        <th />
                                    </tr>
                                </thead>
                                <tbody>
                                    {d.members.map((x) => (
                                        <tr>
                                            <td>
                                                <span data-who>
                                                    {m(Avatar, { name: x.name })}
                                                    <span>
                                                        <a onclick={() => go(`/access/users/${x.id}`)}>
                                                            <b>{x.name}</b>
                                                        </a>
                                                        <small>{x.email}</small>
                                                    </span>
                                                    {(x.source == "entra" || x.source == "google") && (
                                                        <span
                                                            title={`${x.source == "google" ? $L.l5982 : $L.l5924}${x.groups?.length ? ` (${x.groups.join(", ")})` : ""}`}
                                                        >
                                                            {m(EntraChip, { source: x.source })}
                                                        </span>
                                                    )}
                                                </span>
                                            </td>
                                            <td>
                                                {d!.canManageMembers ? (
                                                    <select
                                                        class="vp:select vp:w-auto vp:select-xs"
                                                        value={x.type}
                                                        onchange={(e: Event) =>
                                                            setMembers(
                                                                current().map((c) =>
                                                                    c.userId == x.id
                                                                        ? {
                                                                              ...c,
                                                                              type: (e.target as HTMLSelectElement)
                                                                                  .value,
                                                                          }
                                                                        : c,
                                                                ),
                                                            )
                                                        }
                                                    >
                                                        <option value="member">{$L.l4321}</option>
                                                        <option value="maintainer">{$L.l4322}</option>
                                                    </select>
                                                ) : (
                                                    <em data-badge data-type={x.type}>
                                                        {x.type == "maintainer" ? $L.l4322 : $L.l4321}
                                                    </em>
                                                )}
                                            </td>
                                            <td>
                                                {d!.canManageMembers && x.source != "entra" && x.source != "google" && (
                                                    <button
                                                        type="button"
                                                        class="vp:btn vp:btn-ghost vp:btn-xs"
                                                        title={$L.l4371}
                                                        onclick={() =>
                                                            setMembers(current().filter((c) => c.userId != x.id))
                                                        }
                                                    >
                                                        <i class={$A.icons.ui.cancelX} />
                                                    </button>
                                                )}
                                            </td>
                                        </tr>
                                    ))}
                                    {d.members.length == 0 && (
                                        <tr>
                                            <td colspan="3" data-none>
                                                {$L.l4372}
                                            </td>
                                        </tr>
                                    )}
                                </tbody>
                            </table>
                        </div>
                    )}

                    {tab == "permissions" && (
                        <div data-tab-body>
                            <div data-tools>
                                <p data-explain>{t.everyone ? $L.l4373 : $L.l4374}</p>
                                {d.canEdit && (
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-primary vp:btn-sm"
                                        onclick={() => (wizard = true)}
                                    >
                                        <i class={$A.icons.ui.plus} /> {$L.l4342}
                                    </button>
                                )}
                            </div>
                            {m(PermissionsTable, {
                                catalog: d.catalog,
                                own: d.permissions,
                                inherited: d.inherited,
                                canEdit: d.canEdit,
                                onremove: (k) =>
                                    save(
                                        api<TeamDetail>(`/access/teams/${attrs.id}/permissions`, "PUT", {
                                            scopes: keysToScopes(scopesToKeys(d!.permissions).filter((x) => x != k)),
                                        }),
                                    ),
                            })}
                        </div>
                    )}

                    {tab == "children" && (
                        <div data-tab-body>
                            <p data-explain>{$L.l4375}</p>
                            <ul data-cards>
                                {d.children.map((c) => (
                                    <li>
                                        <i class="vp:i-[hugeicons--user-group]" />
                                        <div>
                                            <a onclick={() => go(`/access/teams/${c.key}`)}>
                                                <b>{c.name}</b>
                                            </a>
                                            <small>
                                                {c.members} {c.members == 1 ? $L.l4445 : $L.l4355}
                                            </small>
                                        </div>
                                    </li>
                                ))}
                                {d.children.length == 0 && <p data-none>{$L.l4376}</p>}
                            </ul>
                        </div>
                    )}

                    {tab == "settings" && (
                        <div data-tab-body>
                            <div data-form>
                                <label>
                                    <span>{$L.l064}</span>
                                    <input
                                        class="vp:input vp:w-full vp:input-sm"
                                        disabled={!d.canEdit}
                                        value={form.name}
                                        oninput={(e: Event) => (form.name = (e.target as HTMLInputElement).value)}
                                    />
                                </label>
                                <label>
                                    <span>{$L.l4363}</span>
                                    <input
                                        class="vp:input vp:w-full vp:input-sm"
                                        disabled={!d.canEdit}
                                        value={form.description}
                                        oninput={(e: Event) =>
                                            (form.description = (e.target as HTMLInputElement).value)
                                        }
                                    />
                                </label>
                                {!t.everyone && (
                                    <label>
                                        <span>{$L.l4364}</span>
                                        <select
                                            class="vp:select vp:w-full vp:select-sm"
                                            disabled={!d.canEdit}
                                            value={form.parentKey}
                                            onchange={(e: Event) =>
                                                (form.parentKey = (e.target as HTMLSelectElement).value)
                                            }
                                        >
                                            {all
                                                .filter((x) => x.key != t.key)
                                                .map((x) => (
                                                    <option value={x.key}>{x.name}</option>
                                                ))}
                                        </select>
                                        <small>{$L.l4377}</small>
                                    </label>
                                )}
                                {d.canEdit && (
                                    <div>
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-primary vp:btn-sm"
                                            onclick={() =>
                                                save(api<TeamDetail>(`/access/teams/${attrs.id}`, "PUT", form))
                                            }
                                        >
                                            {$L.l4378}
                                        </button>
                                    </div>
                                )}
                            </div>
                            {d.canDelete && (
                                <div data-danger>
                                    <div>
                                        <b>{$L.l4379}</b>
                                        <small>{$L.l4380}</small>
                                    </div>
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-outline vp:btn-error vp:btn-sm"
                                        onclick={() => (confirm = true)}
                                    >
                                        {$L.l4379}
                                    </button>
                                </div>
                            )}
                        </div>
                    )}

                    {wizard &&
                        m(AddPermissions, {
                            title: $L.l4381.replace("%name%", t.name),
                            catalog: d.catalog,
                            held: new Set([...scopesToKeys(d.permissions), ...d.inherited.map((x) => x.key)]),
                            onclose: () => (wizard = false),
                            onsubmit: (keys) =>
                                api<TeamDetail>(`/access/teams/${attrs.id}/permissions`, "PUT", {
                                    scopes: keysToScopes([...scopesToKeys(d!.permissions), ...keys]),
                                }).then((r) => ((d = r), m.redraw())),
                        })}
                    {picker &&
                        m(PeoplePicker, {
                            title: $L.l4369,
                            exclude: new Set(d.members.map((x) => x.id)),
                            withType: true,
                            onclose: () => (picker = false),
                            onpick: (ids, type) =>
                                api<TeamDetail>(`/access/teams/${attrs.id}/members`, "PUT", {
                                    members: [...current(), ...ids.map((id) => ({ userId: id, type }))],
                                }).then((r) => ((d = r), m.redraw())),
                        })}
                    {linker &&
                        m(EntraGroupLinker, {
                            teamKey: attrs.id,
                            linked: new Set((d.entraGroups ?? []).map((g) => `${g.source ?? "entra"}:${g.id}`)),
                            sources,
                            onclose: () => (linker = false),
                            onlinked: () => load(),
                        })}
                    {unlinking &&
                        m(
                            Modal,
                            {
                                title: $L.l5930.replace("%name%", unlinking.name),
                                subtitle: unlinking.remove
                                    ? $L.l5945.replace("%n%", String(unlinking.remove))
                                    : $L.l5936,
                                icon: directoryIcon(unlinking.source),
                                onclose: () => (unlinking = null),
                                footer: [
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-ghost vp:btn-sm"
                                        onclick={() => (unlinking = null)}
                                    >
                                        {$L.l4312}
                                    </button>,
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-primary vp:btn-sm"
                                        onclick={() => {
                                            const g = unlinking!;
                                            unlinking = null;
                                            api(`${entra.teamLinks(attrs.id, g.source)}/${g.id}`, "DELETE")
                                                .then(() => load())
                                                .catch((e) => ((error = errorOf(e)), m.redraw()));
                                        }}
                                    >
                                        {$L.l5929}
                                    </button>,
                                ],
                            },
                            <div />,
                        )}
                    {confirm &&
                        m(ConfirmDelete, {
                            what: $L.l4382,
                            name: t.name,
                            onclose: () => (confirm = false),
                            onconfirm: () => api(`/access/teams/${attrs.id}`, "DELETE").then(() => go("/access/teams")),
                        })}
                </div>
            );
        },
    };
};

// =============================================================== Roles

const RolesSection: m.ClosureComponent = () => {
    let rows: Array<RoleRow> | null = null,
        error = "",
        creating = false,
        form = { name: "", description: "" };
    api<Array<RoleRow>>("/access/roles")
        .then((r) => (rows = r))
        .catch((e) => (error = errorOf(e)))
        .finally(m.redraw);
    return {
        view: () => (
            <div data-section>
                <header data-section-head>
                    <h2>{$L.l036}</h2>
                    {$U.auth.can($A.permissions.roleCreate, $A.scopes.roles) && (
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary vp:btn-sm"
                            onclick={() => ((creating = true), (form = { name: "", description: "" }))}
                        >
                            <i class={$A.icons.ui.plus} /> {$L.l4383}
                        </button>
                    )}
                </header>
                <p data-explain>{$L.l4384}</p>
                {error && <p data-error>{error}</p>}
                <table data-am-table>
                    <thead>
                        <tr>
                            <th>{$L.l064}</th>
                            <th>{$L.l4358}</th>
                            <th>{$L.l092}</th>
                            <th>{$L.l4363}</th>
                        </tr>
                    </thead>
                    <tbody>
                        {!rows
                            ? [1, 2, 3].map(() => (
                                  <tr>
                                      <td colspan="4">
                                          <p class="vp:h-6 vp:skeleton" />
                                      </td>
                                  </tr>
                              ))
                            : rows.map((r) => (
                                  <tr onclick={() => go(`/access/roles/${r.id}`)}>
                                      <td>
                                          <span data-who>
                                              <i class="vp:i-[hugeicons--user-shield-01]" />
                                              <b>{r.name}</b>
                                              <em data-kind={r.technical ? "technical" : "business"}>
                                                  {r.technical ? $L.l4385 : $L.l4386}
                                              </em>
                                              {r.builtIn && (
                                                  <em data-kind="builtin" title={$L.l6009}>
                                                      {$L.l6008}
                                                  </em>
                                              )}
                                          </span>
                                      </td>
                                      <td>{r.members}</td>
                                      <td>{r.permissions}</td>
                                      <td>
                                          <small>{r.description}</small>
                                      </td>
                                  </tr>
                              ))}
                    </tbody>
                </table>
                {creating &&
                    m(
                        Modal,
                        {
                            title: $L.l4383,
                            subtitle: $L.l4454,
                            icon: "vp:i-[hugeicons--user-shield-01]",
                            onclose: () => (creating = false),
                            footer: [
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-ghost vp:btn-sm"
                                    onclick={() => (creating = false)}
                                >
                                    {$L.l4312}
                                </button>,
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-primary vp:btn-sm"
                                    disabled={form.name.trim().length < 2}
                                    onclick={() =>
                                        api<any>("/roles", "POST", {
                                            name: form.name.trim(),
                                            note: form.description.trim(),
                                            status: "active",
                                            scopes: {},
                                        })
                                            .then((r) => go(`/access/roles/${r?.id ?? r?.data?.id}?tab=permissions`))
                                            .catch((e) => ((error = errorOf(e)), (creating = false), m.redraw()))
                                    }
                                >
                                    {$L.l4361}
                                </button>,
                            ],
                        },
                        <div data-form>
                            <label>
                                <span>{$L.l064}</span>
                                <input
                                    class="vp:input vp:w-full vp:input-sm"
                                    value={form.name}
                                    oninput={(e: Event) => (form.name = (e.target as HTMLInputElement).value)}
                                    placeholder={$L.l4387}
                                />
                            </label>
                            <label>
                                <span>{$L.l4363}</span>
                                <input
                                    class="vp:input vp:w-full vp:input-sm"
                                    value={form.description}
                                    oninput={(e: Event) => (form.description = (e.target as HTMLInputElement).value)}
                                />
                            </label>
                        </div>,
                    )}
            </div>
        ),
    };
};

const RolePage: m.ClosureComponent<{ id: string }> = ({ attrs }) => {
    let d: RoleDetail | null = null,
        error = "",
        tab = (m.route.param("tab") as string) || "members",
        wizard = false,
        picker = false,
        confirm = false,
        form = { name: "", description: "" };
    const load = () =>
        api<RoleDetail>(`/access/roles/${attrs.id}`)
            .then((r) => ((d = r), (form = { name: r.role.name, description: r.role.description ?? "" })))
            .catch((e) => (error = errorOf(e)))
            .finally(m.redraw);
    load();
    const save = (p: Promise<RoleDetail>) =>
        p
            .then((r) => ((d = r), (error = "")))
            .catch((e) => (error = errorOf(e)))
            .finally(m.redraw);
    const setScopes = (keys: Array<string>) =>
        save(api<RoleDetail>(`/access/roles/${attrs.id}/permissions`, "PUT", { scopes: keysToScopes(keys) }));
    return {
        view: () => {
            if (!d)
                return <div data-section>{error ? <p data-error>{error}</p> : <p class="vp:h-40 vp:skeleton" />}</div>;
            const r = d.role;
            return (
                <div data-section>
                    <nav data-crumbs>
                        <a onclick={() => go("/access/roles")}>{$L.l036}</a> / <b>{r.name}</b>
                    </nav>
                    <header data-entity-head>
                        <span data-avatar>
                            <i class="vp:i-[hugeicons--user-shield-01]" />
                        </span>
                        <div>
                            <h2>
                                {r.name}{" "}
                                <em data-kind={r.technical ? "technical" : "business"}>
                                    {r.technical ? $L.l4385 : $L.l4386}
                                </em>
                                {r.builtIn && (
                                    <em data-kind="builtin" title={$L.l6009}>
                                        {$L.l6008}
                                    </em>
                                )}
                            </h2>
                            <small>{r.description}</small>
                        </div>
                        <dl>
                            <div>
                                <dt>{$L.l4358}</dt>
                                <dd>{d.members.length}</dd>
                            </div>
                            <div>
                                <dt>{$L.l092}</dt>
                                <dd>{scopesToKeys(d.permissions).length}</dd>
                            </div>
                        </dl>
                    </header>
                    <nav data-tabs>
                        {[
                            ["members", $L.l4358],
                            ["permissions", $L.l092],
                            ["settings", $L.l4367],
                        ].map(([k, l]) => (
                            <button type="button" aria-selected={tab == k ? "true" : "false"} onclick={() => (tab = k)}>
                                {l}
                            </button>
                        ))}
                    </nav>
                    {error && <p data-error>{error}</p>}
                    {d.whyNot && (
                        <p data-hint>
                            <i class="vp:i-[hugeicons--lock]" /> {d.whyNot}
                        </p>
                    )}

                    {tab == "members" && (
                        <div data-tab-body>
                            <div data-tools>
                                <p data-explain>{$L.l4388}</p>
                                {d.canManageMembers && (
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-primary vp:btn-sm"
                                        onclick={() => (picker = true)}
                                    >
                                        <i class={$A.icons.ui.plus} /> {$L.l4369}
                                    </button>
                                )}
                            </div>
                            <table data-am-table>
                                <thead>
                                    <tr>
                                        <th>{$L.l064}</th>
                                        <th>{$L.l4370}</th>
                                        <th />
                                    </tr>
                                </thead>
                                <tbody>
                                    {d.members.map((x) => (
                                        <tr>
                                            <td>
                                                <span data-who>
                                                    {m(Avatar, { name: x.name })}
                                                    <span>
                                                        <a onclick={() => go(`/access/users/${x.id}`)}>
                                                            <b>{x.name}</b>
                                                        </a>
                                                        <small>{x.email}</small>
                                                    </span>
                                                </span>
                                            </td>
                                            <td>
                                                <em data-badge>{x.primary ? $L.l4347 : $L.l4389}</em>
                                            </td>
                                            <td>
                                                {d!.canManageMembers && (
                                                    <button
                                                        type="button"
                                                        class="vp:btn vp:btn-ghost vp:btn-xs"
                                                        title={$L.l4371}
                                                        onclick={() =>
                                                            save(
                                                                api<RoleDetail>(
                                                                    `/access/roles/${attrs.id}/members/${x.id}`,
                                                                    "DELETE",
                                                                ),
                                                            )
                                                        }
                                                    >
                                                        <i class={$A.icons.ui.cancelX} />
                                                    </button>
                                                )}
                                            </td>
                                        </tr>
                                    ))}
                                    {d.members.length == 0 && (
                                        <tr>
                                            <td colspan="3" data-none>
                                                {$L.l4372}
                                            </td>
                                        </tr>
                                    )}
                                </tbody>
                            </table>
                        </div>
                    )}

                    {tab == "permissions" && (
                        <div data-tab-body>
                            <div data-tools>
                                <p data-explain>{$L.l4390}</p>
                                {d.canEdit && (
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-primary vp:btn-sm"
                                        onclick={() => (wizard = true)}
                                    >
                                        <i class={$A.icons.ui.plus} /> {$L.l4342}
                                    </button>
                                )}
                            </div>
                            {m(PermissionsTable, {
                                catalog: d.catalog,
                                own: d.permissions,
                                canEdit: d.canEdit,
                                onremove: (k) => setScopes(scopesToKeys(d!.permissions).filter((x) => x != k)),
                            })}
                        </div>
                    )}

                    {tab == "settings" && (
                        <div data-tab-body>
                            <div data-form>
                                <label>
                                    <span>{$L.l064}</span>
                                    <input
                                        class="vp:input vp:w-full vp:input-sm"
                                        disabled={!d.canEdit || !!r.builtIn}
                                        value={form.name}
                                        oninput={(e: Event) => (form.name = (e.target as HTMLInputElement).value)}
                                    />
                                </label>
                                <label>
                                    <span>{$L.l4363}</span>
                                    <input
                                        class="vp:input vp:w-full vp:input-sm"
                                        disabled={!d.canEdit}
                                        value={form.description}
                                        oninput={(e: Event) =>
                                            (form.description = (e.target as HTMLInputElement).value)
                                        }
                                    />
                                </label>
                                {r.builtIn && (
                                    <p data-hint>
                                        <i class="vp:i-[hugeicons--lock]" /> {$L.l6009}
                                    </p>
                                )}
                                {d.canEdit && (
                                    <div>
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-primary vp:btn-sm"
                                            onclick={() =>
                                                api(`/roles/${attrs.id}`, "PUT", {
                                                    name: form.name.trim(),
                                                    note: form.description.trim(),
                                                    status: d!.role.status || "active",
                                                    scopes: d!.permissions,
                                                })
                                                    .then(load)
                                                    .catch((e) => ((error = errorOf(e)), m.redraw()))
                                            }
                                        >
                                            {$L.l4378}
                                        </button>
                                    </div>
                                )}
                            </div>
                            {d.canDelete && (
                                <div data-danger>
                                    <div>
                                        <b>{$L.l4391}</b>
                                        <small>{d.members.length ? $L.l4392 : $L.l4393}</small>
                                    </div>
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-outline vp:btn-error vp:btn-sm"
                                        disabled={d.members.length > 0}
                                        onclick={() => (confirm = true)}
                                    >
                                        {$L.l4391}
                                    </button>
                                </div>
                            )}
                        </div>
                    )}

                    {wizard &&
                        m(AddPermissions, {
                            title: $L.l4381.replace("%name%", r.name),
                            catalog: d.catalog,
                            held: new Set(scopesToKeys(d.permissions)),
                            onclose: () => (wizard = false),
                            onsubmit: (keys) =>
                                api<RoleDetail>(`/access/roles/${attrs.id}/permissions`, "PUT", {
                                    scopes: keysToScopes([...scopesToKeys(d!.permissions), ...keys]),
                                }).then((x) => ((d = x), m.redraw())),
                        })}
                    {picker &&
                        m(PeoplePicker, {
                            title: $L.l4369,
                            exclude: new Set(d.members.map((x) => x.id)),
                            onclose: () => (picker = false),
                            onpick: (ids) =>
                                api<RoleDetail>(`/access/roles/${attrs.id}/members`, "POST", { userIds: ids }).then(
                                    (x) => ((d = x), m.redraw()),
                                ),
                        })}
                    {confirm &&
                        m(ConfirmDelete, {
                            what: $L.l4394,
                            name: r.name,
                            onclose: () => (confirm = false),
                            onconfirm: () => api("/roles", "DELETE", { roles: [r.id] }).then(() => go("/access/roles")),
                        })}
                </div>
            );
        },
    };
};

// =============================================================== page

export const AccessManagementPage: m.Component = {
    view: () => {
        // only the sections the person can open (the same checks the server makes), so nobody lands on 403s
        const can = (p: string, sc: string) => $U.auth.can(p, sc),
            people =
                can($A.permissions.usersList, $A.scopes.users) ||
                can($A.permissions.rolesList, $A.scopes.roles) ||
                can($A.permissions.governancePage, $A.scopes.governance),
            directory = can($A.permissions.usersList, $A.scopes.users) || can($A.permissions.rolesList, $A.scopes.roles),
            company = can($A.permissions.companyUpdate, $A.scopes.company);
        const all: Array<[string, string, string, boolean]> = [
            ["users", $L.l037, "vp:i-[hugeicons--user-multiple]", people],
            ["teams", $L.l4334, "vp:i-[hugeicons--user-group]", true],
            ["roles", $L.l036, "vp:i-[hugeicons--user-shield-01]", people],
            ["domains", $L.l5125, "vp:i-[hugeicons--building-03]", true],
            ["requests", $L.l4398, "vp:i-[hugeicons--key-01]", true],
            ["data", $L.l4306, "vp:i-[hugeicons--database-locked]", true],
            // who holds access to products and connections, for how long, and whether they use it (was Settings → Governance)
            [
                "risk",
                $L.l854,
                "vp:i-[hugeicons--security-lock]",
                can($A.permissions.governancePage, $A.scopes.governance),
            ],
            ["security", $L.l5460, "vp:i-[hugeicons--shield-key]", directory],
            // without directory access, Agents is the read-only list of agent voices
            ["agents", directory ? $L.l6800 : "Agent voices", directory ? "vp:i-[hugeicons--robot-01]" : "vp:i-[hugeicons--ai-voice]", true],
            ["integrations", $L.l5521, "vp:i-[hugeicons--plug-socket]", directory],
            // everyone: it lists only what the caller owns or has been granted (all of them for role administrators)
            ["secrets", "Secrets", "vp:i-[hugeicons--square-lock-password]", true],
            ["voicepreview", "Voice preview", "vp:i-[hugeicons--ai-voice]", true],
            ["support", $L.l5664, "vp:i-[hugeicons--customer-support]", company],
            ["audit", $L.l4400, "vp:i-[hugeicons--file-validation]", can($A.permissions.roleUpdate, $A.scopes.roles) || company],
        ];
        const nav = all.filter((x) => x[3]),
            asked = m.route.param("section") as string | undefined,
            section = asked || nav[0]?.[0] || "teams",
            id = m.route.param("id") as string | undefined,
            // everyone may open their own user page; other closed sections say so instead of loading forever
            allowed =
                section == "departments" ||
                nav.some((x) => x[0] == section) ||
                // an agent's owner may open its page without directory permissions; the server decides
                (section == "integrations" && !!id) ||
                (section == "users" && !!id && id == String($V.user.me?.id ?? ""));
        return m(
            PageWrapper,
            { className: "AccessManagementPage" },
            <section class="AccessManagement" data-scroll-content>
                <aside>
                    <h1>
                        <i class="vp:i-[hugeicons--shield-key]" /> {$L.l4395}
                    </h1>
                    <ul>
                        {nav.map(([k, l, icon]) => (
                            <li>
                                <a aria-current={section == k ? "page" : undefined} onclick={() => go(`/access/${k}`)}>
                                    <i class={icon} /> {l}
                                </a>
                            </li>
                        ))}
                    </ul>
                    <h6>{$L.l4396}</h6>
                    <ul data-soon>
                        {[$L.l4399].map((l) => (
                            <li>
                                <span>{l}</span>
                            </li>
                        ))}
                    </ul>
                </aside>
                <main>
                    {!allowed
                        ? m(PagePlaceholder, {
                              theme: "info",
                              icon: "vp:i-[hugeicons--lock]",
                              title: $L.l6010,
                              description: $L.l6011,
                          })
                        : section == "risk"
                        ? $U.auth.can($A.permissions.productPermissionsList, $A.scopes.products)
                            ? m(AccessRisk, { key: "risk" })
                            : m(PagePlaceholder, {
                                  theme: "info",
                                  icon: $A.icons.ui.shieldDT,
                                  title: $L.l854,
                                  description: $L.l021,
                              })
                        : section == "audit"
                          ? m(AuditLogSection, { key: "audit" })
                          : section == "support"
                            ? m(SupportAccessSection, { key: "support" })
                            : section == "voicepreview"
                              ? m(VoicePreviewSection, { key: "voicepreview" })
                            : (section == "agents" || section == "integrations") && id
                              ? m(AgentPage, { id, key: `a${id}` })
                            : section == "agents"
                              ? m(directory ? AgentsSection : AgentVoicesSection, { key: "agents" })
                              : section == "secrets"
                              ? m(SecretsSection, { key: `secrets-${id ?? ""}`, id })
                              : section == "integrations"
                              ? m(IntegrationsSection, { key: "integrations" })
                              : section == "security"
                                ? m(MfaSection, { key: "security" })
                                : section == "domains" || section == "departments"
                                  ? m(DepartmentsSection, { key: "domains" })
                                  : section == "requests"
                                    ? m(AccessRequestsSection, {
                                          key: "requests",
                                          newProduct: m.route.param("new") as string | undefined,
                                      })
                                    : section == "data"
                                      ? [
                                            // the company's default General access for new products (governance setting)
                                            m(AccessDefaultSetting, { key: "access-default" }),
                                            m(CertifiedSourcesSetting, { key: "certified-sources" }),
                                            m(DataAccessSection, { key: "data" }),
                                        ]
                                      : section == "users"
                                        ? id
                                            ? m(UserPage, { id, key: `u${id}` })
                                            : m(UsersSection, { key: "users" })
                                        : section == "teams"
                                          ? id
                                              ? m(TeamPage, { id, key: `t${id}` })
                                              : m(TeamsSection, { key: "teams" })
                                          : id
                                            ? m(RolePage, { id, key: `r${id}` })
                                            : m(RolesSection, { key: "roles" })}
                </main>
            </section>,
        );
    },
};
