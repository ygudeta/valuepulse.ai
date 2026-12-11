import m from "mithril";
import { $U } from "@core/utilities";
import { figureText } from "@modules/repositories/figureText";
import { $A } from "@core/associatives";
import { EntityAvatar } from "@elements/EntityAvatar";
import { FloatingPopper } from "@elements/FloatingPopper";
import { RepositoryRecords } from "@modules/repositories/RepositoryRecords";

interface RepositoryProfile {
    entity: VPTypeRepositories.RepositoryCompound;
    profile?: VPTypeEntities.Profile;
}

export const RepositoryProfile: m.Component<RepositoryProfile> = {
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
                callbacks,
                small,
                alternate,
                bold,
                truncate,
                arrow,
                extended,
                close,
                onclick,
            } = {} as VPTypeEntities.Profile,
        },
    }) => {
        const { name, platform, type, path, note, figure } = entity,
            childrenEntities = entity.definitions || entity.items,
            childrenLimit = 7,
            noToolip = tooltip === false,
            repositoryTypeLabel = $A.safe.label("repository", type),
            repositoryFigure = (
                <>
                    <b>{figureText(figure?.value)}</b> {$A.safe.label("figure", figure?.label)}
                </>
            ),
            alternateLabel = alternate ? repositoryTypeLabel : platform?.label,
            canLink = link && $U.auth.can($A.permissions.repositoryDetailsRead, $A.scopes.repositories, entity);
        return m(FloatingPopper, {
            options: { mode: "tooltip", placement: noToolip ? undefined : tooltip },
            anchor: (
                <a
                    class={`vp:sh-row-profile ${arrow ? "vp:sh-menu-arrow" : ""} ${className}`.trim()}
                    data-entity-truncate={truncate}
                    data-entity-small={small}
                    data-entity-mini={mini}
                    data-entity-link={canLink}
                    data-entity-extended={extended}
                    onclick={
                        (canLink || onclick) &&
                        ((event: PointerEvent) => {
                            onclick?.(entity, close, event);
                            canLink && $U.dialog.open(RepositoryRecords, { entity, tab: "details", callbacks });
                        })
                    }
                >
                    {avatar &&
                        m(EntityAvatar, {
                            src: alternate ? platform?.image : undefined,
                            color: `var(${$A.safe.color("repository", type)});`,
                            symbol: $A.safe.icon("repository", type, $A.icons.ui.archive),
                            border: alternate ? false : border,
                        })}
                    {text && (
                        <div>
                            <p>
                                <span class={bold ? "vp:font-semibold" : undefined}>{name}</span>
                                {noToolip || <i class={$A.icons.ui.info} />}
                            </p>
                            {mini ||
                                (sub ? (
                                    <small>{sub}</small>
                                ) : (
                                    <small>
                                        {repositoryFigure}
                                        {alternateLabel ? " - " + alternateLabel : ""}
                                    </small>
                                ))}
                            {extended && (
                                <div data-entity-extra>
                                    <small>{note}</small>
                                    <div data-entity-badges>
                                        {/** Children Entities */}
                                        {childrenEntities?.slice(0, childrenLimit).map(({ name }) => (
                                            <span class="vp:sh-status-badge" style="--color: var(--color-ash);">
                                                {name}
                                            </span>
                                        ))}
                                        {/** Remaining Count */}
                                        {(childrenEntities?.length || 0) > childrenLimit && (
                                            <span class="vp:sh-status-badge" style="--color: var(--color-ash);">
                                                {childrenEntities?.slice(childrenLimit).length}+
                                            </span>
                                        )}
                                    </div>
                                </div>
                            )}
                        </div>
                    )}
                </a>
            ),
            content: noToolip ? undefined : (
                <div class="vp:max-w-72! vp:p-3!">
                    <b>
                        {name}
                        <small class="vp:break-all">{path}</small>
                    </b>
                    {note && <small>{$U.text.ellipsis(note, 220)}</small>}
                    <span>
                        <small>{`${repositoryTypeLabel}${platform?.label ? " - " + platform?.label : ""}`}</small>
                        {repositoryFigure}
                    </span>
                </div>
            ),
        });
    },
};
