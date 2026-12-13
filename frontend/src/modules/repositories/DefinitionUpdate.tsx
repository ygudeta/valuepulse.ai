import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { FormTextarea } from "@elements/FormTextarea";
import { FloatingPopper } from "@elements/FloatingPopper";
import { KIND_LABEL, SENSITIVITY_LABEL } from "@modules/repositories/ClassificationChips";

interface DefinitionUpdate {
    definition: VPTypeRepositories.RepositoryDefinitionFull;
    /** Saves this column only (called with the definition being edited). */
    update: (definition?: VPTypeRepositories.RepositoryDefinitionFull) => void;
    isSaving?: boolean;
    isGenerated?: boolean;
    classifications?: Array<VPTypeEnums.Classification>;
}

export const DefinitionUpdate: m.ClosureComponent<DefinitionUpdate> = () => {
    let tag = "";
    return {
        view: ({ attrs: { definition, update, isSaving, isGenerated, classifications } }) =>
            m(FloatingPopper, {
                anchor: (
                    <button class="vp:btn vp:join-item vp:btn-square vp:text-xs vp:btn-sm">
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
                            <fieldset data-definition-update disabled={isSaving}>
                                {/** Name & Type*/}
                                <div class="FormControl">
                                    <span>{$L.l649}</span>
                                    <button class="vp:btn vp:btn-disabled vp:justify-start vp:btn-sm">
                                        {definition.name} ({definition.type})
                                    </button>
                                </div>
                                {/** Note */}
                                {m(FormTextarea, {
                                    title: $L.l069,
                                    target: definition,
                                    field: "note",
                                    className: "vp:[&_textarea]:textarea-sm",
                                })}
                                {/** Classification */}
                                <div class="FormControl">
                                    <span>{$L.l342}</span>
                                    <div class="vp:join vp:overflow-hidden">
                                        {m(FloatingPopper, {
                                            options: { placement: "right", arrow: true, trigger: "click" },
                                            anchor: (
                                                <div class="vp:grow vp:overflow-hidden">
                                                    <button class="vp:btn vp:join-item vp:w-full vp:justify-start vp:font-normal vp:btn-sm">
                                                        <span class="vp:truncate">
                                                            {definition.classification?.attribute.label || (
                                                                <em class="vp:opacity-60">{$L.l082}</em>
                                                            )}
                                                        </span>
                                                    </button>
                                                </div>
                                            ),
                                            content: (close) =>
                                                m(ClassificationPicker, {
                                                    classifications,
                                                    current: definition.classification?.attribute?.key,
                                                    pick: (semantic: { key: string; label: string }, attribute: { key: string; label: string }) => {
                                                        definition.classification = { semantic, attribute };
                                                        close();
                                                    },
                                                }),
                                        })}
                                        {m(FloatingPopper, {
                                            options: { mode: "tooltip" },
                                            anchor: (
                                                <button
                                                    class="vp:btn vp:join-item vp:btn-square vp:btn-sm"
                                                    onclick={() => (definition.classification = undefined)}
                                                >
                                                    <i class={$A.icons.ui.delete} />
                                                </button>
                                            ),
                                            content: $L.l079,
                                        })}
                                    </div>
                                </div>
                                {/** Sensitivity & unit (a class sets the least sensitivity; it can only be raised) */}
                                {definition.classification?.attribute?.key && (
                                    <div data-class-extra>
                                        <label class="FormControl">
                                            <span>{$L.l1475}</span>
                                            <select
                                                class="vp:select vp:select-sm"
                                                onchange={(e: Event) =>
                                                    definition.classification &&
                                                    (definition.classification.sensitivity = (e.target as HTMLSelectElement).value)
                                                }
                                            >
                                                {Object.entries(SENSITIVITY_LABEL).map(([k, label]) => (
                                                    <option value={k} selected={(definition.classification?.sensitivity ?? "internal") == k}>
                                                        {label}
                                                    </option>
                                                ))}
                                            </select>
                                        </label>
                                        {definition.classification.kind == "measure" && (
                                            <label class="FormControl">
                                                <span>{$L.l1476}</span>
                                                <input
                                                    class="vp:input vp:input-sm"
                                                    placeholder="years, nm, seats, USD"
                                                    value={definition.classification.unit ?? ""}
                                                    oninput={(e: Event) =>
                                                        definition.classification &&
                                                        (definition.classification.unit = (e.target as HTMLInputElement).value)
                                                    }
                                                />
                                            </label>
                                        )}
                                        <small>
                                            {KIND_LABEL[definition.classification.kind ?? ""] ?? ""}
                                            {definition.classification.evidence && ` · ${definition.classification.evidence}`}
                                        </small>
                                    </div>
                                )}
                                {/** Personal data: a person's statement, apart from the class and sensitivity */}
                                <label class="vp:flex vp:items-center vp:gap-2 vp:text-sm">
                                    <input
                                        type="checkbox"
                                        class="vp:checkbox vp:checkbox-sm"
                                        checked={definition.personalData === true}
                                        onchange={(e: Event) => (definition.personalData = (e.target as HTMLInputElement).checked)}
                                    />
                                    <span>Personal data</span>
                                </label>
                                {/** Who set it: a person's choice is kept, the AI only suggests */}
                                {(() => {
                                    const st = (definition as any).stewardship,
                                        suggested = st?.suggestedClassification;
                                    return [
                                        st?.classificationBy && (
                                            <small data-classified-by={st.classificationBy}>
                                                <i class={st.classificationBy == "person" ? "vp:i-[tabler--user-check]" : "vp:i-[tabler--sparkles]"} />
                                                {st.classificationBy == "person"
                                                    ? $L.l1455.replace("%by%", st.classificationByName || $L.l1457)
                                                    : $L.l1456}
                                                {st.classificationAt && ` · ${$U.date.humanized(st.classificationAt)}`}
                                            </small>
                                        ),
                                        suggested?.attributeKey &&
                                            suggested.attributeKey != definition.classification?.attribute?.key && (
                                                <p data-classification-suggestion>
                                                    <i class="vp:i-[tabler--bulb]" />
                                                    <span>
                                                        {$L.l1458} <b>{suggested.attributeLabel}</b>
                                                    </span>
                                                    <button
                                                        type="button"
                                                        class="vp:btn vp:btn-xs vp:btn-ghost"
                                                        onclick={() =>
                                                            (definition.classification = {
                                                                semantic: { key: suggested.categoryKey, label: suggested.categoryLabel },
                                                                attribute: { key: suggested.attributeKey, label: suggested.attributeLabel },
                                                            } as any)
                                                        }
                                                    >
                                                        {$L.l1459}
                                                    </button>
                                                </p>
                                            ),
                                    ];
                                })()}
                                {/** Label and rule of use (structured description): edit or confirm */}
                                {definition.facts ? (
                                    <div class="FormControl" data-column-facts>
                                        <span>
                                            {$L.l1942} · {$L.l1943}{" "}
                                            {definition.facts.by === "person" && !(definition as any)._certifyFacts ? (
                                                <i class="vp:i-[tabler--rosette-discount-check] vp:text-success" title={$L.l1936} />
                                            ) : (
                                                <button
                                                    type="button"
                                                    class="vp:btn vp:btn-ghost vp:btn-xs vp:ml-auto"
                                                    onclick={() => ((definition as any)._certifyFacts = !(definition as any)._certifyFacts)}
                                                >
                                                    <i class={(definition as any)._certifyFacts ? "vp:i-[tabler--circle-check-filled]" : "vp:i-[tabler--circle-check]"} />{" "}
                                                    {$L.l1945}
                                                </button>
                                            )}
                                        </span>
                                        <input
                                            type="text"
                                            class="vp:input vp:input-sm vp:w-full"
                                            placeholder={$L.l1942}
                                            value={definition.facts.label ?? ""}
                                            oninput={(e: Event) => {
                                                definition.facts!.label = (e.target as HTMLInputElement).value;
                                                (definition as any)._certifyFacts = true;
                                            }}
                                        />
                                        <textarea
                                            class="vp:textarea vp:textarea-sm vp:w-full vp:mt-1"
                                            rows={2}
                                            placeholder={$L.l1944}
                                            value={definition.facts.rule ?? ""}
                                            oninput={(e: Event) => {
                                                definition.facts!.rule = (e.target as HTMLTextAreaElement).value;
                                                (definition as any)._certifyFacts = true;
                                            }}
                                        />
                                    </div>
                                ) : null}
                                {/** Value meanings (categorical columns): edit or confirm; only touched values are saved and certified */}
                                {definition.values?.length ? (
                                    <div class="FormControl" data-value-meanings>
                                        <span>
                                            {$L.l1938}{" "}
                                            <span class="vp:opacity-60">
                                                (<b>{definition.values.length}</b>)
                                            </span>
                                            {!isGenerated && (
                                                <button
                                                    type="button"
                                                    class="vp:btn vp:btn-ghost vp:btn-xs vp:ml-auto"
                                                    onclick={() => definition.values?.forEach((v: any) => (v._certify = true))}
                                                >
                                                    <i class="vp:i-[tabler--checks]" /> {$L.l1939}
                                                </button>
                                            )}
                                        </span>
                                        <ul>
                                            {definition.values.map((v: any) => (
                                                <li data-certified={v.meaningBy === "person" || !!v._certify}>
                                                    <code>{v.value === "" ? "' '" : v.value}</code>
                                                    <small>{Number(v.count).toLocaleString()}</small>
                                                    <input
                                                        type="text"
                                                        class="vp:input vp:input-sm"
                                                        placeholder={$L.l1932}
                                                        value={v.meaning ?? ""}
                                                        oninput={(e: Event) => {
                                                            v.meaning = (e.target as HTMLInputElement).value;
                                                            v._certify = true;
                                                        }}
                                                    />
                                                    {v.meaningBy === "person" && !v._certify ? (
                                                        <i class="vp:i-[tabler--rosette-discount-check]" title={$L.l1936} />
                                                    ) : (
                                                        <button
                                                            type="button"
                                                            class="vp:btn vp:btn-ghost vp:btn-xs vp:btn-square"
                                                            title={$L.l1940}
                                                            onclick={() => (v._certify = !v._certify)}
                                                        >
                                                            <i class={v._certify ? "vp:i-[tabler--circle-check-filled]" : "vp:i-[tabler--circle-check]"} />
                                                        </button>
                                                    )}
                                                </li>
                                            ))}
                                        </ul>
                                    </div>
                                ) : null}
                                {/** Tags */}
                                <div class="FormControl">
                                    <span>
                                        {$L.l322}{" "}
                                        <span class="vp:opacity-60">
                                            (<b>{definition.tags?.length || 0}</b>)
                                        </span>
                                    </span>
                                    <div class="vp:join">
                                        <input
                                            type="text"
                                            class="vp:input vp:input-sm vp:join-item"
                                            value={tag}
                                            oninput={(event: Event) => (tag = (event.target as HTMLInputElement).value)}
                                        />
                                        {m(FloatingPopper, {
                                            options: { mode: "tooltip" },
                                            anchor: (
                                                <button
                                                    class="vp:btn vp:join-item vp:btn-square vp:btn-sm"
                                                    onclick={() => {
                                                        const _tag = tag.trim();
                                                        if (_tag) {
                                                            definition.tags || (definition.tags = []);
                                                            definition.tags.push(_tag);
                                                            tag = "";
                                                        }
                                                    }}
                                                >
                                                    <i class={$A.icons.ui.plus} />
                                                </button>
                                            ),
                                            content: $L.l046,
                                        })}
                                    </div>
                                    <ul>
                                        {definition.tags?.map((tag, index) => (
                                            <li>
                                                {tag}
                                                {m(FloatingPopper, {
                                                    options: { mode: "tooltip" },
                                                    anchor: (
                                                        <button
                                                            class={$A.icons.ui.delete}
                                                            onclick={() => definition.tags?.splice(index, 1)}
                                                        ></button>
                                                    ),
                                                    content: $L.l079,
                                                })}
                                            </li>
                                        ))}
                                    </ul>
                                </div>
                                {/** Save */}
                                {isGenerated || (
                                    <button class="vp:btn vp:btn-sm vp:btn-primary" onclick={() => update(definition)}>
                                        <i class={isSaving ? $A.icons.ui.spinnerRing : $A.icons.ui.save} />
                                        {$L.l047}
                                    </button>
                                )}
                            </fieldset>
                        ),
                    },
                ],
            }),
    };
};

