import { lazyPage } from "@core/lazyPage";
import type { ProductOntology as ProductOntologyView } from "@modules/products/ProductOntology";

/**
 * The ontology view draws a graph and an investigation map, which need the chart and map scripts: they are downloaded
 * when the view is first opened, not with the screens that link to it. Tests draw it at once (import.meta.env.MODE is a
 * build-time constant, so the production bundle drops that branch).
 */
export const ProductOntology: typeof ProductOntologyView =
    import.meta.env.MODE === "test"
        ? (await import("@modules/products/ProductOntology")).ProductOntology
        : (lazyPage(() => import("@modules/products/ProductOntology").then((x) => x.ProductOntology), true) as unknown as typeof ProductOntologyView);
