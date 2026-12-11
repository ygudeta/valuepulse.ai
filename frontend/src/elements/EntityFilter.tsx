import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { EntityPick } from "@elements/EntityPick";
import { EntityProfile } from "@elements/EntityProfile";
import { FloatingPopper } from "@elements/FloatingPopper";
import { RepositoryPick } from "@modules/repositories/RepositoryPick";

interface EntityFilter {
    id?: string;
    from?: "repository";
    pick: EntityPick;
    title: string;
    selected: Array<string>;
    entities: Array<VPTypeEntities.Source["entity"]>;
}

export const EntityFilter: m.ClosureComponent<EntityFilter> = ({
    attrs: { id = "id", pick, selected, entities, title, from },
}) => {
    const status = { busy: false },
        fromRepository = from == "repository";
    if (selected.length && !entities.length) {
        const { attached, path } = pick;
        $U.http[attached ? "document" : "collection"]({
            path,
            status,
            params: attached ? pick.params : { [id]: selected },
        })
            .get()
            .then((response: any) => {
                const items =
                    (attached ? response[attached] : response).filter?.((entity: any) =>
                        selected.includes(entity?.[id]),
                    ) || [];
                entities.push(...items);
            });
    }
    return {
        view: () => {
            const isBusy = status.busy;
            return (
                <div class="FormControl">
                    <span>{title}</span>
                    <div>
                        <table class="vp:w-full vp:[&_td]:pb-2">
                            <tbody>
                                {entities.map((entity, index) => (
                                    <tr>
                                        <td>
                                            {m(EntityProfile, {
                                                profile: {
                                                    mini: true,
                                                    border: true,
                                                    link: false,
                                                    alternate: fromRepository,
                                                },
                                                source: { from: pick.from || from, entity } as VPTypeEntities.Source,
                                            })}
                                        </td>
                                        <td class="vp:pl-2 vp:text-right">
                                            {m(FloatingPopper, {
                                                options: { mode: "tooltip", placement: "right" },
                                                anchor: (
                                                    <button
                                                        class="vp:btn vp:btn-square vp:text-xs vp:btn-ghost vp:btn-xs"
                                                        onclick={() => {
                                                            selected.splice(index, 1);
                                                            entities.splice(index, 1);
                                                        }}
                                                    >
                                                        <i class={$A.icons.ui.delete} />
                                                    </button>
                                                ),
                                                content: $L.l079,
                                            })}
                                        </td>
                                    </tr>
                                ))}
                            </tbody>
                        </table>
                    </div>
                    {fromRepository
                        ? /** Repository */
                          m(RepositoryPick, {
                              store: pick.store,
                              anchor: (
                                  <button class="vp:btn vp:w-full vp:btn-sm">
                                      <i class={$A.icons.ui.plus} />
                                      {$L.l118}
                                  </button>
                              ),
                              disable: (repository) => selected.includes(repository.id),
                              onclick: (repository, { isFoundation }) => {
                                  if (isFoundation) {
                                      entities.push(repository);
                                      selected.push(repository.id);
                                      return true;
                                  }
                              },
                              onPick: (_, close) => close(),
                          })
                        : /** Any Entity */
                          m(EntityPick, {
                              anchor: (
                                  <button class="vp:btn vp:w-full vp:btn-sm" disabled={isBusy}>
                                      <i class={isBusy ? $A.icons.ui.spinnerRing : $A.icons.ui.plus} />
                                      {$L.l118}
                                  </button>
                              ),
                              profiles: {
                                  floating: {
                                      border: true,
                                      link: false,
                                      onclick: (entity, close) => {
                                          entities.push(entity);
                                          selected.push(entity[id]);
                                          close?.();
                                      },
                                  },
                              },
                              disable: (entity) => selected.includes(entity[id]),
                              ...pick,
                          })}
                </div>
            );
        },
    };
};
