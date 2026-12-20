import { lazyPage } from "@core/lazyPage";
import type { ChunkInvestigation as ChunkInvestigationView } from "@modules/aichats/ChunkInvestigation";

/**
 * The investigation card draws an answer graph, which needs the chart and map scripts: they are downloaded when the
 * first card is shown, not with the chat screen. Tests draw it at once (import.meta.env.MODE is a build-time constant,
 * so the production bundle drops that branch).
 */
export const ChunkInvestigation: typeof ChunkInvestigationView =
    import.meta.env.MODE === "test"
        ? (await import("@modules/aichats/ChunkInvestigation")).ChunkInvestigation
        : (lazyPage(() => import("@modules/aichats/ChunkInvestigation").then((x) => x.ChunkInvestigation), true) as unknown as typeof ChunkInvestigationView);
