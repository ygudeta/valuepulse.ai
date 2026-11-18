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
import { FloatingPopper } from "@elements/FloatingPopper";
import { QualityInboxItem } from "@modules/repositories/QualityInbox";

interface PageWrapper {
    scroll?: boolean;
    className?: string;
}

const isLinkActive = (routes: Array<keyof typeof $V.routes.list> = []) =>
    routes?.some((route) => $V.routes.list[route] == $V.routes.resolved.route);

export const PageWrapper: m.ClosureComponent<PageWrapper> = () => {
    $V.user.logged || $U.auth.login();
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
            const operationsOptions = $U.menuOptions([
                    [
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
                                    <span>
                                        <b>{$L.l014}</b>
                                        <small>{$L.l015}</small>
                                    </span>,
                                )}
                            </li>
                        ),
                        /** Threads (AI Chats) */
                        !$U.auth.can($A.permissions.threadsList, $A.scopes.threads) ? undefined : (
                            <li>
                                {m(
                                    m.route.Link,
                                    {
                                        href: $V.routes.list.threads,
                                        "data-menu-active": isLinkActive(["threads"]),
                                    },
                                    <i class={$A.icons.ui.chatDT} />,
                                    <span>
                                        <b>{$L.l018}</b>
                                        <small>{$L.l019}</small>
                                    </span>,
                                )}
                            </li>
                        ),
                        /** Efficiency */
                        !$U.auth.can($A.permissions.efficiencyPage, $A.scopes.efficiency) ? undefined : (
                            <li>
                                {m(
                                    m.route.Link,
                                    {
                                        href: $V.routes.list.efficiency,
                                        "data-menu-active": isLinkActive(["efficiency"]),
                                    },
                                    <i class={$A.icons.ui.chargeDT} />,
                                    <span>
                                        <b>{$L.l611}</b>
                                        <small>{$L.l612}</small>
                                    </span>,
                                )}
                            </li>
                        ),
                    ],
                ]),
                settingsOptions = $U.menuOptions([
                    /** Administration: access & audit, background runs (moved from Operations) */
                    [
                        /** Governance */
                        !$U.auth.can($A.permissions.governancePage, $A.scopes.governance) ? undefined : (
                            <li>
                                {m(
                                    m.route.Link,
                                    {
                                        href: $V.routes.list.governance,
                                        "data-menu-active": isLinkActive(["governance"]),
                                    },
                                    <i class={$A.icons.ui.shieldDT} />,
                                    $L.l020,
                                )}
                            </li>
                        ),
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
                        /** Roles */
                        !$U.auth.can($A.permissions.rolesList, $A.scopes.roles) ? undefined : (
                            <li>
                                {m(
                                    m.route.Link,
                                    {
                                        href: $V.routes.list.roles,
                                        "data-menu-active": isLinkActive(["roles"]),
                                    },
                                    <i class={$A.icons.ui.validation} />,
                                    $L.l036,
                                )}
                            </li>
                        ),
                        /** Users */
                        !$U.auth.can($A.permissions.usersList, $A.scopes.users) ? undefined : (
                            <li>
                                {m(
                                    m.route.Link,
                                    {
                                        href: $V.routes.list.users,
                                        "data-menu-active": isLinkActive(["users"]),
                                    },
                                    <i class={$A.icons.ui.users} />,
                                    $L.l037,
                                )}
                            </li>
                        ),
                    ],
                    [
                        /** Management */
                        !$V.user.me.isBO ? undefined : (
                            <li>
                                {m(
                                    m.route.Link,
                                    {
                                        href: $V.routes.list.boCompanies,
                                        "data-menu-active": isLinkActive(["boCompanies", "boAdmins"]),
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
                ]);
            /** "Wrapper after auth" */
            return (
                <div class={`PageWrapper ${className}`.trim()}>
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
                                {/** Home (Search/Assistant) */}
                                {m(FloatingPopper, {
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
                                                ]),
                                            },
                                            <i class="vp:i-[solar--folder-with-files-bold-duotone]" />,
                                            $L.l1947,
                                        ),
                                        content: $L.l1948,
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
                                {/** Operations */}
                                {!!operationsOptions.length &&
                                    m(FloatingPopper, {
                                        options: { trigger: "hover", placement: "bottom-start" },
                                        anchor: (
                                            <a
                                                class="vp:cursor-default"
                                                data-link-active={isLinkActive(["threads", "workflows", "efficiency"])}
                                            >
                                                <i class={$A.icons.ui.hammerDT} />
                                                {$L.l166}
                                                <i class={$A.icons.ui.chevronDown} />
                                            </a>
                                        ),
                                        content: (
                                            <ul class="vp:sh-menu" data-popover-mainmenu>
                                                {operationsOptions}
                                            </ul>
                                        ),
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
                                {/** Theme */}
                                {m(FloatingPopper, {
                                    options: { placement: "bottom-end", trigger: "hover" },
                                    anchor: (
                                        <button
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
                                                class={$A.icons.ui.settings}
                                                data-option-active={isLinkActive([
                                                    "governance",
                                                    "jobs",
                                                    "boCompanies",
                                                    "boAdmins",
                                                    "connections",
                                                    "company",
                                                    "aimodels",
                                                    "roles",
                                                    "users",
                                                ])}
                                            ></button>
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
                                        <button>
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
