import m from "mithril";
import { $A } from "@core/associatives";
import { RequiredField } from "@elements/RequiredField";

interface FormInput {
    type?: "text" | "password" | "number" | "email" | "button" | "date" | "time" | "datetime-local";
    target?: Record<string, any>;
    field?: string;
    title?: string;
    min?: string | number | VPTypeApp.DateTime;
    max?: string | number | VPTypeApp.DateTime;
    placeholder?: string;
    description?: string;
    required?: boolean;
    className?: string;
}

export const FormInput: m.ClosureComponent<FormInput> = () => {
    let opened = false;
    return {
        view: ({
            attrs: {
                type = "text",
                target = {},
                field = "",
                className = "",
                title,
                placeholder,
                required,
                description,
                min,
                max,
            },
        }) => {
            const isPassword = type == "password";
            return (
                <div class={`FormControl ${className}`.trim()}>
                    {title && (
                        <span>
                            {title} {required && m(RequiredField)}
                        </span>
                    )}
                    {description && <small class="vp:text-xs vp:opacity-60">{description}</small>}
                    <label class={`vp:input vp:join-item ${required ? "vp:validator" : ""}`.trim()}>
                        <input
                            min={min}
                            max={max}
                            type={isPassword ? (opened ? "text" : "password") : type}
                            required={required}
                            placeholder={placeholder || title || undefined}
                            value={target[field]}
                            oninput={(event: Event) => (target[field] = (event.target as HTMLInputElement).value)}
                        />
                        {isPassword && (
                            <button
                                onclick={() => (opened = !opened)}
                                class={opened ? $A.icons.ui.eyeOff : $A.icons.ui.eyeOn}
                            ></button>
                        )}
                    </label>
                </div>
            );
        },
    };
};
