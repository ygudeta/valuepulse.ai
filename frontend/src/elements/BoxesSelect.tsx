import { $A } from "@core/associatives";
import m from "mithril";

interface BoxesSelect {
    mode?: "single" | "multi";
    target?: Record<string, any>;
    field?: string;
    tone?: VPTypeEnums.ComponentTone;
    mark?: boolean;
    options?: Array<{
        value?: any;
        content?: m.Children | ((isSelected: boolean) => m.Children);
        tone?: VPTypeEnums.ComponentTone;
        mark?: boolean;
    }>;
    onChange?: (value: any) => void;
    className?: string;
}

const checkboxTones = {
        base: "vp:checked:checkbox-neutral",
        primary: "vp:checked:checkbox-primary",
        secondary: "vp:checked:checkbox-secondary",
        accent: "vp:checked:checkbox-accent",
        info: "vp:checked:checkbox-info",
        success: "vp:checked:checkbox-success",
        warning: "vp:checked:checkbox-warning",
        error: "vp:checked:checkbox-error",
    },
    radioTones = {
        base: "",
        primary: "vp:checked:radio-primary",
        secondary: "vp:checked:radio-secondary",
        accent: "vp:checked:radio-accent",
        info: "vp:checked:radio-info",
        success: "vp:checked:radio-success",
        warning: "vp:checked:radio-warning",
        error: "vp:checked:radio-error",
    };

export const BoxesSelect: m.Component<BoxesSelect> = {
    view: ({
        attrs: {
            options,
            onChange,
            target = {},
            field = "",
            className = "",
            mode = "single",
            mark: markParent,
            tone: toneParent = "base",
        },
    }) => {
        const entry = target[field],
            isSingle = mode == "single";
        return (
            <div class={`BoxesSelect ${className}`.trim()}>
                {options?.map(({ content, mark = markParent, tone = toneParent, value }) => {
                    const isSelected = isSingle ? value == entry : entry?.includes(value);
                    return (
                        <label
                            class="vp:sh-row-profile"
                            data-selectbox-active={isSelected}
                            style={`--color:var(${$A.safe.color("named", tone)});`}
                            onclick={() => {
                                if (isSingle) {
                                    target[field] = value;
                                } else {
                                    const set = new Set(entry);
                                    isSelected ? set.delete(value) : set.add(value);
                                    target[field] = [...set];
                                }
                                onChange?.(value);
                            }}
                        >
                            {mark && (
                                <input
                                    type={isSingle ? "radio" : "checkbox"}
                                    checked={isSelected}
                                    class={(isSingle
                                        ? `vp:radio ${radioTones[tone]}`
                                        : `vp:checkbox ${checkboxTones[tone]}`
                                    ).trim()}
                                />
                            )}
                            {content ? (
                                typeof content == "function" ? (
                                    content?.(isSelected)
                                ) : (
                                    content
                                )
                            ) : (
                                <span>{value}</span>
                            )}
                        </label>
                    );
                })}
            </div>
        );
    },
};
