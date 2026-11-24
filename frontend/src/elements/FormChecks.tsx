import m from "mithril";
import { EntityAvatar } from "@elements/EntityAvatar";
import { RequiredField } from "@elements/RequiredField";

const tones = {
    neutral: "vp:btn-neutral",
    base: "vp:checkbox-neutral",
    primary: "vp:checkbox-primary",
    secondary: "vp:checkbox-secondary",
    accent: "vp:checkbox-accent",
    info: "vp:checkbox-info",
    success: "vp:checkbox-success",
    warning: "vp:checkbox-warning",
    error: "vp:checkbox-error",
};

interface FormChecks<R = Record<string, any>> {
    id?: string;
    name?: string | ((option: R) => void);
    options?: Array<R>; //Can have "image" field
    title?: string;
    target?: R;
    description?: string;
    field?: string;
    required?: boolean;
    onChange?: (value: any) => void;
    className?: string;
}

export const FormChecks: m.Component<FormChecks> = {
    view: ({
        attrs: {
            id = "id",
            name = "name",
            target = {},
            field = "",
            options = [],
            className = "",
            title,
            onChange,
            required,
            description,
        },
    }) => {
        const store = (target[field] ?? (target[field] = [])) as Array<string>;
        return (
            <div class={`FormControl ${className}`.trim()}>
                {title && (
                    <span>
                        {title} {required && m(RequiredField)}
                    </span>
                )}
                {description && <small class="vp:text-xs vp:opacity-60">{description}</small>}
                <div class="vp:inline-flex vp:flex-wrap vp:gap-x-4 vp:gap-y-2">
                    {options.map((option) => {
                        const value = option[id],
                            color = option?.color as keyof typeof tones,
                            image = option?.image,
                            index = store.findIndex((i) => i == value),
                            isIncluded = index >= 0;
                        return (
                            <label class="vp:inline-flex vp:items-center vp:gap-2">
                                <input
                                    type="checkbox"
                                    checked={isIncluded}
                                    class={`vp:checkbox ${tones[color] || ""}`.trim()}
                                    onchange={() => {
                                        isIncluded ? store.splice(index, 1) : store.push(value);
                                        onChange?.(value);
                                    }}
                                />
                                {image && m(EntityAvatar, { src: image, className: "vp:!size-5" })}
                                {typeof name === "function" ? name(option) : option[name]}
                            </label>
                        );
                    })}
                </div>
            </div>
        );
    },
};
