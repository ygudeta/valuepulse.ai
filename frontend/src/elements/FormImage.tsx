import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { EntityAvatar } from "@elements/EntityAvatar";
import { RequiredField } from "@elements/RequiredField";

interface FormImage {
    target?: Record<string, any>;
    field?: string;
    required?: boolean;
    title?: string;
    description?: string;
    edit?: boolean;
    className?: string;
}

export const FormImage: m.ClosureComponent<FormImage> = () => {
    let blob: string | null | false = null,
        source = (target: FormImage["target"], field: FormImage["field"]) => blob || target?.[field || ""];
    return {
        view: ({ attrs: { target = {}, field = "", edit = false, title, required, description, className } }) => {
            const src = source(target, field);
            return (
                <div class={`FormImage ${className || ""}`}>
                    <div data-form-image>
                        {m(EntityAvatar, {
                            src,
                            symbol: $A.icons.ui.userDT,
                            className: "vp:size-28!",
                            border: true,
                        })}
                    </div>
                    <div class="vp:grid vp:grow vp:gap-2">
                        {title && (
                            <span>
                                {title} {required && m(RequiredField)}
                            </span>
                        )}
                        <div class="vp:join">
                            <input
                                class="vp:file-input vp:join-item vp:w-full vp:file-input-sm"
                                type="file"
                                accept="image/*"
                                onchange={(event: Event) => {
                                    const file = (event.target as HTMLInputElement).files?.[0] as File;
                                    if (file && file.type.startsWith("image/") && file.size < $V.sizes.image * 1e6) {
                                        blob = URL.createObjectURL(file); //Blob
                                        var reader = new FileReader();
                                        reader.readAsArrayBuffer(file);
                                        reader.onload = () => {
                                            const arrayBuffer = reader.result as ArrayBuffer,
                                                binaryString = new Uint8Array(arrayBuffer).reduce(
                                                    (data, byte) => data + String.fromCharCode(byte),
                                                    "",
                                                ),
                                                base64Image = window.btoa(binaryString);
                                            target[field] = base64Image;
                                        };
                                    }
                                }}
                            />
                            <button
                                disabled={!src}
                                class="vp:btn vp:join-item vp:btn-sm"
                                onclick={(event: Event) => {
                                    blob = target[field] = edit ? false : null;
                                    (
                                        (event.target as HTMLButtonElement).previousElementSibling as HTMLInputElement
                                    ).value = "";
                                }}
                            >
                                {$L.l079}
                            </button>
                        </div>
                        <small class="vp:opacity-60">
                            {$U.text.supplant($L.l132, { size: <b>{$V.sizes.image}</b> })}
                        </small>
                        {description && <small class="vp:text-xs vp:opacity-60">{description}</small>}
                    </div>
                </div>
            );
        },
    };
};
