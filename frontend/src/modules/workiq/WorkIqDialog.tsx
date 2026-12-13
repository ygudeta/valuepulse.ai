import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";

type Ask = {
    title: string;
    /** A sentence under the title. */
    message?: string;
    /** The text field may be left empty. */
    optional?: boolean;
    /** With a value (even ""), the dialog has a text field, pre-filled and selected (Drive's "Untitled folder"). */
    value?: string;
    placeholder?: string;
    multiline?: boolean;
    ok?: string;
    danger?: boolean;
    /** An extra button on the left (e.g. "Delete label"); choosing it answers WorkIqDialog.ALT. */
    alt?: string;
};
interface Attrs extends VPTypeApp.DialogAttributes {
    opts: Ask;
    done: (value: string | null) => void;
}

const ALT = "\u0000alt";

/** A small Drive-style dialog: a title, an optional text field and Cancel / OK. Enter confirms, Esc cancels. */
const AskDialog: m.ClosureComponent<Attrs> = ({ attrs }) => {
    (attrs as Required<VPTypeApp.DialogAttributes>)._screen.size = "small";
    const hasField = attrs.opts.value !== undefined;
    let value = attrs.opts.value ?? "",
        answered = false;
    const finish = (v: string | null) => {
        if (answered) return;
        answered = true;
        attrs.done(v);
        $U.dialog.close(attrs);
    };
    const ok = () =>
        hasField ? (value.trim() || attrs.opts.optional) && finish(value.trim()) : finish("");
    return {
        // Esc or a click outside removes the dialog: that's Cancel
        onremove: () => answered || ((answered = true), attrs.done(null)),
        view: () => {
            const o = attrs.opts;
            const field = {
                value,
                // the field is named by the dialog's title, and described by its sentence
                "aria-label": o.title,
                "aria-describedby": o.message ? "workiq-ask-message" : undefined,
                placeholder: o.placeholder ?? "",
                oninput: (e: Event) => (value = (e.target as HTMLInputElement).value),
                onkeydown: (e: KeyboardEvent) => {
                    if (e.key == "Enter" && !(o.multiline && e.shiftKey)) (e.preventDefault(), ok());
                    if (e.key == "Escape") (e.preventDefault(), finish(null));
                },
                oncreate: ({ dom }: m.VnodeDOM) => {
                    const el = dom as HTMLInputElement;
                    el.focus();
                    el.select();
                },
            };
            return (
                <article data-workiq-ask>
                    <h3>{o.title}</h3>
                    {o.message && <p id="workiq-ask-message">{o.message}</p>}
                    {hasField && (o.multiline ? <textarea rows={4} {...field} /> : <input type="text" {...field} />)}
                    <div data-ask-actions>
                        {o.alt && (
                            <button type="button" data-alt onclick={() => finish(ALT)}>
                                {o.alt}
                            </button>
                        )}
                        <button type="button" onclick={() => finish(null)}>
                            {$L.l080}
                        </button>
                        <button
                            type="button"
                            data-primary
                            data-danger={o.danger}
                            disabled={hasField && !attrs.opts.optional && !value.trim()}
                            oncreate={({ dom }) => hasField || (dom as HTMLElement).focus()}
                            onclick={ok}
                        >
                            {o.ok ?? "OK"}
                        </button>
                    </div>
                </article>
            );
        },
    };
};

/** In-app replacements for window.prompt / window.confirm. */
export const WorkIqDialog = {
    ALT,
    /** Text answer, or null when cancelled. */
    ask: (opts: Ask & { value: string }) =>
        new Promise<string | null>((done) => $U.dialog.open(AskDialog, { opts, done } as Attrs)),
    /** true when confirmed. */
    confirm: (opts: Omit<Ask, "value" | "multiline" | "placeholder">) =>
        new Promise<boolean>((done) =>
            $U.dialog.open(AskDialog, { opts, done: (v: string | null) => done(v !== null) } as Attrs),
        ),
};
