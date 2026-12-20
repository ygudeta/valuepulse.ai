import { lazyPage } from "@core/lazyPage";
import type { RepositoryLineage as RepositoryLineageView } from "@modules/repositories/RepositoryLineage";

/**
 * The lineage view needs the usage charts and the workspace code: they are downloaded when the view is first opened,
 * not with the screens that link to it. Tests draw it at once (import.meta.env.MODE is a build-time constant, so the
 * production bundle drops that branch).
 */
export const RepositoryLineage: typeof RepositoryLineageView =
    import.meta.env.MODE === "test"
        ? (await import("@modules/repositories/RepositoryLineage")).RepositoryLineage
        : (lazyPage(() => import("@modules/repositories/RepositoryLineage").then((x) => x.RepositoryLineage), true) as unknown as typeof RepositoryLineageView);
