import m from "mithril";
import { $L } from "@core/locales";

/**
 * A screen that is downloaded when it is first opened, not with the app. Until its script arrives it shows a labelled
 * "Loading…" status (announced to screen readers); if the download fails it says so and tries again on the next visit.
 * Make the wrapper once per screen and share it between the routes of that screen, so moving between them keeps the screen.
 */
export const lazyPage = (load: () => Promise<m.ComponentTypes<any, any>>, inline = false): m.ComponentTypes<any, any> => {
    let loaded: m.ComponentTypes<any, any> | undefined;
    let pending: Promise<void> | undefined;
    let failed = false;
    const ensure = () => {
        if (loaded || pending) return;
        failed = false;
        pending = load()
            .then((component) => {
                loaded = component;
            })
            .catch(() => {
                failed = true;
            })
            .finally(() => {
                pending = undefined;
                m.redraw();
            });
    };
    return {
        oninit: ensure,
        view: (vnode: m.Vnode<any>) => {
            if (loaded) return m(loaded, vnode.attrs, vnode.children);
            return failed
                ? m("div", { class: inline ? "vp:p-2 vp:text-xs" : "vp:p-6 vp:text-sm", role: "alert" }, "This part could not be loaded. Check your connection and try again.")
                : m(
                      "div",
                      {
                          class: inline ? "vp:p-2 vp:text-xs vp:opacity-60" : "vp:p-6 vp:text-sm vp:opacity-70",
                          role: "status",
                          "aria-live": "polite",
                          "aria-busy": "true",
                          "data-lazy-loading": true,
                      },
                      $L.l2811,
                  );
        },
    };
};
