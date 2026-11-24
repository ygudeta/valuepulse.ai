import m from "mithril";
import { NoData } from "@elements/NoData";
import { SkeletonRecord } from "@elements/SkeletonRecord";
import { $A } from "@core/associatives";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { UserProfile } from "@modules/users/UserProfile";
import { EntityAvatar } from "@elements/EntityAvatar";

interface UserDetails {
    entity: VPTypeUsers.UserLight;
    state: VPTypeApp.ArchetypeState<VPTypeUsers.UserFull>;
    dialog: VPTypeApp.DialogAttributes;
}

export const UserDetails: m.ClosureComponent<UserDetails> = ({ attrs }) => {
    const { state, entity } = attrs;
    state.touched || state.get();
    return {
        view: () => {
            const user = state.data,
                counts = user?.counts;
            return !state.touched ? (
                m(SkeletonRecord)
            ) : !user ? (
                m(NoData, { state })
            ) : (
                <div class="UserDetails vp:sh-record-grid">
                    {m(EntityAvatar, {
                        src: entity.image,
                        symbol: $A.icons.ui.userDT,
                        sketch: true,
                    })}
                    <div class="vp:sh-row-info">
                        <small>{$L.l093}</small>
                        <p>{user.role?.name}</p>
                    </div>
                    <div class="vp:sh-row-info">
                        <small>{$L.l204}</small>
                        <p>{user.email}</p>
                    </div>
                    <div class="vp:sh-row-info">
                        <small>{$L.l139}</small>
                        <div class="vp:mt-1.5 vp:sh-info-table">
                            <table class="vp:table vp:table-xs">
                                <tbody>
                                    <tr>
                                        {/** Though the row span is 1, it is used for styling*/}
                                        <th rowspan="1" class="vp:text-ash">
                                            {$L.l037}
                                        </th>
                                        <td>{$L.l130}</td>
                                        <th>{counts?.users?.owner}</th>
                                    </tr>
                                    <tr>
                                        <th rowspan="2" class="vp:text-ash">
                                            {$L.l036}
                                        </th>
                                        <td>{$L.l130}</td>
                                        <th>{counts?.roles?.owner}</th>
                                    </tr>
                                    <tr>
                                        <td>{$L.l122}</td>
                                        <th>{counts?.roles?.member}</th>
                                    </tr>
                                    <tr>
                                        <th rowspan="3" class="vp:text-ash">
                                            {$L.l016}
                                        </th>
                                        <td>{$L.l130}</td>
                                        <th>{counts?.jobs?.owner}</th>
                                    </tr>
                                    <tr>
                                        <td>{$L.l131}</td>
                                        <th>{counts?.jobs?.assigned}</th>
                                    </tr>
                                    <tr>
                                        <td>{$L.l123}</td>
                                        <th>{counts?.jobs?.linked}</th>
                                    </tr>
                                    <tr>
                                        <th rowspan="3" class="vp:text-ash">
                                            {$L.l018}
                                        </th>
                                        <td>{$L.l130}</td>
                                        <th>{counts?.threads?.owner}</th>
                                    </tr>
                                    <tr>
                                        <td>{$L.l124}</td>
                                        <th>{counts?.threads?.helpers}</th>
                                    </tr>
                                    <tr>
                                        <td>{$L.l123}</td>
                                        <th>{counts?.threads?.linked}</th>
                                    </tr>
                                    <tr>
                                        <th rowspan="7" class="vp:border-b-0 vp:text-ash">
                                            {$L.l006}
                                        </th>
                                        <td>{$L.l130}</td>
                                        <th>{counts?.products?.owner}</th>
                                    </tr>
                                    <tr>
                                        <td>{$L.l125}</td>
                                        <th>{counts?.products?.requested}</th>
                                    </tr>
                                    <tr>
                                        <td>{$L.l126}</td>
                                        <th>{counts?.products?.approved}</th>
                                    </tr>
                                    <tr>
                                        <td>{$L.l127}</td>
                                        <th>{counts?.products?.rejected}</th>
                                    </tr>
                                    <tr>
                                        <td>{$L.l128}</td>
                                        <th>{counts?.products?.expired}</th>
                                    </tr>
                                    <tr>
                                        <td>{$L.l145}</td>
                                        <th>{counts?.products?.escalated}</th>
                                    </tr>
                                    <tr>
                                        <td>{$L.l123}</td>
                                        <th>{counts?.products?.linked}</th>
                                    </tr>
                                </tbody>
                            </table>
                        </div>
                    </div>
                    <div class="vp:sh-row-info">
                        <small>{$L.l089}</small>
                        <p>{$U.date.local(user.created)}</p>
                    </div>
                    <div class="vp:sh-row-info">
                        <small>{$L.l088}</small>
                        {m(UserProfile, { entity: user.owner, profile: { className: "vp:mt-1" } })}
                    </div>
                </div>
            );
        },
    };
};
