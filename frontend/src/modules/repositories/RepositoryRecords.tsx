import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogTabs } from "@elements/DialogTabs";
import { EntityAudit } from "@elements/EnitityAudit";
import { DialogControls } from "@elements/DialogControls";
import { PermissionsList } from "@elements/PermissionsList";
import { RepositoryChanges } from "@modules/repositories/RepositoryChanges";
import { RepositoryMonitor } from "@modules/repositories/RepositoryMonitor";
import { RepositoryQuality } from "@modules/repositories/RepositoryQuality";
import { RepositoryPreview } from "@modules/repositories/RepositoryPreview";
import { RepositoryDetails } from "@modules/repositories/RepositoryDetails";
import { RepositoryProfile } from "@modules/repositories/RepositoryProfile";
import { RepositoryOptions } from "@modules/repositories/RepositoryOptions";
import { RepositorySemantics } from "@modules/repositories/RepositorySemantics";

interface RepositoryRecords extends VPTypeApp.DialogAttributes {
    entity: VPTypeRepositories.RepositoryCompound;
    tab?: "details" | "preview" | "semantics" | "quality" | "changes" | "monitor" | "permissions" | "audit";
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
}

export const RepositoryRecords: m.ClosureComponent<RepositoryRecords> = ({ attrs }) => {
    const { entity } = attrs,
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        status = attrs._status,
        sections = {
            details: {
                fallback: true,
                label: $L.l041,
                icon: $A.icons.ui.note,
                component: RepositoryDetails,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.repository.document,
                    params: { id: entity.id },
                }),
                allowed: $U.auth.can($A.permissions.repositoryDetailsRead, $A.scopes.repositories, entity),
                size: "big",
            },
            preview: {
                label: $L.l251,
                icon: $A.icons.ui.eye,
                component: RepositoryPreview,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.repository.query,
                    params: { id: entity.id },
                    options: {
                        method: "POST",
                        body: { input: `SELECT * from ${entity.path || ""};`, limit: 200 },
                    },
                }),
                allowed: $U.auth.can($A.permissions.repositoryPreviewRead, $A.scopes.repositories, entity),
                size: "mega",
            },
            semantics: {
                label: $L.l441,
                icon: $A.icons.ui.database,
                component: RepositorySemantics,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.repository.semantics,
                    params: { id: entity.id },
                }),
                allowed: $U.auth.can($A.permissions.repositorySemanticsRead, $A.scopes.repositories, entity),
                size: "mega",
            },
            quality: {
                label: $L.l307,
                icon: $A.icons.ui.award,
                component: RepositoryQuality,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.repository.quality,
                    params: { id: entity.id },
                }),
                allowed: $U.auth.can($A.permissions.repositoryQualityRead, $A.scopes.repositories, entity),
                size: "big",
            },
            changes: {
                label: "Changes",
                icon: $A.icons.ui.audit,
                component: RepositoryChanges,
                state: $U.http.document({
                    status,
                    path: "/schema-drift/table/:id",
                    params: { id: entity.id },
                }),
                allowed: $U.auth.can($A.permissions.repositoryDetailsRead, $A.scopes.repositories, entity),
                size: "big",
            },
            monitor: {
                label: "Monitor",
                icon: $A.icons.ui.eye,
                component: RepositoryMonitor,
                state: $U.http.document({
                    status,
                    path: "/monitors/table/:id",
                    params: { id: entity.id },
                }),
                allowed: $U.auth.can($A.permissions.repositoryQualityRead, $A.scopes.repositories, entity),
                size: "big",
            },
            permissions: {
                label: $L.l092,
                icon: $A.icons.ui.key,
                component: PermissionsList,
                state: $U.http.collection({
                    status,
                    path: $V.api.endpoints.repository.permissions,
                    params: { id: entity.id },
                }),
                extras: {
                    from: "repository",
                    scope: $A.scopes.repositories,
                    create: $A.permissions.repositoryPermissionCreate,
                    update: $A.permissions.repositoryPermissionUpdate,
                    delete: $A.permissions.repositoryPermissionDelete,
                },
                allowed: $U.auth.can($A.permissions.repositoryPermissionsList, $A.scopes.repositories, entity),
            },
            audit: {
                label: $L.l043,
                icon: $A.icons.ui.audit,
                component: EntityAudit,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.repository.audit,
                    params: { id: entity.id },
                }),
                extras: { from: "repository" },
                allowed: $U.auth.can($A.permissions.repositoryAuditRead, $A.scopes.repositories, entity),
            },
        } as DialogTabs["sections"],
        current = {
            state: null,
            component: null,
            extras: null,
        },
        callbacks = {
            update: () => {
                sections.details.state.get(); //Update self
                attrs.callbacks?.update?.(); //Update incoming
            },
            delete: () => {
                $U.dialog.close(attrs); //Close dialog
                attrs.callbacks?.delete?.(); //Delete incoming
            },
        };
    /** Set dialog parameters. */
    dialog._screen.controls = true;
    dialog._screen.mode = "drawer";

    return {
        view: () => {
            const { component, state, extras } = current;
            return (
                <article class={`vp:overflow-auto ${dialog._detailing ? "vp:skeleton vp:rounded-none" : ""}`.trim()}>
                    <header class="vp:px-0!">
                        {m(RepositoryProfile, {
                            entity,
                            profile: {
                                bold: true,
                                link: false,
                                tooltip: "left",
                                alternate: true,
                                className: "vp:text-sm vp:mr-auto vp:ml-5",
                            },
                        })}
                        {m(RepositoryOptions, {
                            entity,
                            omit: Object.keys(sections) as RepositoryOptions["omit"],
                            callbacks,
                        })}
                        {m(DialogControls, {
                            dialog: attrs,
                            join: true,
                            className: "vp:mr-5",
                        })}
                        {m(DialogTabs, { sections, dialog, current })}
                    </header>
                    <section
                        class={`vp:flex vp:flex-col ${attrs.tab == "semantics" || attrs.tab == "preview" ? "vp:-mt-4" : ""}`.trim()}
                    >
                        {component && state && m(component, { state, entity, extras, dialog })}
                    </section>
                </article>
            );
        },
    };
};
