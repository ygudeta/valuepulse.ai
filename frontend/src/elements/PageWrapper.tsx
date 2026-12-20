import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { AppLogo } from "@elements/AppLogo";
import { QuickSearch } from "@elements/QuickSearch";
import { ScrollThumb } from "@elements/ScrollThumb";
import { PageCommons } from "@elements/PageCommons";
import { EntityAvatar } from "@elements/EntityAvatar";
import { SystemInfo } from "@modules/system/SystemInfo";
import { UserAccount } from "@modules/users/UserAccount";
import { MfaSettings } from "@modules/users/MfaSettings";
import { mfaReminder } from "@modules/auth/MfaPage";
import { FloatingPopper } from "@elements/FloatingPopper";
import { QualityInboxItem } from "@modules/repositories/QualityInbox";
import { SupportVisitBanner } from "@modules/access/SupportAccessSection";
import { mcpPending } from "@modules/access/mcpPending";
import { helpHref, helpPageFor } from "@modules/help/helpDocs";
import { approvalsWaiting } from "@modules/approvals/ApprovalsPage";
import { NotificationBell } from "@modules/notifications/NotificationBell";

/** The Efficiency page is still an empty placeholder: keep it out of the settings menu until it has content */
const EFFICIENCY_READY = false;

interface PageWrapper {
    scroll?: boolean;
    className?: string;
}

const isLinkActive = (routes: Array<keyof typeof $V.routes.list> = []) =>
    routes?.some((route) => $V.routes.list[route] == $V.routes.resolved.route);

