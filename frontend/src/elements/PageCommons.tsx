import m from "mithril";
import { $V } from "@core/values";
import { DialogPanel } from "@elements/DialogPanel";
import { ToastMessage } from "@elements/ToastMessage";

export const PageCommons: m.Component = {
    view: () => (
        <div class="PageCommons">
            {/** Modal & Drawer windows */}
            <dialog
                oncreate={({ dom }) => {
                    $V.dialogs.wrapper = dom as HTMLDialogElement;
                    // a dialog opened while the page was still mounting (e.g. from a link): show it now
                    if ($V.dialogs.list.size && !(dom as HTMLDialogElement).open) (dom as HTMLDialogElement).show();
                }}
            >
                {Array.from($V.dialogs.list.values(), ({ component, attributes }, index) => {
                    attributes._index = index;
                    return m(DialogPanel, attributes, m(component, attributes));
                })}
            </dialog>
            {/** Floating Popovers portal */}
            <div oncreate={({ dom }) => ($V.floatings.wrapper = dom as HTMLDivElement)}>
                {Array.from($V.floatings.list.values(), ({ component, attributes }) => m(component, attributes))}
            </div>
            {/** Toasts stack */}
            <ul
                class="vp:toast vp:toast-center vp:z-1000 vp:pt-4"
                oncreate={({ dom }) => ($V.toasts.wrapper = dom as HTMLUListElement)}
            >
                {Array.from($V.toasts.list.values(), (attributes) => m(ToastMessage, attributes))}
            </ul>
        </div>
    ),
};
