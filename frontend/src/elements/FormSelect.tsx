import m from "mithril";
import { $L } from "@core/locales";
import { RequiredField } from "@elements/RequiredField";

interface FormSelect<R = Record<string, any>> {
    id?: string;
    name?: string | ((option: R) => void);
    options?: Array<R>;
    title?: string;
    placeholder?: string;
    target?: R;
    description?: string;
    field?: string;
    required?: boolean;
    className?: string;
    beforeChange?: () => void;
    onChange?: (value: any) => void;
    /** Groups the options under headings (in order of first appearance); no group = a flat list. */
    group?: (option: R) => string | undefined;
}

export const FormSelect: m.Component<FormSelect> = {
    view: ({
        attrs: {
            id = "id",
            name = "name",
            target = {},
            field = "",
            options = [],
            className = "",
            title,
            placeholder = $L.l082,
            required,
            description,
            beforeChange,
            onChange,
            group,
        },
    }) => {
        const entry = target[field],
            isNoOptionSelected = !options.some((option) => entry == option[id]);
        return (
            <div class={`FormControl ${className}`.trim()}>
                {title && (
                    <span>
                        {title} {required && m(RequiredField)}
                    </span>
                )}
                {description && <small class="vp:text-xs vp:opacity-60">{description}</small>}
                <select
                    class={`vp:join-item vp:select ${required ? "vp:validator" : ""}`.trim()}
                    required={required}
                    value={isNoOptionSelected ? "" : entry}
                    onchange={(event: Event) => {
                        beforeChange?.();
                        const value = (event.target as HTMLSelectElement).value;
                        target[field] = value;
                        onChange?.(value);
                    }}
                >
                    <option value="" disabled selected={isNoOptionSelected}>
                        {placeholder}
                    </option>
                    {(() => {
                        const item = (option: Record<string, any>) => (
                            <option value={option[id]} selected={entry == option[id]}>
                                {typeof name === "function" ? name(option) : option[name]}
                            </option>
                        );
                        if (!group) return options.map(item);
                        const groups = new Map<string, Array<Record<string, any>>>();
                        options.forEach((o) => {
                            const g = group(o) ?? "";
                            groups.set(g, [...(groups.get(g) ?? []), o]);
                        });
                        return [...groups].map(([label, list]) =>
                            label ? <optgroup label={label}>{list.map(item)}</optgroup> : list.map(item),
                        );
                    })()}
                </select>
            </div>
        );
    },
};