export const PageWrapper: m.ClosureComponent<PageWrapper> = () => {
    $V.user.logged || $U.auth.login();
    $V.user.logged && mcpPending.refresh();
    // grace-period reminder to set up two-step verification (once per browser session)
    mfaReminder();
    return {
        view: ({ attrs: { className = "", scroll = true }, children }) => {
            const me = $V.user.me;
            /** Loading before auth... */
            if (!$V.user.logged)
                return (
                    <div class="vp:grid vp:h-screen vp:place-items-center">
                        <div class="vp:grid vp:place-items-center vp:gap-4">
                            {m(AppLogo, { size: 5, className: "vp:animate-bounce" })}
                            <b class="vp:skeleton vp:skeleton-text vp:text-3xl">
                                <strong>{$L.l000[0]}</strong>
                                <span>{$L.l000[1]}</span>
                                <small>{$L.l000[2]}</small>
                            </b>
                        </div>
                    </div>
                );
            /** Operations (workflows, efficiency): a section of the settings menu (was a tab in the top bar) */
            const operationsItems = [
                    /** Workflows */
                    !$U.auth.can($A.permissions.workflowsList, $A.scopes.workflows) ? undefined : (
                        <li>
                            {m(
                                m.route.Link,
                                {
                                    href: $V.routes.list.workflows,
                                    "data-menu-active": isLinkActive(["workflows"]),
                                },
                                <i class={$A.icons.ui.checklistDT} />,
                                $L.l014,
                            )}
                        </li>
                    ),
                    /** Sandboxes: the computers agents work in */
                    !$U.auth.can("sandboxManage", "sandboxes") && !$U.auth.can("sandboxUse", "sandboxes") ? undefined : (
                        <li>
                            {m(
                                m.route.Link,
                                {
                                    href: $V.routes.list.sandboxes,
                                    "data-menu-active": isLinkActive(["sandboxes"]),
                                },
                                <i class={$A.icons.ui.serverDT} />,
                                "Sandboxes",
                            )}
                        </li>
                    ),
                    /** Threads moved to the PulseIQ page's left menu (with "All company threads" for admins) */
                    /** Efficiency: hidden until the page has content (it is an empty placeholder today); the route stays */
                    !EFFICIENCY_READY || !$U.auth.can($A.permissions.efficiencyPage, $A.scopes.efficiency) ? undefined : (
                        <li>
                            {m(
                                m.route.Link,
                                {
                                    href: $V.routes.list.efficiency,
                                    "data-menu-active": isLinkActive(["efficiency"]),
                                },
                                <i class={$A.icons.ui.chargeDT} />,
                                $L.l611,
                            )}
                        </li>
                    ),
                ].filter(Boolean),
                settingsOptions = $U.menuOptions([
                    /** Administration: access & audit, background runs (moved from Operations) */
                    [
                        /** Jobs */
                        !$U.auth.can($A.permissions.jobsList, $A.scopes.jobs) ? undefined : (
                            <li>
                                {m(
                                    m.route.Link,
                                    {
                                        href: $V.routes.list.jobs,
                                        "data-menu-active": isLinkActive(["jobs"]),
                                    },
                                    <i class={$A.icons.ui.watchDT} />,
                                    $L.l016,
                                )}
                            </li>
                        ),
                    ],
                    [
                        /** Connections */
                        !$U.auth.can($A.permissions.connectionsList, $A.scopes.connections) ? undefined : (
                            <li>
                                {m(
                                    m.route.Link,
                                    {
                                        href: $V.routes.list.connections,
                                        "data-menu-active": isLinkActive(["connections"]),
                                    },
                                    <i class={$A.icons.ui.cloudServer} />,
                                    $L.l033,
                                )}
                            </li>
                        ),
                        /** AI Models */
                        !$U.auth.can($A.permissions.aimodelsList, $A.scopes.aimodels) ? undefined : (
                            <li>
                                {m(
                                    m.route.Link,
                                    {
                                        href: $V.routes.list.aimodels,
                                        "data-menu-active": isLinkActive(["aimodels"]),
                                    },
                                    <i class={$A.icons.ui.brain} />,
                                    $L.l034,
                                )}
                            </li>
                        ),
                        /** AI usage (the same permission as AI Models) */
                        !$U.auth.can($A.permissions.aimodelsList, $A.scopes.aimodels) ? undefined : (
                            <li>
                                {m(
                                    m.route.Link,
                                    {
                                        href: $V.routes.list.aiusage,
                                        "data-menu-active": isLinkActive(["aiusage"]),
                                        "data-menu-ai-usage": "",
                                    },
                                    <i class={$A.icons.ui.brain} />,
                                    "AI usage",
                                )}
                            </li>
                        ),
                        /** System health (the same permission as AI Models) */
                        !$U.auth.can($A.permissions.aimodelsList, $A.scopes.aimodels) ? undefined : (
                            <li>
                                {m(
                                    m.route.Link,
                                    {
                                        href: $V.routes.list.systemhealth,
                                        "data-menu-active": isLinkActive(["systemhealth"]),
                                        "data-menu-system-health": "",
                                    },
                                    <i class={$A.icons.ui.cloudServer} />,
                                    "System health",
                                )}
                            </li>
                        ),
                    ],
                    [
                        /** Company */
                        !$U.auth.can($A.permissions.companyDetailsRead, $A.scopes.company) ? undefined : (
                            <li>
                                {m(
                                    m.route.Link,
                                    {
                                        href: $V.routes.list.company,
                                        "data-menu-active": isLinkActive(["company"]),
                                    },
                                    <i class={$A.icons.ui.building} />,
                                    $L.l035,
                                )}
                            </li>
                        ),
                        /** Access Management: users, teams, roles (one place, after MuleSoft's) */
                        !(
                            $U.auth.can($A.permissions.rolesList, $A.scopes.roles) ||
                            $U.auth.can($A.permissions.usersList, $A.scopes.users) ||
                            $U.auth.can($A.permissions.governancePage, $A.scopes.governance)
                        ) ? undefined : (
                            <li>
                                {m(
                                    m.route.Link,
                                    {
                                        href: $V.routes.list.access,
                                        "data-menu-active": isLinkActive(["access", "accesssection", "accessitem", "roles", "users"]),
                                    },
                                    <i class="vp:i-[hugeicons--shield-key]" />,
                                    $L.l4395,
                                )}
                            </li>
                        ),
                    ],
                    [
                        /** Approvals: sharing that outside AI clients asked for, waiting for you (count shown when there is any) */
                        <li>
                            {m(
                                m.route.Link,
                                {
                                    href: "/approvals/sharing",
                                    "data-menu-active": m.route.get() == "/approvals/sharing",
                                    "aria-label": mcpPending.count ? `Sharing approvals, ${mcpPending.count} waiting` : "Sharing approvals",
                                },
                                <i class="vp:i-[hugeicons--checkmark-circle-02]" />,
                                "Sharing approvals",
                                mcpPending.count > 0 && <span class="vp:badge vp:badge-warning vp:badge-sm">{mcpPending.count}</span>,
                            )}
                        </li>,
                    ],
                    [
                        /** Management */
                        !$V.user.me.isBO ? undefined : (
                            <li>
                                {m(
                                    m.route.Link,
                                    {
                                        href: $V.routes.list.boCompanies,
                                        "data-menu-active": isLinkActive(["boCompanies", "boAdmins", "boUsage", "boBilling"]),
                                    },
                                    <i class={$A.icons.ui.computerSettings} />,
                                    $L.l741,
                                )}
                            </li>
                        ),
                        /** About & Stats */
                        !$U.auth.can($A.permissions.systemStatsRead, $A.scopes.company) ? undefined : (
                            <li>
                                <button onclick={() => $U.dialog.open(SystemInfo)}>
                                    <i class={$A.icons.ui.infoDiamond} />
                                    {$L.l030}
                                </button>
                            </li>
                        ),
                    ],
                    /** Operations (workflows, efficiency), last: it was a tab in the top bar */
                    operationsItems.length ? [<li data-menu-title>{$L.l166}</li>, ...operationsItems] : [],
                ]);
            /** "Wrapper after auth" */
            return (
                <div class={`PageWrapper ${className}`.trim()}>
                    {/** Provider support visit: where you are and the way back */}
                    {m(SupportVisitBanner)}
                    {/** Main Wrapper*/}
                    <main>
                        <header>
                            {/** Brand */}
                            {m(
                                m.route.Link,
                                { href: $V.routes.list.home },
                                m(AppLogo, { size: 1.5 }),
                                <b>
                                    <strong>{$L.l000[0]}</strong>
                                    <span>{$L.l000[1]}</span>
                                    <small>{$L.l000[2]}</small>
                                </b>,
                            )}
                            {/** Main Menu */}
                            <nav>
                                {/** Home (PulseIQ): its own permission; answers from a product's data still need that product's AI chat */}
                                {$U.auth.can($A.permissions.pulseiqAccess, $A.scopes.pulseiq) &&
                                    m(FloatingPopper, {
                                    options: { mode: "tooltip" },
                                    anchor: m(
                                        m.route.Link,
                                        {
                                            href: $V.routes.list.home,
                                            "data-link-active": isLinkActive(["home"]),
                                        },
                                        <i class={$A.icons.ui.sparkleFill} />,
                                        $L.l467,
                                    ),
                                    content: $L.l468,
                                })}
                                {/** Work (the tracker) lives inside WorkIQ: WorkIQ side menu > Work (owner decision 2026-12-13) */}
                                {/** Work IQ (documents, spreadsheets, presentations, PDFs): roles with WorkIQ access */}
                                {$U.auth.can($A.permissions.workiqAccess, $A.scopes.workiq) &&
                                    m(FloatingPopper, {
                                        options: { mode: "tooltip" },
                                        anchor: m(
                                            m.route.Link,
                                            {
                                                href: $V.routes.list.workiq,
                                                "data-link-active": isLinkActive([
                                                    "workiq",
                                                    "workiqfile",
                                                    "wiki",
                                                    "wikipage",
                                                    "work",
                                                    "workiqmemory",
                                                    "workiqmemorynote",
                                                    "workiqcodemaps",
                                                    "workiqcodemap",
                                                    "workiqdrawing",
                                                ]),
                                            },
                                            <i class="vp:i-[solar--folder-with-files-bold-duotone]" />,
                                            $L.l1947,
                                        ),
                                        content: $L.l1948,
                                    })}
                                {/** CollabIQ (mail, calendar, chat, meetings): its own permission (Access Management › CollabIQ) */}
                                {$U.auth.can($A.permissions.collabAccess, $A.scopes.collabiq) &&
                                    m(FloatingPopper, {
                                        options: { mode: "tooltip" },
                                        anchor: m(
                                            m.route.Link,
                                            {
                                                href: $V.routes.list.collab,
                                                "data-link-active": isLinkActive(["collab", "collabapp"]),
                                            },
                                            <i class="vp:i-[solar--users-group-two-rounded-bold-duotone]" />,
                                            "CollabIQ",
                                        ),
                                        content: $L.l3230,
                                    })}
                                {/** Agentic BI */}
                                {$U.auth.can($A.permissions.biBoardsList, $A.scopes.bi) &&
                                    m(FloatingPopper, {
                                        options: { mode: "tooltip" },
                                        anchor: m(
                                            m.route.Link,
                                            {
                                                href: $V.routes.list.bi,
                                                "data-link-active": isLinkActive(["bi", "biboard"]),
                                            },
                                            <i class={$A.icons.ui.chartDT} />,
                                            $L.l008,
                                        ),
                                        content: $L.l009,
                                    })}
                                {/** Products */}
                                {$U.auth.can($A.permissions.productsList, $A.scopes.products) &&
                                    m(FloatingPopper, {
                                        options: { mode: "tooltip" },
                                        anchor: m(
                                            m.route.Link,
                                            {
                                                href: $V.routes.list.products,
                                                "data-link-active": isLinkActive(["products"]),
                                            },
                                            <i class={$A.icons.ui.widgetDT} />,
                                            $L.l006,
                                        ),
                                        content: $L.l013,
                                    })}
                                {/** Explorer */}
                                {$U.auth.can($A.permissions.explorerPage, $A.scopes.explorer) &&
                                    m(FloatingPopper, {
                                        options: { mode: "tooltip" },
                                        anchor: m(
                                            m.route.Link,
                                            {
                                                href: $V.routes.list.explorer,
                                                "data-link-active": isLinkActive(["explorer"]),
                                            },
                                            <i class={$A.icons.ui.databaseDT} />,
                                            $L.l010,
                                        ),
                                        content: $L.l011,
                                    })}
                                {/** DecisionIQ: scenarios run on a product's certified ontology, so it needs ontology access */}
                                {$U.auth.can($A.permissions.productOntologyRead, $A.scopes.products) &&
                                    m(FloatingPopper, {
                                        options: { mode: "tooltip" },
                                        anchor: m(
                                            m.route.Link,
                                            {
                                                href: $V.routes.list.decisioniq,
                                                "data-link-active": isLinkActive(["decisioniq", "decisioniqproduct"]),
                                            },
                                            <i class="vp:i-[hugeicons--chart-relationship]" />,
                                            $L.l3723,
                                        ),
                                        content: $L.l3812,
                                    })}
                            </nav>
                            {/** Search: wide in the middle (Ctrl/⌘ K opens it from anywhere) */}
                            <button type="button" data-search-wide onclick={() => $U.dialog.open(QuickSearch)}>
                                <i class={$A.icons.ui.searchBold} />
                                <span>{$L.l1192}</span>
                                <kbd>{/Mac|iPhone|iPad/.test(navigator.platform) ? "⌘ K" : "Ctrl K"}</kbd>
                            </button>
                            {/** User Options */}
                            <div>
                                {/** Approvals: what is waiting for this person */}
                                {m(
                                    m.route.Link,
                                    {
                                        href: $V.routes.list.approvals,
                                        class: "vp:btn vp:btn-ghost vp:btn-sm",
                                        "data-approvals-link": true,
                                    },
                                    // the name is the visible text ("Approvals 3") plus a hidden "waiting", so it starts with what is shown
                                    "Approvals",
                                    approvalsWaiting() > 0 && [
                                        " ",
                                        m("span", { class: "vp:badge vp:badge-sm vp:badge-primary", "data-approvals-count": true }, approvalsWaiting()),
                                        m("span", { class: "vp:sr-only" }, " waiting"),
                                    ],
                                )}
                                {/** Notifications: what needs this person, in one place */}
                                {m(NotificationBell)}
                                {/** Theme */}
                                {m(FloatingPopper, {
                                    options: { placement: "bottom-end", trigger: "hover" },
                                    anchor: (
                                        <button
                                            type="button"
                                            aria-label={$L.l024}
                                            title={$L.l024}
                                            class={
                                                $V.storage.theme_dark
                                                    ? `${$A.icons.ui.moon} vp:text-info`
                                                    : `${$A.icons.ui.sun} vp:text-warning`
                                            }
                                        ></button>
                                    ),
                                    content: (
                                        <ul class="vp:sh-menu vp:text-smx">
                                            <li data-menu-title>{$L.l024}</li>
                                            {/** Light */}
                                            <li>
                                                <button
                                                    onclick={() => $U.theme.set("light", true)}
                                                    data-menu-active={
                                                        !($V.storage.theme_system || $V.storage.theme_dark)
                                                    }
                                                >
                                                    <i class={`${$A.icons.ui.sun} vp:text-warning`} />
                                                    {$L.l453}
                                                </button>
                                            </li>
                                            {/** Dark */}
                                            <li>
                                                <button
                                                    onclick={() => $U.theme.set("dark", true)}
                                                    data-menu-active={!$V.storage.theme_system && $V.storage.theme_dark}
                                                >
                                                    <i class={`${$A.icons.ui.moon} vp:text-info`} />
                                                    {$L.l454}
                                                </button>
                                            </li>
                                            {/** System */}
                                            <li>
                                                <button
                                                    onclick={() => $U.theme.set(false, true)}
                                                    data-menu-active={$V.storage.theme_system}
                                                >
                                                    <i class={$A.icons.ui.computer} />
                                                    {$L.l032}
                                                </button>
                                            </li>
                                        </ul>
                                    ),
                                })}
                                {/** Settings */}
                                {!!settingsOptions.length &&
                                    m(FloatingPopper, {
                                        options: { placement: "bottom-end", trigger: "hover" },
                                        anchor: (
                                            <button
                                                type="button"
                                                aria-label={mcpPending.count ? `${$L.l022}, ${mcpPending.count} approvals waiting` : $L.l022}
                                                title={mcpPending.count ? `${$L.l022}: ${mcpPending.count} approvals waiting` : $L.l022}
                                                data-approvals-waiting={mcpPending.count || undefined}
                                                class={`${$A.icons.ui.settings} ${mcpPending.count ? "vp:relative" : ""}`.trim()}
                                                data-option-active={isLinkActive([
                                                    "workflows",
                                                    "efficiency",
                                                    "sandboxes",
                                                    "governance",
                                                    "jobs",
                                                    "boCompanies",
                                                    "boAdmins",
                                                    "boUsage",
                                                    "boBilling",
                                                    "connections",
                                                    "company",
                                                    "aimodels",
                                                    "aiusage",
                                                    "systemhealth",
                                                    "roles",
                                                    "users",
                                                ])}
                                            >
                                                {mcpPending.count > 0 && (
                                                    <span
                                                        aria-hidden="true"
                                                        class="vp:absolute vp:-right-1 vp:-top-1 vp:size-2.5 vp:rounded-full vp:bg-warning"
                                                    ></span>
                                                )}
                                            </button>
                                        ),
                                        content: (
                                            <ul class="vp:sh-menu vp:text-smx vp:font-medium">
                                                <li data-menu-title>{$L.l022}</li>
                                                {settingsOptions}
                                            </ul>
                                        ),
                                    })}
                                {/** Account profile */}
                                {m(FloatingPopper, {
                                    options: { placement: "bottom-end", trigger: "hover" },
                                    anchor: (
                                        <button type="button" aria-label={$L.l072} title={$L.l072}>
                                            {m(EntityAvatar, {
                                                symbol: $A.icons.ui.userDT,
                                                src: me.image,
                                                className: "vp:size-6.25!",
                                            })}
                                        </button>
                                    ),
                                    content: (
                                        <ul class="vp:sh-menu vp:text-smx vp:font-medium">
                                            <li data-menu-title class="vp:pb-0!">
                                                {$U.text.ellipsis(me.name, 20)}
                                            </li>
                                            <li data-menu-title class="vp:pt-1! vp:text-xsx!">
                                                {$U.text.ellipsis(me.department?.name, 16)}
                                            </li>
                                            {/** Inbox */}
                                            <li>{m(QualityInboxItem)}</li>
                                            {/** Profile */}
                                            <li>
                                                <button onclick={() => $U.dialog.open(UserAccount)}>
                                                    <i class={$A.icons.ui.userCircle} />
                                                    {$L.l025}
                                                </button>
                                            </li>
                                            {/** Sign-in security (two-step verification) */}
                                            <li>
                                                <button data-mfa-menu onclick={() => $U.dialog.open(MfaSettings)}>
                                                    <i class="vp:i-[hugeicons--shield-key]" />
                                                    {$L.l5460}
                                                </button>
                                            </li>
                                            {/** Help & docs: opens the guide page for where you are (PulseIQ → PulseIQ, …) */}
                                            <li>
                                                {m(
                                                    m.route.Link,
                                                    {
                                                        href: helpHref(helpPageFor(m.route.get() ?? "/")),
                                                        title: $L.l6560,
                                                        "data-help-menu": true,
                                                        "data-menu-active": isLinkActive(["help", "helppage"]),
                                                    },
                                                    <i class="vp:i-[solar--book-2-linear]" />,
                                                    $L.l6550,
                                                )}
                                            </li>
                                            {/** Logout */}
                                            <li class={$V.user.loggingOut ? "vp:menu-disabled" : undefined}>
                                                <button class="vp:text-error" onclick={$U.auth.logout}>
                                                    <i
                                                        class={
                                                            $V.user.loggingOut
                                                                ? $A.icons.ui.spinnerRing
                                                                : $A.icons.ui.logout
                                                        }
                                                    />
                                                    {$L.l026}
                                                </button>
                                            </li>
                                        </ul>
                                    ),
                                })}
                            </div>
                        </header>
                        {children}
                        {scroll && m(ScrollThumb, { top: 40, bottom: 3 })}
                    </main>
                    {/** Page commons (Modals, Poppers, Toasts) */}
                    {m(PageCommons)}
                </div>
            );
        },
    };
};
