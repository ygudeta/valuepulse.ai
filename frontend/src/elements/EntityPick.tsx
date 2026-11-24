import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { ListSearch } from "@elements/ListSearch";
import { RequiredField } from "@elements/RequiredField";
import { FloatingPopper } from "@elements/FloatingPopper";
import { EntityProfile } from "@elements/EntityProfile";
import type { Placement } from "@floating-ui/dom";

export interface EntityPick<T = Record<string, any>> {
    path: string;
    from?: VPTypeEntities.Source["from"]; //Only used in the absense of "item"
    attached?: string; //Attached list name in document archetype
    params?: Record<string, any>; //Custom request params
    target?: Record<string, any>;
    field?: string;
    store?: Record<string, any>; //Cache to store state
    title?: string; //Used to determine it as a form
    description?: string; //Used to determine it as a form
    required?: boolean; //Linked with form
    placeholder?: m.Children; //Linked with form
    anchor?: m.Children | ((entities: Array<T>) => m.Children);
    item?: (entity: T, close: () => void) => m.Children; //Menu list item (used for custom nested floating)
    search?: boolean;
    arrow?: boolean;
    className?: string;
    placement?: Placement;
    hideOverflow?: boolean;
    active?: (entity: any, entry?: any) => boolean;
    disable?: (entity: any, entry?: any) => boolean;
    profiles?: {
        anchor?: VPTypeEntities.Profile<any>;
        floating?: VPTypeEntities.Profile<any>; //Only used in the absense of "item"
    };
}

export const EntityPick: m.ClosureComponent<EntityPick> = ({ attrs: { store, path, params, from, attached } }) => {
    let state = null as unknown as VPTypeApp.ArchetypeState<any, true>;
    const status = { busy: false };
    if (store && store._$cache$_) {
        state = store._$cache$_;
    } else {
        const archetype = $U.http[attached ? "document" : "collection"]({ path, status, params });
        (state as any) = store ? (store._$cache$_ = archetype) : archetype;
    }
    return {
        view: ({
            attrs: {
                target = {},
                field = "",
                placement = "bottom-end",
                placeholder = $L.l082,
                search = true,
                profiles = { anchor: {}, floating: {} },
                item,
                className,
                anchor,
                title,
                required,
                arrow,
                description,
                hideOverflow,
                active,
                disable,
            },
        }) => {
            const entry = target[field],
                isForm = description || title;
            profiles.floating = profiles.floating ?? {};
            profiles.floating.link = false;
            profiles.floating.tooltip = profiles.floating.tooltip ?? "left";
            if (isForm) {
                profiles.anchor = profiles.anchor ?? {};
                profiles.anchor.tooltip = false;
                profiles.anchor.link = false;
                profiles.floating.onclick ||
                    (profiles.floating.onclick = (entity, close) => ((target[field] = entity), close?.()));
                active ||
                    (active = (entity, entry) =>
                        entry
                            ? "id" in entity
                                ? entity.id == entry.id
                                : "key" in entity
                                  ? entity.key === entry.key
                                  : false
                            : false);
            }
            const entities = (attached ? state.data?.[attached as any] : state.data) as [],
                selector = m(FloatingPopper, {
                    options: { arrow, placement, hideOverflow },
                    anchor:
                        /** Three types of anchors */
                        typeof anchor == "function"
                            ? anchor(entities) //Function
                            : anchor || ( //Children
                                  <button //Fallback
                                      class={
                                          isForm
                                              ? "vp:btn vp:h-auto vp:px-2.5 vp:py-1.75 vp:text-left vp:font-normal"
                                              : className
                                      }
                                  >
                                      {entry && from
                                          ? m(EntityProfile, {
                                                profile: profiles?.anchor,
                                                source: { from, entity: entry },
                                            })
                                          : placeholder}
                                      <i class={`${$A.icons.ui.menuDown} vp:ml-auto`} />
                                  </button>
                              ),
                    content: (close) => (
                        <div
                            class="EntityPick"
                            oncreate={() => {
                                if (entities?.length) return;
                                $U.http.ensure(state, { drop: true });
                            }}
                        >
                            {search && state.touched && !attached && (
                                <div data-entitypick-search>
                                    {m(ListSearch, { state, mode: "virtual", className: "vp:input-sm!" })}
                                </div>
                            )}
                            {!entities?.length ? (
                                state.touched ? (
                                    m(NoData, {
                                        state,
                                        className: "vp:max-w-64! vp:pb-6! vp:pt-5 vp:text-sm vp:[&_i]:text-6xl!",
                                    })
                                ) : (
                                    <div class="vp:sh-ring-pulse">
                                        <i class={$A.icons.ui.spinnerPulse} />
                                        <p>{$L.l135}</p>
                                    </div>
                                )
                            ) : (
                                <ul class="vp:sh-menu">
                                    {entities.map((entity) => {
                                        !item && profiles?.floating && (profiles.floating.close = close);
                                        return (
                                            <li
                                                class={disable?.(entity, entry) ? "vp:menu-disabled" : undefined}
                                                data-menu-active-item={active?.(entity, entry)}
                                            >
                                                {item
                                                    ? item(entity, close)
                                                    : from
                                                      ? m(EntityProfile, {
                                                            profile: profiles.floating,
                                                            source: { from, entity },
                                                        })
                                                      : null}
                                            </li>
                                        );
                                    })}
                                </ul>
                            )}
                        </div>
                    ),
                });

            return isForm ? (
                <div class={`FormControl ${className || ""}`.trim()}>
                    {title && (
                        <span>
                            {title} {required && m(RequiredField)}
                        </span>
                    )}
                    {selector}
                    {description && <small class="vp:text-xs vp:opacity-60">{description}</small>}
                </div>
            ) : (
                selector
            );
        },
    };
};
