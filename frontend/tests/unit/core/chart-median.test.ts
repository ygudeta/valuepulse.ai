import { describe, test, expect } from "vitest";
import { $U } from "@core/utilities";
import { displayAfter, displayBefore } from "@core/chartDisplay";

const monthly = (values: Array<number>) =>
    ({
        type: "line",
        dataset: {
            dimensions: [
                { name: "month", type: "time" },
                { name: "revenue", displayName: "Revenue" },
            ],
            source: values.map((v, i) => [`2026-${String(i + 1).padStart(2, "0")}-01`, v]),
        },
    }) as any;

const median = (values: Array<number>) => {
    const analytics = { median: true };
    const option = displayAfter(
        { yAxis: { type: "value" }, series: [{ type: "line", name: "Revenue" }] },
        displayBefore(monthly(values), { analytics }),
        { analytics },
        $U.number.formatted,
    );
    return option.series[0].markLine.data.find((d: any) => d.name == "Median").yAxis;
};

describe("median reference line", () => {
    test("an even count takes the mean of the two middle values", () => {
        expect(median([40, 10, 30, 20])).toBe(25);
    });
    test("an odd count takes the middle value", () => {
        expect(median([5, 1, 3])).toBe(3);
    });
});
