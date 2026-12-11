import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";

interface DialogControls {
    dialog: VPTypeApp.DialogAttributes;
    join?: boolean;
    arrow?: boolean;
    statuses?: Array<VPTypeApp.ActionStatus>;
    className?: string;
    childBefore?: m.Children;
}

export const DialogControls: m.ClosureComponent<DialogControls> = () => {
    let closeNotice = () => {};
    return {
        view: ({ attrs: { dialog, join, arrow, className = "", statuses, childBefore } }) => {
            const { _status, _screen } = dialog,
                joinClass = join ? "vp:btn vp:btn-sm vp:btn-square vp:join-item" : undefined,
                dialogClose = () => {
                    $U.dialog.close(dialog);
                    document.body.click();
                };
            return (
                <div class={`DialogControls ${join ? "vp:join" : ""} ${className}`.trim()}>
                    {/** Child Before */}
                    {m.fragment({ key: "childBefore" }, [childBefore])}
                    {/** Screen minimize & maximize. */}
                    {_screen?.controls
                        ? m(FloatingPopper, {
                              key: "control",
                              options: { mode: "tooltip" },
                              anchor: (
                                  <button class={joinClass} onclick={() => (_screen.max = !_screen.max)}>
                                      <i class={_screen.max ? $A.icons.ui.shrink : $A.icons.ui.expand} />
                                  </button>
                              ),
                              content: _screen.max ? $L.l028 : $L.l027,
                          })
                        : m.fragment({ key: "empty" }, [])}
                    {/** Close (conditional on busy status) */}
                    {_status?.busy || statuses?.some(({ busy }) => busy)
                        ? /** Notify */
                          m(FloatingPopper, {
                              key: "alert",
                              options: { trigger: "hover", hideOverflow: false, arrow },
                              anchor: (
                                  <button class={joinClass}>
                                      <i class={$A.icons.ui.cancelX} />
                                  </button>
                              ),
                              content: (close) => (
                                  <ul class="vp:sh-menu vp:max-w-34" oncreate={() => (closeNotice = close)}>
                                      <li data-menu-title>{$L.l096}</li>
                                      <li>
                                          <button class="vp:btn vp:btn-sm" onclick={dialogClose}>
                                              {$L.l029}
                                          </button>
                                      </li>
                                  </ul>
                              ),
                          })
                        : /** Tooltip */
                          m(FloatingPopper, {
                              key: "close",
                              options: { mode: "tooltip" },
                              oncreate: closeNotice,
                              anchor: (
                                  <button class={joinClass} onclick={dialogClose}>
                                      <i class={$A.icons.ui.cancelX} />
                                  </button>
                              ),
                              content: $L.l029,
                          })}
                </div>
            );
        },
    };
};
