import { describe, test, expect } from "vitest";
import { $U } from "@core/utilities";

describe("$U.text", () => {
    test("ellipsis leaves short strings unchanged", () => {
        expect($U.text.ellipsis("Hello", 10)).toBe("Hello");
    });

    test("ellipsis truncates long strings with suffix", () => {
        expect($U.text.ellipsis("This is a very long text", 10)).toBe("This is...");
    });

    test("supplant replaces token placeholders", () => {
        const result = $U.text.supplant("Hello %name%, welcome to %place%", {
            name: "Ada",
            place: "ValuePulse",
        });
        expect(result).toEqual(["Hello ", "Ada", ", welcome to ", "ValuePulse"]);
    });

    test("atLeastOneStartsWith is case-insensitive", () => {
        expect($U.text.atLeastOneStartsWith("HTTPS://API", "http")).toBe(true);
        expect($U.text.atLeastOneStartsWith("ftp://", "http", "https")).toBe(false);
    });

    test("atLeastOneEndsWith is case-insensitive", () => {
        expect($U.text.atLeastOneEndsWith("file.JSON", ".json")).toBe(true);
        expect($U.text.atLeastOneEndsWith("file.txt", ".json", ".csv")).toBe(false);
    });
});

describe("$U.number", () => {
    test("humanized abbreviates thousands", () => {
        expect($U.number.humanized(1500)).toBe("1.5K");
        expect($U.number.humanized(1_500_000)).toBe("1.5M");
    });

    test("humanized preserves non-numeric values when numberOnly", () => {
        expect($U.number.humanized("n/a", 1, true)).toBe("n/a");
    });

    test("fixed rounds to requested precision", () => {
        expect($U.number.fixed(1.2345, 2)).toBe(1.23);
    });

    test("mapToRange scales values linearly", () => {
        expect($U.number.mapToRange(5, 0, 10, 0, 100)).toBe(50);
        expect($U.number.mapToRange(3, 3, 3, 8, 64)).toBe(8);
    });
});

describe("$U.date", () => {
    test("safe returns valid date for parseable input", () => {
        const parsed = $U.date.safe("2024-02-29");
        expect(parsed.getFullYear()).toBe(2024);
    });

    test("safe falls back to now for invalid input", () => {
        const parsed = $U.date.safe("not-a-date");
        expect(parsed).toBeInstanceOf(Date);
        expect(Number.isNaN(parsed.getTime())).toBe(false);
    });

    test("local formats using configured preset", () => {
        const formatted = $U.date.local("2024-02-29", "short");
        expect(formatted).toContain("2024");
    });

    test("humanized returns relative time label", () => {
        const recent = new Date(Date.now() - 30_000).toISOString();
        expect($U.date.humanized(recent)).toBeTruthy();
    });

    test("duration picks largest unit", () => {
        // duration returns Mithril children (the number can be bold): read them as text
        const text = (ms: number) => ($U.date.duration(ms) as Array<unknown>).flat(Infinity).join("");
        expect(text(90_000)).toMatch(/minute/i);
        expect(text(3_700_000)).toMatch(/hour/i);
    });
});

describe("$U.color", () => {
    test("getRGB cycles through palette", () => {
        const store = { stop: 0 };
        const first = $U.color.getRGB(store);
        const second = $U.color.getRGB(store);
        expect(first).toMatch(/^rgb\(/);
        expect(second).toMatch(/^rgb\(/);
        expect(first).not.toBe(second);
    });

    test("rgbRawToHex converts comma-separated rgb", () => {
        expect($U.color.rgbRawToHex("255, 128, 0")).toBe("#FF8000");
    });

    test("hexToRgbRaw converts hex to raw rgb", () => {
        expect($U.color.hexToRgbRaw("#FF8000")).toBe("255, 128, 0");
    });
});

describe("$U.paginate", () => {
    test("returns empty pages when total is zero", () => {
        expect($U.paginate(0, 0, 10)).toEqual({ currentPage: 0, totalPages: 0, pages: [] });
    });

    test("computes current page from skip", () => {
        const result = $U.paginate(100, 20, 10);
        expect(result.currentPage).toBe(3);
        expect(result.totalPages).toBe(10);
        expect(result.pages.length).toBeGreaterThan(0);
    });

    test("caps current page at total pages", () => {
        const result = $U.paginate(25, 200, 10);
        expect(result.currentPage).toBe(3);
        expect(result.totalPages).toBe(3);
    });
});

describe("$U.imageSource", () => {
    test("returns undefined for empty source", () => {
        expect($U.imageSource(undefined)).toBeUndefined();
        expect($U.imageSource(null)).toBeUndefined();
    });

    test("passes through absolute URLs", () => {
        expect($U.imageSource("https://cdn.example.com/a.png")).toBe("https://cdn.example.com/a.png");
    });

    test("passes through known file extensions", () => {
        expect($U.imageSource("/assets/logo.svg")).toBe("/assets/logo.svg");
    });

    test("wraps base64 payload with data URI", () => {
        expect($U.imageSource("/9j/abc123")).toBe("data:image/jpeg;base64,/9j/abc123");
    });
});

describe("$U.data", () => {
    test("classifies tabular repository types", () => {
        expect($U.data.isTabular({ type: "table" } as any)).toBe(true);
        expect($U.data.isTabular({ type: "view" } as any)).toBe(true);
        expect($U.data.isTabular({ type: "database" } as any)).toBe(false);
    });

    test("classifies chart dashboard types", () => {
        expect($U.data.isChart("bar")).toBe(true);
        expect($U.data.isChart("pie")).toBe(true);
        expect($U.data.isChart("table" as any)).toBe(false);
    });

    test("exports tabular data to CSV", () => {
        const csv = $U.data.toCSV({
            columns: [{ name: "id" }, { name: "name" }],
            rows: [
                ["1", "Alpha"],
                ["2", "Beta \"Plus\""],
            ],
        } as any);
        expect(csv).toContain("id,name");
        expect(csv).toContain('"Beta ""Plus"""');
    });
});

describe("$U.menuOptions", () => {
    test("groups menu sections with separators", () => {
        const items = $U.menuOptions([[undefined, "first" as unknown as JSX.Element], ["second" as unknown as JSX.Element]]);
        expect(items.length).toBe(3);
    });
});
