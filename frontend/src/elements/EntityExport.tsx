import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import type { Placement } from "@floating-ui/dom";
import { FloatingPopper } from "@elements/FloatingPopper";

interface EntityExport {
    title?: string;
    input?: string;
    output?: VPTypeExplorer.ResultTable;
    print?: (buttton: HTMLButtonElement) => Element | null | undefined;
    omit?: Array<"sql" | "csv" | "json" | "print" | "copy">;
    anchor?: m.Children;
    className?: m.Children;
    placement?: Placement;
}

export const EntityExport: m.ClosureComponent<EntityExport> = () => {
    let buttton: HTMLButtonElement;
    return {
        view: ({ attrs }) => {
            const { anchor, input = "", output, placement, print, title = "", omit, className = "" } = attrs;
            return m(FloatingPopper, {
                options: { trigger: "hover", arrow: true, placement },
                anchor: anchor ? (
                    anchor
                ) : (
                    <button
                        class={`vp:btn vp:join-item ${className}`.trim()}
                        oncreate={({ dom }) => (buttton = dom as HTMLButtonElement)}
                    >
                        <i class={$A.icons.ui.download} />
                    </button>
                ),
                content: (
                    <ul class="vp:sh-menu vp:text-smx">
                        <li class="vp:menu-title">{$L.l249}</li>
                        {/** SQL */}
                        {omit?.includes("sql") || (
                            <li class={input ? undefined : "vp:menu-disabled"}>
                                <button onclick={() => $U.export.text(input, title, "sql")}>
                                    <i class={$A.icons.ui.database} />
                                    {$L.l316}
                                </button>
                            </li>
                        )}
                        {/** CSV */}
                        {omit?.includes("csv") || (
                            <li class={output ? undefined : "vp:menu-disabled"}>
                                <button onclick={() => $U.export.text($U.data.toCSV(output), title, "csv")}>
                                    <i class={$A.icons.ui.list} />
                                    {$L.l252}
                                </button>
                            </li>
                        )}
                        {/** JSON */}
                        {omit?.includes("json") || (
                            <li class={output ? undefined : "vp:menu-disabled"}>
                                <button onclick={() => $U.export.text(JSON.stringify(output, null, 4), title, "json")}>
                                    <i class={$A.icons.ui.code} />
                                    {$L.l253}
                                </button>
                            </li>
                        )}
                        {/** Print */}
                        {omit?.includes("json") || (
                            <li class={output ? undefined : "vp:menu-disabled"}>
                                <button
                                    class="vp:uppercase!"
                                    onclick={() => $U.export.print(print?.(buttton), `${title} - ${Date.now()}`)}
                                >
                                    <i class={$A.icons.ui.printer} />
                                    {$L.l503}
                                </button>
                            </li>
                        )}
                        {/** Copy */}
                        {omit?.includes("copy") || (
                            <li class={input ? undefined : "vp:menu-disabled"}>
                                <button
                                    class="vp:uppercase!"
                                    onclick={async () => {
                                        try {
                                            await navigator.clipboard.writeText(input);
                                        } catch (error) {
                                            error;
                                        }
                                        document.body.click();
                                    }}
                                >
                                    <i class={$A.icons.ui.copy} />
                                    {$L.l589}
                                </button>
                            </li>
                        )}
                    </ul>
                ),
            });
        },
    };
};
