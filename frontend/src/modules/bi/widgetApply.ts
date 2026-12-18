/**
 * What the editor's Apply has to do. The server rewrites a widget's query on every update, from its title when it has
 * no fields (an answer pinned to a board), so a rename, number format or colour must not reach it: they are already
 * on the card and travel with Save.
 */
type DataInputs = { semantic: string; fields: string };

const applied = new WeakMap<object, DataInputs>();

const inputs = (widget: any): DataInputs => ({
    semantic: widget.semantic ?? "",
    fields: JSON.stringify([
        widget.type,
        ["x", "y", "single"].map((slot) =>
            (widget.metrics?.[slot] ?? []).map((f: any) => (typeof f == "string" ? [f] : [f?.id, f?.expression])),
        ),
        widget.instruction?.trim() ?? "",
        widget.display?.map?.layer ?? "",
    ]),
});

/** Remember what the widget's data was built from. Only the first call counts, unless the server has just answered. */
export const rememberApplied = (widget: object, answered = false) => {
    (answered || !applied.has(widget)) && applied.set(widget, inputs(widget));
};

export const needsQuery = (widget: any, updateQuery?: boolean) => {
    const before = applied.get(widget);
    if (updateQuery || widget._temp?.new || !before) return true;
    const now = inputs(widget);
    // a dataset the editor filled in by itself (there was none) is not a change the user made
    return now.fields != before.fields || (!!before.semantic && now.semantic != before.semantic);
};

/** A re-run returns a fresh KPI option: keep the icon and colour the card had, unless the AI was asked for a change. */
export const keepKpiLook = (before: any, response: any, instruction?: string) => {
    if (instruction?.trim() || before?.type != "kpi" || response?.type != "kpi" || !response.option) return response;
    const { symbol, color } = before.option ?? {};
    symbol && (response.option.symbol = symbol);
    // a chart's option holds a list of colours, which a KPI card can't use
    typeof color == "string" && color && (response.option.color = color);
    return response;
};
