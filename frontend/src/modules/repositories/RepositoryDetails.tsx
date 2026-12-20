import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { $V } from "@core/values";
import { NoData } from "@elements/NoData";
import { CopyText } from "@elements/CopyText";
import { SkeletonTable } from "@elements/SkeletonTable";
import { FloatingPopper } from "@elements/FloatingPopper";
import { DefinitionRules } from "@modules/repositories/DefinitionRules";
import { DefinitionUpdate } from "@modules/repositories/DefinitionUpdate";
import { ColumnValues } from "@modules/repositories/ColumnValues";
import { ClassificationChips, needsReview } from "@modules/repositories/ClassificationChips";
import { FormTextarea } from "@elements/FormTextarea";
import { SourceDetailsPanel } from "@modules/repositories/SourceDetailsPanel";
import { ProjectImportPanel } from "@modules/repositories/ProjectImportPanel";

interface RepositoryDetails {
    entity: VPTypeRepositories.RepositoryCompound;
    state: VPTypeApp.ArchetypeState<VPTypeRepositories.RepositoryCompound>;
    dialog: VPTypeApp.DialogAttributes;
}

const isGeneratedDraftless = (generated: unknown) => !generated;

export const RepositoryDetails: m.ClosureComponent<RepositoryDetails> = ({ attrs }) => {
    let generated = null as null | VPTypeRepositories.RepositoryCompound,
        reviewOnly = false,
        confirming = false;
    const { state, entity } = attrs,
        dialog = attrs.dialog as Required<VPTypeApp.DialogAttributes>,
        status = {
            save: { busy: false },
            generate: { busy: false },
        },
        classificationsState = $U.http.collection<VPTypeEnums.Classification>({
            path: $V.api.endpoints.enums.classifications,
        }),
        /** With a definition: saves that column only (the others are not touched). Without: saves the whole table (after Generate). */
        update = (only?: VPTypeRepositories.RepositoryDefinitionFull) => {
            const repository = generated || state.data;
            dialog._detailing = true;
            $U.http
                .query({
                    url: $V.api.endpoints.repository.document,
                    method: "PUT",
                    status: [status.save, dialog._status],
                    params: { id: entity.id },
                    body: {
                        note: only ? undefined : repository?.note,
                        definitions: (only ? [only] : repository?.definitions)?.map(({ id, note, tags, rules, classification, values, facts }) => ({
                            id,
                            note,
                            tags,
                            // only value meanings a person edited or confirmed (they become certified)
                            values: only
                                ? values?.filter((v: any) => v._certify).map(({ value, meaning }: any) => ({ value, meaning }))
                                : undefined,
                            // label and rule only when a person edited or confirmed them (they become certified)
                            facts: only && (only as any)._certifyFacts && facts ? { label: facts.label, rule: facts.rule } : undefined,
                            rules: rules?.map(({ id, conditions }) => ({
                                id,
                                conditions: conditions?.map(({ id, value }) => ({ id, value })),
                            })),
                            classification: {
                                semantic: classification?.semantic?.key,
                                attribute: classification?.attribute?.key,
                                sensitivity: classification?.sensitivity,
                                unit: classification?.unit ?? undefined,
                            },
                        })),
                    },
                })
                .then(() => {
                    state.get();
                    generated = null;
                    $U.toast.open({
                        type: "success",
                        message: repository?.name + " : " + $L.l106,
                    });
                })
                .finally(() => {
                    dialog._detailing = false;
                    document.body.click();
                });
        },
        generate = () => {
            dialog._detailing = true;
            $U.http
                .query({
                    url: $V.api.endpoints.repository.generate,
                    method: "POST",
                    status: [status.generate, dialog._status],
                    params: { id: entity.id },
                })
                .then((response) => (generated = (response.data || response) as VPTypeRepositories.RepositoryCompound))
                .finally(() => (dialog._detailing = false));
        };
    /** A person confirms these columns' classifications as they are (they then stay on re-sync). */
    const confirm = (ids: Array<string | number>) => {
        if (!ids.length || confirming) return;
        confirming = true;
        $U.http
            .query({
                method: "POST",
                url: $V.api.endpoints.repository.classificationsConfirm,
                params: { id: entity.id },
                body: { columnIds: ids.map(String) },
            } as any)
            .then((r: any) => {
                const repo = r?.repository ?? r?.data?.repository;
                repo && (state.data = repo);
                $U.toast.open({ type: "success", message: $L.l1477.replace("%n%", String(r?.confirmed ?? ids.length)) });
                state.data?.definitions?.some((d) => needsReview(d)) || (reviewOnly = false);
            })
            .finally(() => ((confirming = false), m.redraw()));
    };
    state.touched || state.get();
    classificationsState.get({});
    return {
        view: () => {
            const repository = generated || state.data;
            if (!state.touched)
                return (
                    <div class="vp:sh-record-grid">
                        {m(SkeletonTable, { repeat: 3, border: true })}
                        {m(SkeletonTable, { repeat: 10, border: true })}
                    </div>
                );
            if (!repository) return m(NoData, { state });
            const { type, note, path, definitions: allDefinitions } = repository,
                toReview = isGeneratedDraftless(generated) ? (allDefinitions ?? []).filter((d) => needsReview(d)) : [],
                definitions = reviewOnly && toReview.length ? toReview : allDefinitions,
                { icons, items } = $A.computed.repository(type),
                isGenerated = !!generated,
                isSaving = status.save.busy,
                isGenerating = status.generate.busy,
                canDetailsUpdate = $U.auth.can($A.permissions.repositoryDetailsUpdate, $A.scopes.repositories, entity);
            return (
                <fieldset class="RepositoryDetails" disabled={isGenerating || isSaving}>
                    <div class="vp:sh-record-grid">
                        <div class="vp:flex vp:justify-between vp:gap-4">
                            <p class={isGenerated ? "vp:sh-text-gradient-linear" : undefined}>{note}</p>
                            {/** Generate & Save/Cancel */}
                            <div class="vp:flex vp:shrink-0 vp:gap-2">
                                {/** Edit note (Description) */}
                                {canDetailsUpdate &&
                                    m(FloatingPopper, {
                                        anchor: (
                                            <button class="vp:btn vp:btn-square vp:btn-sm">
                                                <i class={$A.icons.ui.edit} />
                                            </button>
                                        ),
                                        items: [
                                            {
                                                id: "tooltip",
                                                mode: "tooltip",
                                                content: $L.l044,
                                            },
                                            {
                                                id: "dropdown",
                                                arrow: true,
                                                content: (
                                                    <fieldset
                                                        class="vp:grid vp:w-84 vp:gap-4 vp:p-4"
                                                        disabled={isSaving}
                                                    >
                                                        {/** Note (Description) */}
                                                        {m(FormTextarea, {
                                                            target: repository,
                                                            field: "note",
                                                            rows: 5,
                                                        })}
                                                        {/** Save */}
                                                        {isGenerated || (
                                                            <button
                                                                class="vp:btn vp:btn-sm vp:btn-primary"
                                                                onclick={() => update()}
                                                            >
                                                                <i
                                                                    class={
                                                                        isSaving
                                                                            ? $A.icons.ui.spinnerRing
                                                                            : $A.icons.ui.save
                                                                    }
                                                                />
                                                                {$L.l047}
                                                            </button>
                                                        )}
                                                    </fieldset>
                                                ),
                                            },
                                        ],
                                    })}
                                {isGenerated ? (
                                    <div class="vp:join">
                                        {/** Cancel */}
                                        {m(FloatingPopper, {
                                            options: { mode: "tooltip" },
                                            anchor: (
                                                <button
                                                    class="vp:btn vp:join-item vp:btn-square vp:btn-sm"
                                                    onclick={() => (generated = null)}
                                                >
                                                    <i class={$A.icons.ui.cancelX} />
                                                </button>
                                            ),
                                            content: $L.l080,
                                        })}
                                        {/** Save */}
                                        <button
                                            class="vp:btn vp:join-item vp:border-primary/13 vp:btn-soft vp:btn-sm vp:btn-primary"
                                            onclick={() => update()}
                                        >
                                            <i class={`${isSaving ? $A.icons.ui.spinnerRing : $A.icons.ui.save} `} />
                                            {$L.l407}
                                        </button>
                                    </div>
                                ) : (
                                    /** Generate */
                                    $U.auth.can(
                                        $A.permissions.repositoryDetailsGenerate,
                                        $A.scopes.repositories,
                                        entity,
                                    ) && (
                                        <button class="vp:btn vp:border-tertiary/13 vp:btn-sm" onclick={generate}>
                                            <i
                                                class={isGenerating ? $A.icons.ui.spinnerRing : $A.icons.ui.aiGenerate}
                                            />
                                            <span class="vp:sh-text-gradient-linear">{$L.l318}</span>
                                        </button>
                                    )
                                )}
                            </div>
                        </div>
                    </div>
                    {m(SourceDetailsPanel, { tableId: entity.id, onAccepted: () => state.get() })}
                    {m(ProjectImportPanel, { tableId: entity.id })}
                    <div data-repository-defintions>
                        <table class="vp:table">
                            {/** Path */}
                            <thead>
                                <tr>
                                    <th colspan="5">
                                        <div class="vp:breadcrumbs vp:flex vp:justify-between vp:overflow-hidden vp:p-0 vp:font-mono">
                                            <ul class="vp:py-1 vp:text-sm vp:text-info">
                                                {path?.split(".").map((segment) => (
                                                    <li>{segment.replaceAll("`", "")}</li>
                                                ))}
                                            </ul>
                                            {m(CopyText, { value: path })}
                                        </div>
                                    </th>
                                </tr>
                            </thead>
                            {/** Review: what the AI is unsure of, what is sensitive and unconfirmed, what the data contradicts */}
                            {canDetailsUpdate && toReview.length > 0 && (
                                <thead>
                                    <tr>
                                        <th colspan="5">
                                            <div data-class-review>
                                                <i class="vp:i-[tabler--eye-check]" />
                                                <span>
                                                    <b>{$L.l1478.replace("%n%", String(toReview.length))}</b>
                                                    <small>{$L.l1479}</small>
                                                </span>
                                                <button
                                                    type="button"
                                                    class="vp:btn vp:btn-xs vp:btn-ghost"
                                                    aria-pressed={reviewOnly ? "true" : "false"}
                                                    onclick={() => (reviewOnly = !reviewOnly)}
                                                >
                                                    {reviewOnly ? $L.l1480 : $L.l1481}
                                                </button>
                                                <button
                                                    type="button"
                                                    class="vp:btn vp:btn-xs vp:btn-primary"
                                                    disabled={confirming}
                                                    onclick={() => confirm(toReview.map((d) => d.id))}
                                                >
                                                    <i class="vp:i-[tabler--checks]" />
                                                    {$L.l1482.replace("%n%", String(toReview.length))}
                                                </button>
                                            </div>
                                        </th>
                                    </tr>
                                </thead>
                            )}
                            {/** Header */}
                            <thead>
                                <tr>
                                    <th>
                                        {items}
                                        <b
                                            class="vp:ml-2 vp:sh-status-badge"
                                            style="--color: var(--color-base-content);"
                                        >
                                            {definitions?.length || 0}
                                        </b>
                                    </th>
                                    <th>{$L.l320}</th>
                                    <th>{$L.l342}</th>
                                    <th>{$L.l322}</th>
                                    <th>
                                        {$L.l332} & {$L.l648}
                                    </th>
                                </tr>
                            </thead>
                            {/** List */}
                            <tbody>
                                {definitions?.map((definition) => {
                                    const isGeneratedDraft = isGenerated && !definition._acceptDiscard;
                                    return (
                                        <tr data-generated-definition={isGeneratedDraft}>
                                            {/** Name & Type */}
                                            <th>
                                                {m(FloatingPopper, {
                                                    options: { mode: "tooltip" },
                                                    anchor: (
                                                        <span>
                                                            <i
                                                                class={
                                                                    (icons as any)[definition.type] ||
                                                                    $A.icons.ui.pulseDT
                                                                }
                                                            />
                                                            {definition.name}
                                                        </span>
                                                    ),
                                                    content: definition.type,
                                                })}
                                            </th>
                                            {/** Note (description) */}
                                            <td>
                                                {definition.note}
                                                {definition.facts?.rule && (
                                                    <p data-column-rule>
                                                        <b>{$L.l1943}:</b> {definition.facts.rule}{" "}
                                                        {definition.facts.by === "person" ? (
                                                            <i class="vp:i-[tabler--rosette-discount-check] vp:text-success" title={$L.l1936} />
                                                        ) : (
                                                            <em>{$L.l1946}</em>
                                                        )}
                                                    </p>
                                                )}
                                                {!isGenerated &&
                                                    m(ColumnValues, { definition })}
                                            </td>
                                            {/** Classification */}
                                            <td>
                                                <div data-class-cell>
                                                    {m(ClassificationChips, { classification: definition.classification })}
                                                    {canDetailsUpdate && !isGenerated && needsReview(definition) && (
                                                        <button
                                                            type="button"
                                                            data-class-confirm
                                                            title={$L.l1483}
                                                            disabled={confirming}
                                                            onclick={() => confirm([definition.id])}
                                                        >
                                                            <i class="vp:i-[tabler--check]" />
                                                        </button>
                                                    )}
                                                </div>
                                            </td>
                                            {/** Tags */}
                                            <td>
                                                <ul>
                                                    {definition.tags?.map((tag) => (
                                                        <li>{tag}</li>
                                                    ))}
                                                </ul>
                                            </td>
                                            {/* Rules, Update, Accept/Discad */}
                                            <td>
                                                <div class="vp:flex vp:justify-end vp:gap-2">
                                                    {/* Rules & Update */}
                                                    <div class="vp:join">
                                                        {/** Rules */}
                                                        {m(DefinitionRules, {
                                                            repository,
                                                            definition,
                                                            update,
                                                            isSaving,
                                                            isGenerated,
                                                            placement: "left-start",
                                                            canUpsert: canDetailsUpdate,
                                                        })}
                                                        {/** Update */}
                                                        {canDetailsUpdate &&
                                                            m(DefinitionUpdate, {
                                                                definition,
                                                                update,
                                                                isSaving,
                                                                isGenerated,
                                                                classifications: classificationsState.data,
                                                            })}
                                                    </div>
                                                    {/** Accept/Discad */}
                                                    {isGeneratedDraft &&
                                                        m(FloatingPopper, {
                                                            options: { trigger: "hover", arrow: true },
                                                            anchor: (
                                                                <button class="vp:btn vp:btn-square vp:btn-sm">
                                                                    <i class={$A.icons.ui.aiGenerate} />
                                                                </button>
                                                            ),
                                                            content: (close) => (
                                                                <ul class="vp:sh-menu">
                                                                    {/** Accept */}
                                                                    <li>
                                                                        <button
                                                                            class="vp:text-primary"
                                                                            onclick={() => {
                                                                                definition._acceptDiscard = true;
                                                                                close();
                                                                            }}
                                                                        >
                                                                            <i class={$A.icons.ui.tick} />
                                                                            {$L.l405}
                                                                        </button>
                                                                    </li>
                                                                    {/** Discard */}
                                                                    <li>
                                                                        <button
                                                                            onclick={() => {
                                                                                Object.assign(
                                                                                    definition,
                                                                                    state.data?.definitions?.find(
                                                                                        ({ id }) => id == definition.id,
                                                                                    ),
                                                                                );
                                                                                definition._acceptDiscard = true;
                                                                                close();
                                                                            }}
                                                                        >
                                                                            <i class={$A.icons.ui.cancelX} />
                                                                            {$L.l406}
                                                                        </button>
                                                                    </li>
                                                                </ul>
                                                            ),
                                                        })}
                                                </div>
                                            </td>
                                        </tr>
                                    );
                                })}
                            </tbody>
                        </table>
                    </div>
                </fieldset>
            );
        },
    };
};
