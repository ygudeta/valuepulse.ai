import m from "mithril";
import { $U } from "@core/utilities";
import { RequiredField } from "@elements/RequiredField";

interface FormRadios<R = Record<string, any>> {
    id?: string;
    name?: string | ((option: R) => void);
    options?: Array<R>;
    title?: string;
    target?: R;
    description?: string;
    field?: string;
    required?: boolean;
    onChange?: (value: any) => void;
    className?: string;
}

export const FormRadios: m.ClosureComponent<FormRadios> = () => {
    const group = $U.random.id();
    return {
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
        }) => (
            <div class={`FormControl ${className}`.trim()}>
                {title && (
                    <span>
                        {title} {required && m(RequiredField)}
                    </span>
                )}
                {description && <small class="vp:text-xs vp:opacity-60">{description}</small>}
                <div class="vp:inline-flex vp:flex-wrap vp:gap-x-4 vp:gap-y-2">
                    {options.map((option) => {
                        const value = option[id];
                        return (
                            <label class="vp:inline-flex vp:items-center vp:gap-2">
                                <input
                                    type="radio"
                                    name={group}
                                    checked={target[field] == value}
                                    class="vp:radio"
                                    onchange={() => {
                                        target[field] = value;
                                        onChange?.(value);
                                    }}
                                />
                                {typeof name === "function" ? name(option) : option[name]}
                            </label>
                        );
                    })}
                </div>
            </div>
        ),
    };
};
