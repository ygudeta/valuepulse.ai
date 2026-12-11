/**
 * Helpers for Apache Ossie semantic-model YAML in the semantics editor (no Monaco or DOM here, so they are testable).
 */

export type OssieIssue = { path: string; message: string; severity: "error" | "warning" | string };

const indentOf = (line: string) => line.length - line.trimStart().length;
const meaningful = (line: string) => !!line.trim() && !line.trim().startsWith("#");
const escapeRe = (s: string) => s.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");

/**
 * The 1-based line of a validation issue's path (`datasets[0].metrics[1].expression.sql`, `line 12`, `$`) in the YAML.
 * Walks the block structure by indentation; when a step can't be followed (flow lists, JSON) it stops at the deepest
 * line found, so the marker is approximate but near.
 */
export function ossiePathLine(yaml: string, path: string): number {
    const lines = (yaml ?? "").split("\n");
    const direct = /^line\s+(\d+)/i.exec(path ?? "");
    if (direct) return Math.min(Math.max(1, Number(direct[1])), Math.max(1, lines.length));
    if (!path || path == "$") return 1;

    const tokens: Array<{ index: number } | { key: string }> = [...path.matchAll(/\[(\d+)\]|([^.[\]]+)/g)].map((x) =>
        x[1] != null ? { index: Number(x[1]) } : { key: x[2]! },
    );
    let from = 0,
        to = lines.length,
        parent = -1,
        parentIsKey = false,
        found = 0;

    /** the end of the block that starts at `start` with indent `indent` (next meaningful line at or left of it) */
    const blockEnd = (start: number, indent: number, dash: boolean) => {
        for (let n = start + 1; n < to; n++) {
            if (!meaningful(lines[n]!)) continue;
            const ind = indentOf(lines[n]!);
            if (ind < indent || (ind == indent && (dash || !/^\s*-(\s|$)/.test(lines[n]!)))) return n;
        }
        return to;
    };

    for (const t of tokens) {
        let hit = -1,
            hitIndent = Infinity;
        if ("key" in t) {
            const re = new RegExp(`^((?:\\s*-\\s+)*\\s*)(["']?)${escapeRe(t.key)}\\2\\s*:`);
            for (let n = from; n < to; n++) {
                const mm = re.exec(lines[n]!);
                if (!mm) continue;
                const ind = mm[1]!.length;
                if (ind > parent && ind < hitIndent) {
                    hit = n;
                    hitIndent = ind;
                }
            }
            if (hit < 0) break;
            found = hit;
            from = hit + 1;
            to = blockEnd(hit, hitIndent, false);
            parent = hitIndent;
            parentIsKey = true;
        } else {
            const items: number[] = [];
            let dashIndent = Infinity;
            for (let n = from; n < to; n++) {
                const mm = /^(\s*)-(\s|$)/.exec(lines[n]!);
                if (!mm) continue;
                const ind = mm[1]!.length;
                if (!(ind > parent || (parentIsKey && ind == parent))) continue;
                if (ind < dashIndent) {
                    dashIndent = ind;
                    items.length = 0;
                }
                if (ind == dashIndent) items.push(n);
            }
            const item = items[t.index];
            if (item == undefined) break;
            found = item;
            const next = items[t.index + 1];
            from = item;
            to = next ?? blockEnd(item, dashIndent, true);
            parent = dashIndent;
            parentIsKey = false;
        }
    }
    return found + 1;
}

/** A file name for the downloaded model: `airline-operations-360.ossie.yaml`. */
export function ossieFileName(name?: string | null): string {
    const stem = (name ?? "")
        .toLowerCase()
        .replace(/[^a-z0-9]+/g, "-")
        .replace(/^-+|-+$/g, "")
        .slice(0, 80);
    return `${stem || "semantic-model"}.ossie.yaml`;
}

/** Errors first, then warnings, each in document order. */
export function sortIssues(
    issues: Array<OssieIssue>,
    lineOf: (issue: OssieIssue) => number,
): Array<OssieIssue & { line: number }> {
    return (issues ?? [])
        .map((i) => ({ ...i, line: lineOf(i) }))
        .sort((a, b) => (a.severity == b.severity ? a.line - b.line : a.severity == "error" ? -1 : 1));
}
