import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { figureText } from "@modules/repositories/figureText";
import { $A } from "@core/associatives";
import { EntityAvatar } from "@elements/EntityAvatar";
import { FloatingPopper } from "@elements/FloatingPopper";
import { ProductCounts } from "@modules/products/ProductCounts";
import { ProductRecords } from "@modules/products/ProductRecords";
import { ProductCondition } from "@modules/products/ProductCondition";

interface ProductProfile {
    entity: VPTypeProducts.CompoundLight;
    profile?: VPTypeEntities.Profile;
}

export const ProductProfile: m.Component<ProductProfile> = {
    view: ({
        attrs: {
            entity,
            profile: {
                sub,
                mini,
                tooltip = "right",
                className = "",
                link = true,
                avatar = true,
                text = true,
                border = true,
                small,
                alternate,
                host,
                bold,
                truncate,
                callbacks,
                arrow,
                extended,
                close,
                onclick,
            } = {} as VPTypeEntities.Profile,
        },
    }) => {
        const { name, kit, department, note, symbol, color } = entity,
            noToolip = tooltip === false,
            isKit360 = kit == "360",
            repositoryTypeLabel = $A.safe.label("repository", isKit360 ? "360" : entity?.repository?.type),
            canLink = link && $U.auth.can($A.permissions.productDetailsRead, $A.scopes.products, entity);
        return m(FloatingPopper, {
            options: { mode: "tooltip", placement: noToolip ? undefined : tooltip },
            anchor: (
                <a
                    class={`vp:sh-row-profile ${arrow ? "vp:sh-menu-arrow" : ""} ${className}`.trim()}
                    data-entity-host={host}
                    data-entity-truncate={truncate}
                    data-entity-small={small}
                    data-entity-mini={mini}
                    data-entity-link={canLink}
                    data-entity-extended={extended}
                    onclick={
                        (canLink || onclick) &&
                        ((event: PointerEvent) => {
                            onclick?.(entity, close, event);
                            canLink &&
                                $U.dialog.open(ProductRecords, {
                                    entity,
                                    tab: "details",
                                    callbacks,
                                });
                        })
                    }
                >
                    {avatar &&
                        m(EntityAvatar, {
                            color: color || department?.color,
                            symbol: symbol || department?.symbol,
                            border,
                        })}
                    {text && (
                        <div>
                            <p>
                                <span class={bold ? "vp:font-semibold" : undefined}>{name}</span>
                                {noToolip || <i class={$A.icons.ui.info} />}
                            </p>
                            {mini || (
                                <small>
                                    {sub ||
                                        (alternate
                                            ? `${repositoryTypeLabel} - ${entity.kit == "360" ? $L.l492 : $L.l159}`
                                            : `${department ? department?.name + " - " : ""}${repositoryTypeLabel}`)}
                                </small>
                            )}
                            {extended && (
                                <div data-entity-extra>
                                    <small>{note}</small>
                                    <div data-entity-stats>
                                        {/* Product Condition */}
                                        {m(ProductCondition, { entity })}
                                        {/** Product Counts */}
                                        {m(ProductCounts, { entity })}
                                        {/** Department */}
                                        <span>
                                            {<i class={department?.symbol || $A.icons.ui.pulseDT} />}
                                            {department?.name}
                                        </span>
                                    </div>
                                </div>
                            )}
                        </div>
                    )}
                </a>
            ),
            content: noToolip ? undefined : (
                <div class="vp:max-w-64! vp:p-3!">
                    <b>
                        {name}
                        <small>{$L.l175}</small>
                    </b>
                    <small>
                        {department && <b>{department.name}</b>}
                        {note && <small>{$U.text.ellipsis(note, 220)}</small>}
                    </small>
                    <span>
                        <small>
                            <b>
                                {repositoryTypeLabel}
                                {isKit360 || ` - ${entity.connection?.platform?.label}`}
                            </b>
                        </small>
                        <b>
                            {isKit360 ? $U.number.humanized(entity?.assets?.length) : figureText(entity?.repository?.figure?.value)}
                        </b>{" "}
                        {$A.safe.label("figure", isKit360 ? "assets" : entity?.repository?.figure?.label)}
                    </span>
                </div>
            ),
        });
    },
};
