import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { JobProfile } from "@modules/jobs/JobProfile";
import { AdminProfile } from "@modules/bo/AdminProfile";
import { UserProfile } from "@modules/users/UserProfile";
import { RoleProfile } from "@modules/roles/RoleProfile";
import { TimezoneProfile } from "@elements/TimezoneProfile";
import { CompanyProfile } from "@modules/bo/CompanyProfile";
import { BIBoardProfile } from "@modules/bi/BIBoardProfile";
import { QueryProfile } from "@modules/explorer/QueryProfile";
import { BIWidgetProfile } from "@modules/bi/BIWidgetProfile";
import { ThreadProfile } from "@modules/aichats/ThreadProfile";
import { AIModelProfile } from "@modules/aimodels/AIModelProfile";
import { ProductProfile } from "@modules/products/ProductProfile";
import { WorkflowProfile } from "@modules/workflows/WorkflowProfile";
import { PlatformProfile } from "@modules/connections/PlatformProfile";
import { DepartmentProfile } from "@modules/company/DepartmentProfile";
import { AIProviderProfile } from "@modules/aimodels/AIProviderProfile";
import { ConnectionProfile } from "@modules/connections/ConnectionProfile";
import { RepositoryProfile } from "@modules/repositories/RepositoryProfile";

interface EntityProfile {
    source: VPTypeEntities.Source;
    profile?: VPTypeEntities.Profile;
}

const profiles = {
    job: JobProfile,
    role: RoleProfile,
    admin: AdminProfile,
    user: UserProfile,
    query: QueryProfile,
    thread: ThreadProfile,
    biboard: BIBoardProfile,
    company: CompanyProfile,
    product: ProductProfile,
    aimodel: AIModelProfile,
    platform: PlatformProfile,
    workflow: WorkflowProfile,
    biwidget: BIWidgetProfile,
    timezone: TimezoneProfile,
    connection: ConnectionProfile,
    department: DepartmentProfile,
    repository: RepositoryProfile,
    aiprovider: AIProviderProfile,
};

export const EntityProfile: m.Component<EntityProfile> = {
    view: ({
        attrs: {
            profile,
            source: { from, entity },
        },
    }) =>
        from in profiles ? (
            m((profiles as any)[from], { profile, entity })
        ) : (
            <div>{$U.text.supplant($L.l646, { from })}</div>
        ),
};
