import m from "mithril";
import { RequiredField } from "@elements/RequiredField";

interface FormTextarea {
    target?: Record<string, any>;
    field?: string;
    title?: string;
    placeholder?: string;
    description?: string;
    required?: boolean;
    className?: string;
    rows?: number;
}

export const FormTextarea: m.Component<FormTextarea> = {
    view: ({ attrs: { target = {}, rows, field = "", className = "", title, placeholder, required, description } }) => (
        <div class={`FormControl ${className}`.trim()}>
            {title && (
                <span>
                    {title} {required && m(RequiredField)}
                </span>
            )}
            {description && <small class="vp:text-xs vp:opacity-60">{description}</small>}
            <textarea
                rows={rows}
                class={`vp:textarea ${required ? "vp:validator" : ""}`.trim()}
                required={required}
                placeholder={placeholder || title || undefined}
                value={target[field]}
                oninput={(event: Event) => (target[field] = (event.target as HTMLInputElement).value)}
                data-gramm={"false"}
                data-gramm_editor={"false"}
                data-enable-grammarly={"false"}
            />
        </div>
    ),
};
