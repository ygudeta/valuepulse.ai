import m from "mithril";
import { $L } from "@core/locales";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";
import { FormInput } from "@elements/FormInput";
import { FormSelect } from "@elements/FormSelect";
import { FormRadios } from "@elements/FormRadios";
import { FormChecks } from "@elements/FormChecks";
import { ListSplice } from "@elements/ListSplice";
import { EntityPick } from "@elements/EntityPick";
import type { Placement } from "@floating-ui/dom";

interface DefinitionRules {
    repository: VPTypeRepositories.RepositoryCompound;
    definition: VPTypeRepositories.RepositoryDefinitionFull;
    update?: (definition?: VPTypeRepositories.RepositoryDefinitionFull) => void;
    isSaving?: boolean;
    isGenerated?: boolean;
    placement?: Placement;
    canUpsert?: boolean;
}

export const DefinitionRules: m.Component<DefinitionRules> = {
    view: ({ attrs: { definition, isSaving, isGenerated, repository, update, placement, canUpsert } }) => {
        const rules = definition.rules;
        return m(FloatingPopper, {
            anchor: (
                <button
                    class={`vp:btn vp:join-item vp:btn-square vp:btn-sm ${rules?.length ? "vp:border-primary/15 vp:btn-soft vp:btn-primary" : ""}`.trim()}
                >
                    {rules?.length || 0}
                </button>
            ),
            items: [
                {
                    id: "tooltip",
                    mode: "tooltip",
                    content: $L.l332,
                },
                {
                    id: "dropdown",
                    arrow: true,
                    placement,
                    content: (
                        <fieldset data-rules-update disabled={isSaving || !canUpsert}>
                            <table>
                                <thead>
                                    <tr>
                                        <td>
                                            <b>{rules?.length || 0}</b>
                                        </td>
                                        <td colspan="2">
                                            <div>
                                                <b>
                                                    {$L.l332} ({definition.name})
                                                </b>
                                                {/** Add */}
                                                {canUpsert &&
                                                    m(EntityPick, {
                                                        store: definition,
                                                        search: false,
                                                        arrow: true,
                                                        path: $V.api.endpoints.repository.rules,
                                                        params: {
                                                            id: repository.id,
                                                            definition: definition.id,
                                                        },
                                                        anchor: m(FloatingPopper, {
                                                            options: { mode: "tooltip", placement: "left" },
                                                            anchor: (
                                                                <button class="vp:btn vp:btn-square vp:btn-sm">
                                                                    <i class={$A.icons.ui.plus} />
                                                                </button>
                                                            ),
                                                            content: $L.l046,
                                                        }),
                                                        item: (rule: any, close) => (
                                                            <button
                                                                onclick={() => {
                                                                    rules
                                                                        ? rules.push(rule)
                                                                        : (definition.rules = [rule]);
                                                                    close();
                                                                }}
                                                                style={`color:var(${$A.safe.color("named", rule.color)})`}
                                                            >
                                                                {rule.label}
                                                            </button>
                                                        ),
                                                    })}
                                            </div>
                                        </td>
                                    </tr>
                                </thead>
                                {rules?.map((rule, index) => (
                                    <tbody
                                        style={`--color:var(${$A.safe.color("named", rule.color)});`}
                                        key={rule.id + rule.label}
                                    >
                                        <tr>
                                            <td>{index + 1}.</td>
                                            <td>
                                                <b>{rule.label}</b>
                                            </td>
                                            {/** Remove */}
                                            <td>
                                                {canUpsert && m(ListSplice, { list: rules, index, name: rule.label })}
                                            </td>
                                        </tr>
                                        {rule.conditions?.map((condition) => {
                                            const type = condition.type || condition["$type"],
                                                isText = type == "text",
                                                isDate = type == "date",
                                                isNumber = type == "number",
                                                isCheck = type == "check",
                                                isRadio = type == "radio",
                                                isSelect = type == "select";
                                            return (
                                                <tr>
                                                    <td></td>
                                                    <td>{condition.label}</td>
                                                    <td>
                                                        {(isText || isDate || isNumber) &&
                                                            m(FormInput, {
                                                                target: condition,
                                                                field: "value",
                                                                type,
                                                                className: "vp:[&_label]:input-sm",
                                                            })}
                                                        {(isSelect || isRadio || isCheck) &&
                                                            m(
                                                                isSelect
                                                                    ? FormSelect
                                                                    : isRadio
                                                                      ? FormRadios
                                                                      : FormChecks,
                                                                {
                                                                    target: condition,
                                                                    field: "value",
                                                                    name: "label",
                                                                    options: condition.options,
                                                                    className: isSelect
                                                                        ? "vp:[&_select]:select-sm"
                                                                        : undefined,
                                                                },
                                                            )}
                                                    </td>
                                                </tr>
                                            );
                                        })}
                                    </tbody>
                                ))}
                                {isGenerated || !canUpsert || !update || (
                                    <tfoot>
                                        <tr>
                                            <td colspan="3">
                                                <button
                                                    disabled={!rules?.length}
                                                    class="vp:btn vp:ml-auto vp:btn-block vp:btn-sm vp:btn-primary"
                                                    onclick={() => update(definition)}
                                                >
                                                    <i class={isSaving ? $A.icons.ui.spinnerRing : $A.icons.ui.save} />
                                                    {$L.l047}
                                                </button>
                                            </td>
                                        </tr>
                                    </tfoot>
                                )}
                            </table>
                        </fieldset>
                    ),
                },
            ],
        });
    },
};
