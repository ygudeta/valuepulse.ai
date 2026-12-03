import { describe, test, expect } from "vitest";
import { $U } from "@core/utilities";
import { applyValueColors, colorItems, valueColors } from "@modules/bi/BIEditColors";

const make = (): any => ({
    palette: "pulse",
    widgets: [
        { id: "a", series: [{ id: "s1", name: "Cancelled", color: "#111111" }, { id: "s2", name: "On time", color: "#222222" }] },
        { id: "b", series: [{ id: "s1", name: "Cancelled", color: "#333333" }] },
        { id: "c", series: [{ id: "s1", name: "Other thing", color: "#444444" }] },
    ],
});

describe("Edit colours", () => {
    test("a value's colour reaches every chart that shows it and is kept by the board", () => {
        const board = make();
        const touched = applyValueColors(board, { Cancelled: "#cf2845" }, []);
        expect(touched.map((w: any) => w.id)).toEqual(["a", "b"]);
        expect(board.widgets[0].series[0]).toMatchObject({ color: "#cf2845", custom: true });
        expect(board.widgets[1].series[0]).toMatchObject({ color: "#cf2845", custom: true });
        expect(board.widgets[2].series[0].color).toBe("#444444");
        expect(board.valueColors).toEqual({ Cancelled: "#cf2845" });
    });
    test("Reset gives values back to the automatic colours", () => {
        const board = make();
        applyValueColors(board, { Cancelled: "#cf2845", "On time": "#406113" }, []);
        applyValueColors(board, {}, ["Cancelled"]);
        expect(board.valueColors).toEqual({ "On time": "#406113" });
        expect(board.widgets[1].series[0].custom).toBe(false);
    });
    test("the colour store uses a value's colour before the palette slots", () => {
        const store: any = { stop: 0, palette: "pulse", fixed: valueColors({ valueColors: { Cancelled: "#cf2845" } } as any) };
        expect($U.color.getRGB(store, true, "cancelled")).toBe($U.color.hexToRgbRaw("#cf2845"));
        // an unassigned value still takes the palette's first slot
        expect($U.color.getRGB(store, true, "Delayed")).toBe($U.color.hexToRgbRaw($U.color.palette("pulse")[0]));
    });
    test("the dialog lists the chart's values in its colours order", () => {
        const items = colorItems({
            series: [{ id: "x", name: "a_b", color: "#1" }, { id: "y", name: "c", color: "#2" }],
            _temp: { series: ["y", "x"] },
            view: { dataset: { dimensions: [{ name: "a_b", displayName: "A B" }] } },
        });
        expect(items.map((i) => i.label)).toEqual(["c", "A B"]);
    });
});
