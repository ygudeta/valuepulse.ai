import m from "mithril";

/** Access risk moved into Access management (/access/risk); old /governance links land there. */
export const GovernancePage: m.Component = {
    oninit: () => m.route.set("/access/risk", {}, { replace: true }),
    view: () => m("div.GovernanceRedirect", { "aria-busy": "true" }),
};
