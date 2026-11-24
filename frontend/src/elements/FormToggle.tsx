import m from "mithril";
import { RequiredField } from "@elements/RequiredField";

interface FormToggle {
    title?: string;
    target?: Record<string, any>;
    description?: string;
    field?: string;
    required?: boolean;
    tone?: VPTypeEnums.ComponentTone;
    positive?: boolean | string | number;
    negative?: boolean | string | number;
    className?: string;
}

const tones = {
    base: "vp:checked:toggle-neutral",
    primary: "vp:checked:toggle-primary",
    secondary: "vp:checked:toggle-secondary",
    accent: "vp:checked:toggle-accent",
    info: "vp:checked:toggle-info",
    success: "vp:checked:toggle-success",
    warning: "vp:checked:toggle-warning",
    error: "vp:checked:toggle-error",
};

export const FormToggle: m.Component<FormToggle> = {
    view: ({
        attrs: {
            target = {},
            field = "",
            className = "",
            tone = "success",
            positive = true,
            negative = false,
            title,
            required,
            description,
        },
    }) => {
        const entry = target[field],
            isChecked = entry == positive;
        return (
            <div class={`vp:flex vp:flex-wrap vp:items-center vp:justify-between vp:gap-2 ${className}`.trim()}>
                {(title || description) && (
                    <div class="vp:grid vp:leading-4">
                        {title && (
                            <span class="vp:text-sm">
                                {title} {required && m(RequiredField)}
                            </span>
                        )}
                        {description && <small class="vp:text-xs vp:opacity-60">{description}</small>}
                    </div>
                )}
                <input
                    type="checkbox"
                    class={`vp:toggle vp:toggle-lg ${tones[tone]}`}
                    required={required}
                    checked={isChecked}
                    onchange={() => (target[field] = isChecked ? negative : positive)}
                />
            </div>
        );
    },
};
