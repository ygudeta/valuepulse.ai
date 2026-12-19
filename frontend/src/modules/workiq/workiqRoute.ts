import m from "mithril";
import { $U } from "@core/utilities";

/**
 * The route of a file's screen. That screen reads its file once, when it is created, so it is keyed by the file's id:
 * going from a file to another one (Open drawing, Save a copy, Import) makes a new screen instead of keeping the old.
 */
export const workIqFileRoute = (module: m.ComponentTypes<any, any>, title = "") => ({
    ...$U.routes.resolve(module, title),
    render: (vnode: m.Vnode<any>) => [m(module, { ...vnode.attrs, key: vnode.attrs.id })],
});
