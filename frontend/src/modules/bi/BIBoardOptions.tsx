import m from "mithril";
import { BIBoardShare } from "@modules/bi/BIBoardShare";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { $V } from "@core/values";
import { ListDelete } from "@elements/ListDelete";
import { FloatingPopper } from "@elements/FloatingPopper";
import { BIBoardUpsert } from "@modules/bi/BIBoardUpsert";
import { BIBoardRecords } from "@modules/bi/BIBoardRecords";
import { certState, openCertify } from "@modules/bi/BICertify";
import { WorkIq } from "@modules/workiq/workiq";
import { readSchedules } from "@core/schedule";
import { ScheduleStatus } from "@elements/ScheduleStatus";
import { captureThumbnail } from "@modules/bi/biThumbnail";

export interface BIBoardOptions {
    entity: VPTypeBI.BoardLight;
    anchor?: m.Children;
    compact?: boolean;
    propagate?: boolean;
    wrapper?: () => HTMLElement;
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
    refresh?: {
        before?: () => void;
        after?: () => void;
    };
    omit?: Array<"view" | "permissions" | "audit" | "refresh" | "image" | "print">;
    /** Every page as a PDF or PowerPoint (the board view does the capturing, page by page) */
    onExport?: (kind: "pdf" | "pptx" | "png") => void;
    /** Email subscriptions and KPI alerts (the board view opens them with the full board) */
    onDeliveries?: () => void;
}

