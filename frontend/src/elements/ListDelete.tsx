import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { EntityProfile } from "@elements/EntityProfile";
import { DialogControls } from "@elements/DialogControls";

interface ListDelete extends VPTypeApp.DialogAttributes {
    path: string;
    field: string;
    from?: VPTypeEntities.Source["from"];
    display?: (entity: any) => m.Children; //Alternate vnode to display in place of profile
    entities?: Array<VPTypeEntities.Source["entity"]>;
    profile?: VPTypeEntities.Profile;
    title?: string;
    callback?: () => void;
}

export const ListDelete: m.ClosureComponent<ListDelete> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.size = "tiny";
    return {
        view: ({ attrs: { callback, entities, from, profile, path, field, title, display } }) => {
            const isBusy = attrs._status?.busy,
                single = entities?.length == 1 ? entities[0] : null;
            return (
                <article>
                    <header>
                        <div>
                            <h3 class="vp:text-xl vp:text-error">{$L.l137}</h3>
                            <p class="vp:text-xs vp:opacity-80">
                                {!single && entities?.length && <b class="vp:mr-1">{entities.length}</b>}
                                {title}
                            </p>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <section class="vp:sh-record-grid">
                        {entities?.map((entity) =>
                            from
                                ? m(EntityProfile, {
                                      profile,
                                      source: { from, entity } as VPTypeEntities.Source,
                                  })
                                : display?.(entity),
                        )}
                    </section>
                    <footer>
                        <button
                            disabled={isBusy}
                            class="vp:btn vp:ml-auto vp:btn-error"
                            onclick={() =>
                                $U.http
                                    .query({
                                        method: "DELETE",
                                        body: {
                                            [field]: entities?.map(
                                                (entity) => (entity as any)?.id || (entity as any)?.key,
                                            ),
                                        },
                                        url: path,
                                        status: attrs._status,
                                    })
                                    .then(() => {
                                        $U.toast.open({
                                            type: "success",
                                            message:
                                                (single
                                                    ? (single as any)?.name || (single as any)?.label
                                                    : entities?.length + " " + (title || $L.l482)) +
                                                " : " +
                                                $L.l138,
                                        });
                                        $U.dialog.close(attrs);
                                        callback?.();
                                    })
                            }
                        >
                            <i class={isBusy ? $A.icons.ui.spinnerRing : $A.icons.ui.delete} />
                            {$L.l045}
                        </button>
                    </footer>
                </article>
            );
        },
    };
};