/** Type to find a class among all of them (label or category); the current one is marked. */
const ClassificationPicker: m.ClosureComponent<{
    classifications?: Array<VPTypeEnums.Classification>;
    current?: string;
    pick: (semantic: { key: string; label: string }, attribute: { key: string; label: string }) => void;
}> = () => {
    let q = "";
    return {
        view: ({ attrs: { classifications, current, pick } }) => {
            const words = q.toLowerCase().split(/\s+/).filter(Boolean),
                groups = (classifications ?? [])
                    .map((c) => ({
                        c,
                        items: c.attributes.filter((a) => {
                            const text = `${c.label} ${a.label} ${a.key}`.toLowerCase();
                            return words.every((w) => text.includes(w));
                        }),
                    }))
                    .filter((g) => g.items.length);
            return (
                <div data-class-picker>
                    <input
                        class="vp:input vp:input-sm vp:w-full"
                        placeholder={$L.l1484}
                        value={q}
                        oncreate={({ dom }) => (dom as HTMLInputElement).focus()}
                        oninput={(e: Event) => (q = (e.target as HTMLInputElement).value)}
                    />
                    <div>
                        {groups.length ? (
                            groups.map(({ c, items }) => (
                                <section>
                                    <h6>{c.label}</h6>
                                    {items.map((a) => (
                                        <button
                                            type="button"
                                            data-menu-active={a.key == current ? "true" : undefined}
                                            onclick={() => pick({ key: c.key, label: c.label }, a)}
                                        >
                                            {a.key == current && <i class={$A.icons.ui.checkBookmark} />}
                                            {a.label}
                                        </button>
                                    ))}
                                </section>
                            ))
                        ) : (
                            <p>{$L.l1485}</p>
                        )}
                    </div>
                </div>
            );
        },
    };
};
