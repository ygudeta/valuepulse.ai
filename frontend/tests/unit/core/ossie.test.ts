import { describe, test, expect } from "vitest";
import { ossiePathLine, ossieFileName, sortIssues } from "@core/ossie";

const yaml = [
    "version: 0.3.0.dev0", //                1
    "name: Airline Operations 360", //       2
    "datasets:", //                          3
    "  - name: flights", //                  4
    "    source: airline.ops.flights", //    5
    "    primary_key: [flight_id]", //       6
    "    fields:", //                        7
    "      - name: flight_id", //            8
    "        expression:", //                9
    "          sql: flight_id", //           10
    "      - name: dep_delay", //            11
    "        expression:", //                12
    "          sql: dep_delay", //           13
    "    metrics:", //                       14
    "      - name: avg_delay", //            15
    "        expression:", //                16
    "          sql: AVG(dep_delay)", //      17
    "  - name: carriers", //                 18
    "    source: airline.ref.carriers", //   19
    "    fields:", //                        20
    "      - name: code", //                 21
    "        expression:", //                22
    "          sql: code", //                23
    "relationships:", //                     24
    "- name: flights_to_carriers", //        25
    "  from: flights", //                    26
    "  to: carriers", //                     27
].join("\n");

describe("ossiePathLine", () => {
    test("follows datasets, fields and metrics by index", () => {
        expect(ossiePathLine(yaml, "datasets[0].metrics[0].expression.sql")).toBe(17);
        expect(ossiePathLine(yaml, "datasets[0].fields[1].name")).toBe(11);
        expect(ossiePathLine(yaml, "datasets[0].fields[1].expression")).toBe(12);
        expect(ossiePathLine(yaml, "datasets[1].fields[0].expression.sql")).toBe(23);
        expect(ossiePathLine(yaml, "datasets[1].source")).toBe(19);
    });

    test("handles lists at the key's own indent and root keys", () => {
        expect(ossiePathLine(yaml, "relationships[0].to")).toBe(27);
        expect(ossiePathLine(yaml, "name")).toBe(2);
        expect(ossiePathLine(yaml, "datasets")).toBe(3);
    });

    test("falls back to the deepest line it could follow", () => {
        expect(ossiePathLine(yaml, "datasets[0].primary_key[0]")).toBe(6);
        expect(ossiePathLine(yaml, "datasets[5].name")).toBe(3);
        expect(ossiePathLine(yaml, "$")).toBe(1);
        expect(ossiePathLine(yaml, "line 9")).toBe(9);
        expect(ossiePathLine(yaml, "line 999")).toBe(27);
    });
});

describe("ossie helpers", () => {
    test("file name", () => {
        expect(ossieFileName("Airline Operations 360")).toBe("airline-operations-360.ossie.yaml");
        expect(ossieFileName("")).toBe("semantic-model.ossie.yaml");
    });

    test("issues sort errors first, then by line", () => {
        const sorted = sortIssues(
            [
                { path: "datasets[1].source", message: "w", severity: "warning" },
                { path: "datasets[0].fields[1].name", message: "e2", severity: "error" },
                { path: "name", message: "e1", severity: "error" },
            ],
            (i) => ossiePathLine(yaml, i.path),
        );
        expect(sorted.map((i) => i.message)).toEqual(["e1", "e2", "w"]);
        expect(sorted[0]!.line).toBe(2);
    });
});