export const BIBoardOptions: m.Component<BIBoardOptions> = {
    view: ({
        attrs: { entity, anchor, omit, compact, callbacks, propagate, refresh, wrapper, onExport, onDeliveries },
    }) => {
        const outputTitle = `dashboard_${entity.name}`,
            outputElement = wrapper?.(),
            record = [
                /** View */
                omit?.includes("view") ||
                !$U.auth.can($A.permissions.biBoardDetailsRead, $A.scopes.bi, entity) ? undefined : (
                    <li>
                        {m(
                            m.route.Link,
                            {
                                href: $V.routes.list.biboard,
                                params: { id: entity.id },
                            },
                            <>
                                <i class={$A.icons.ui.eyeOn} />
                                {$L.l055}
                            </>,
                        )}
                    </li>
                ),
                /** Permissions */
                omit?.includes("permissions") ||
                !$U.auth.can($A.permissions.biBoardPermissionsList, $A.scopes.bi, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() =>
                                $U.dialog.open(BIBoardRecords, {
                                    entity,
                                    callbacks,
                                    tab: "permissions",
                                })
                            }
                        >
                            <i class={$A.icons.ui.key} />
                            {$L.l092}
                        </button>
                    </li>
                ),
                /** Audit */
                omit?.includes("audit") ||
                !$U.auth.can($A.permissions.biBoardAuditRead, $A.scopes.bi, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() =>
                                $U.dialog.open(BIBoardRecords, {
                                    entity,
                                    callbacks,
                                    tab: "audit",
                                })
                            }
                        >
                            <i class={$A.icons.ui.audit} />
                            {$L.l043}
                        </button>
                    </li>
                ),
                /** Lineage: the data products / assets this dashboard is built on, traced in the lineage view */
                !$U.auth.can($A.permissions.biBoardDetailsRead, $A.scopes.bi, entity) ? undefined : (
                    <li>
                        <button
                            onclick={async () =>
                                WorkIq.openLineage(await WorkIq.api.dashboardSources(String(entity.id)).catch(() => []))
                            }
                        >
                            <i class={$A.icons.ui.lineage} />
                            {$L.l161}
                        </button>
                    </li>
                ),
            ],
            operations = [
                /** AI Chat */
                !$U.auth.can($A.permissions.biBoardAIChat, $A.scopes.bi, entity) ? undefined : (
                    <li>
                        <button data-ai-chat onclick={() => {}}>
                            <i class={$A.icons.ui.aiGenerate} />
                            <span>{$L.l467}</span>
                        </button>
                    </li>
                ),
                /** Refresh */
                omit?.includes("refresh") ? undefined : (
                    <li>
                        <button
                            onclick={() => {
                                refresh?.before?.();
                                $U.http
                                    .query({
                                        method: "GET",
                                        url: $V.api.endpoints.bi.refresh,
                                        params: { id: entity.id },
                                    })
                                    .then((response) => {
                                        $U.toast.open({
                                            type: "success",
                                            message: entity.name + " : " + $L.l556,
                                        });
                                        Object.assign(entity, response.data || response);
                                    })
                                    .finally(() => refresh?.after?.());
                                document.body.click();
                            }}
                        >
                            <i class={$A.icons.ui.reload} />
                            {$L.l554}
                        </button>
                    </li>
                ),
                /** Scheduled refresh: every schedule with its own Pause / Resume (the schedules themselves are kept) */
                !readSchedules(entity as VPTypeBI.BoardFull).length ||
                !$U.auth.can($A.permissions.biBoardUpdate, $A.scopes.bi, entity) ? undefined : (
                    <li data-menu-schedules>
                        <div>
                            <i class={$A.icons.ui.reload} />
                            {m(ScheduleStatus, {
                                item: entity as VPTypeBI.BoardFull,
                                save: (schedules) =>
                                    $U.http.query({
                                        method: "PUT",
                                        url: $V.api.endpoints.bi.schedules,
                                        params: { id: entity.id },
                                        body: { schedules },
                                        background: true,
                                    } as any),
                            })}
                        </div>
                    </li>
                ),
                /** Certification: request, certify, reject or withdraw, with notes and history */
                (() => {
                    // a draft is sent to a named reviewer; a request reads "Needs review" for that reviewer
                    const state = certState(entity),
                        mine =
                            String((entity as any).certRequest?.reviewerId ?? "") ==
                            String(($V.user.me as any)?.id ?? "");
                    return (
                        <li>
                            <button
                                onclick={() => {
                                    document.body.click();
                                    openCertify(entity, () => callbacks?.update?.());
                                }}
                            >
                                <i class="vp:i-[tabler--rosette-discount-check]" />
                                {state == "draft" ? $L.l1333 : state == "requested" && mine ? $L.l1344 : $L.l1335}
                            </button>
                        </li>
                    );
                })(),
            ],
            output = [
                /** Share */
                !$U.auth.can($A.permissions.biBoardShare, $A.scopes.bi, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() => {
                                document.body.click();
                                $U.dialog.open(BIBoardShare, { entity });
                            }}
                        >
                            <i class={$A.icons.ui.share} />
                            {$L.l281}
                        </button>
                    </li>
                ),
                /** Image (a screenshot of the grid) where the deck export isn't offered */
                omit?.includes("image") || onExport ? undefined : (
                    <li>
                        <button
                            onclick={() => {
                                $U.export.image(outputElement, outputTitle, 1);
                                document.body.click();
                            }}
                        >
                            <i class={$A.icons.ui.downloadImage} />
                            {$L.l504}
                        </button>
                    </li>
                ),
                /** Update thumbnail: recapture the preview picture shown on the dashboards list (nothing else changes) */
                !outputElement || !$U.auth.can($A.permissions.biBoardUpdate, $A.scopes.bi, entity) ? undefined : (
                    <li>
                        <button
                            data-update-thumbnail
                            onclick={async () => {
                                document.body.click();
                                try {
                                    await captureThumbnail(String(entity.id), outputElement);
                                    // stored, but the list keeps the sketch for a board on restricted data: say so
                                    $U.toast.open(
                                        (entity as any).pictureSafe === false
                                            ? { type: "info", message: $L.l6303 }
                                            : { type: "success", message: $L.l5991 },
                                    );
                                    callbacks?.update?.();
                                } catch (e: any) {
                                    $U.toast.open({ type: "error", message: e?.response?.message || $L.l104 });
                                }
                            }}
                        >
                            <i class="vp:i-[hugeicons--image-02]" />
                            {$L.l5990}
                        </button>
                    </li>
                ),
                /** Subscriptions and KPI alerts */
                !onDeliveries ? undefined : (
                    <li>
                        <button
                            data-deliveries
                            onclick={() => {
                                document.body.click();
                                onDeliveries();
                            }}
                        >
                            <i class="vp:i-[hugeicons--notification-03]" />
                            {$L.l5359}
                        </button>
                    </li>
                ),
                /** PDF and PowerPoint: every page of the board */
                ...(!onExport
                    ? []
                    : (["pptx", "pdf", "png"] as const).map((kind) => (
                          <li>
                              <button
                                  data-export={kind}
                                  onclick={() => {
                                      document.body.click();
                                      onExport(kind);
                                  }}
                              >
                                  <i
                                      class={
                                          kind == "pdf"
                                              ? "vp:i-[hugeicons--pdf-02]"
                                              : kind == "pptx"
                                                ? "vp:i-[hugeicons--ppt-02]"
                                                : $A.icons.ui.downloadImage
                                      }
                                  />
                                  {kind == "pdf" ? $L.l5355 : kind == "pptx" ? $L.l5356 : $L.l5433}
                              </button>
                          </li>
                      ))),
                /** Print */
                omit?.includes("print") ? undefined : (
                    <li>
                        <button
                            onclick={() => {
                                $U.export.print(outputElement, outputTitle);
                                document.body.click();
                            }}
                        >
                            <i class={$A.icons.ui.printer} />
                            {$L.l503}
                        </button>
                    </li>
                ),
            ],
            manage = [
                /** Edit */
                !$U.auth.can($A.permissions.biBoardUpdate, $A.scopes.bi, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-primary"
                            onclick={() => $U.dialog.open(BIBoardUpsert, { entity, callback: callbacks?.update })}
                        >
                            <i class={$A.icons.ui.edit} />
                            {$L.l044}
                        </button>
                    </li>
                ),
                /** Delete */
                !$U.auth.can($A.permissions.biBoardDelete, $A.scopes.bi, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-error"
                            onclick={() =>
                                $U.dialog.open(ListDelete, {
                                    callback: () => {
                                        callbacks?.delete?.();
                                        m.route.set($V.routes.list.bi);
                                    },
                                    title: $L.l277,
                                    field: "boards",
                                    from: "biboard",
                                    entities: [entity],
                                    path: $V.api.endpoints.bi.collection,
                                })
                            }
                        >
                            <i class={$A.icons.ui.delete} />
                            {$L.l045}
                        </button>
                    </li>
                ),
            ],
            options = $U.menuOptions([record, operations, output, manage]);
        return (
            !!options.length &&
            m(FloatingPopper, {
                options: { trigger: "hover", placement: "bottom-end", propagate },
                anchor: anchor || (
                    <button
                        disabled={!options.length}
                        onclick={(event: Event) => event.preventDefault()}
                        class="vp:join-item vp:btn vp:btn-square vp:cursor-default vp:text-base vp:btn-sm"
                    >
                        <i class={$A.icons.ui.dotsThree} />
                    </button>
                ),
                content: (
                    <ul class="vp:sh-menu vp:text-smx" data-menu-compact={compact}>
                        {options}
                    </ul>
                ),
            })
        );
    },
};
