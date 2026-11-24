import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { FloatingPopper } from "@elements/FloatingPopper";
import { ErrorPanel } from "@elements/ErrorPanel";

const types = {
    neutral: { class: "vp:alert", symbol: "vp:i-[hugeicons--information-circle]" },
    info: { class: "vp:alert-info", symbol: "vp:i-[hugeicons--information-circle]" },
    error: { class: "vp:alert-error", symbol: "vp:i-[hugeicons--alert-01]" },
    warning: { class: "vp:alert-warning", symbol: "vp:i-[hugeicons--alert-01]" },
    success: { class: "vp:alert-success", symbol: "vp:i-[hugeicons--checkmark-circle-03]" },
};

export const ToastMessage: m.ClosureComponent<VPTypeApp.ToastAttributes> = ({ attrs }) => {
    const type = types[attrs.type || "neutral"],
        close = () => {
            $V.toasts.list.delete(attrs.key || "");
            m.redraw();
        };
    return {
        oncreate: () =>
            setTimeout(
                close,
                ["error", "warning"].includes(attrs.type as string) ? $V.sizes.toast.long : $V.sizes.toast.short,
            ),
        view: () => (
            <li class={type.class} role="alert">
                <i class={type.symbol} />
                <span>{attrs.message}</span>
                <div class="vp:join">
                    {attrs.type == "error" &&
                        m(FloatingPopper, {
                            options: { mode: "tooltip" },
                            anchor: (
                                <button
                                    class="vp:btn vp:join-item vp:btn-square vp:btn-xs"
                                    onclick={() => {
                                        close();
                                        $U.dialog.open(ErrorPanel, m.censor(attrs, []));
                                    }}
                                >
                                    <i class="vp:i-[hugeicons--eye]" />
                                </button>
                            ),
                            content: $L.l105,
                        })}
                    {m(FloatingPopper, {
                        options: { mode: "tooltip" },
                        anchor: (
                            <button class="vp:btn vp:join-item vp:btn-square vp:btn-xs" onclick={close}>
                                <i class="vp:i-[hugeicons--cancel-01]" />
                            </button>
                        ),
                        content: $L.l029,
                    })}
                </div>
            </li>
        ),
    };
};
