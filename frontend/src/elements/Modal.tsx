import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";

/** The one modal shell of Access Management: icon tile + title + subtitle, scrolling body, footer (primary action right) */
export const Modal: m.Component<{
    title: string;
    subtitle?: string;
    icon?: string;
    tone?: "danger";
    onclose: () => void;
    wide?: boolean;
    footer?: m.Children;
}> = {
    oncreate: ({ attrs, dom }) => {
        const esc = (e: KeyboardEvent) => e.key == "Escape" && attrs.onclose();
        (dom as any)._esc = esc;
        document.addEventListener("keydown", esc);
        (dom.querySelector("input:not([type=checkbox]):not([type=radio]), textarea") as HTMLElement | null)?.focus();
    },
    onremove: ({ dom }) => document.removeEventListener("keydown", (dom as any)._esc),
    // the backdrop handler must not return false: Mithril would preventDefault every click inside (checkboxes never tick)
    view: ({ attrs, children }) => (
        <div data-am-modal onclick={(e: Event) => { if (e.target == e.currentTarget) attrs.onclose(); }}>
            <section data-wide={attrs.wide ? "" : undefined} data-tone={attrs.tone} role="dialog" aria-modal="true">
                <header>
                    {attrs.icon && (
                        <span data-modal-icon>
                            <i class={attrs.icon} />
                        </span>
                    )}
                    <div>
                        <h3>{attrs.title}</h3>
                        {attrs.subtitle && <p>{attrs.subtitle}</p>}
                    </div>
                    <button type="button" data-modal-close title={$L.l4312} onclick={attrs.onclose}>
                        <i class={$A.icons.ui.cancelX} />
                    </button>
                </header>
                <div data-body>{children}</div>
                {attrs.footer && <footer>{attrs.footer}</footer>}
            </section>
        </div>
    ),
};
