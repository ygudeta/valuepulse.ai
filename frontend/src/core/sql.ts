import "monaco-sql-languages/esm/all.contributions";

import EditorWorker from "monaco-editor/esm/vs/editor/editor.worker?worker";
import FlinkSQLWorker from "monaco-sql-languages/esm/languages/flink/flink.worker?worker";
import SparkSQLWorker from "monaco-sql-languages/esm/languages/spark/spark.worker?worker";
import HiveSQLWorker from "monaco-sql-languages/esm/languages/hive/hive.worker?worker";
import PGSQLWorker from "monaco-sql-languages/esm/languages/pgsql/pgsql.worker?worker";
import MySQLWorker from "monaco-sql-languages/esm/languages/mysql/mysql.worker?worker";
import TrinoSQLWorker from "monaco-sql-languages/esm/languages/trino/trino.worker?worker";
import ImpalaSQLWorker from "monaco-sql-languages/esm/languages/impala/impala.worker?worker";

import * as monaco from "monaco-editor";
import {
    LanguageIdEnum,
    EntityContextType,
    setupLanguageFeatures,
    type ICompletionItem,
    type Suggestions,
} from "monaco-sql-languages";
import { $L } from "./locales";

type RepoNode = VPTypeRepositories.RepositoryCompound;
type RepoDefinition = VPTypeRepositories.RepositoryDefinitionLight;
type RepoNodeType = VPTypeRepositories.RepositoryBase["type"];

interface ColumnInfo {
    name: string;
    type: string;
    parent: string;
}

interface SQLModelContext {
    repos: RepoNode[];
    colMap: Map<string, ColumnInfo[]>;
    dialect: LanguageIdEnum;
    /** the table's business measures (semantic layer): suggested first, inserted as their SQL */
    measures?: Array<BusinessMeasure>;
}

/** A defined measure: "total_customers" = COUNT(DISTINCT customer_id), with its label, description and synonyms */
export interface BusinessMeasure {
    name: string;
    label?: string;
    description?: string;
    expression: string;
    synonyms?: Array<string>;
    businessSource?: string | null;
}

/** measures as completion items, first in the list: typing "rev" offers Revenue and inserts SUM(...) AS revenue */
function measureItems(ctx: SQLModelContext, range: monaco.IRange): ICompletionItem[] {
    return (ctx.measures ?? [])
        .filter((m) => m.expression?.trim())
        .map((m) => {
            const title = m.label && m.label != m.name ? `${m.label} (${m.name})` : m.name;
            return {
                label: { label: title, description: m.expression } as any,
                kind: monaco.languages.CompletionItemKind.Function,
                detail: m.businessSource ? `Business definition · ${m.businessSource}` : "Measure",
                documentation: {
                    value: [m.description, "```sql\n" + `${m.expression} AS ${m.name}` + "\n```"]
                        .filter(Boolean)
                        .join("\n\n"),
                },
                insertText: `${m.expression} AS ${m.name}`,
                filterText: [m.name, m.label, ...(m.synonyms ?? [])].filter(Boolean).join(" "),
                sortText: " " + m.name.toLowerCase(),
                range,
            } as ICompletionItem;
        });
}

const modelContexts = new WeakMap<monaco.editor.ITextModel, SQLModelContext>();
const attachedModels = new Set<monaco.editor.ITextModel>();

let initialized = false;

const ALL_SQL_DIALECTS: LanguageIdEnum[] = [
    LanguageIdEnum.FLINK,
    LanguageIdEnum.HIVE,
    LanguageIdEnum.SPARK,
    LanguageIdEnum.PG,
    LanguageIdEnum.MYSQL,
    LanguageIdEnum.TRINO,
    LanguageIdEnum.IMPALA,
];

const COMPLETION_TRIGGERS = [" ", ",", ".", "\n", "\t"];
const PARSE_STUB = "vp_parse_stub";
const TABLE_REF_RE =
    /\b(?:FROM|(?:(?:LEFT|RIGHT|INNER|FULL|CROSS)\s+)?JOIN)\s+([a-zA-Z_][\w.]*(?:\.[a-zA-Z_][\w.]*)*)(?:\s+(?:AS\s+)?([a-zA-Z_][a-zA-Z0-9_]*))?/gi;
const TABLE_CLAUSE_STOP_RE = /\b(?:WHERE|GROUP\s+BY|HAVING|ORDER\s+BY|LIMIT|UNION|EXCEPT|INTERSECT)\b/i;
const COLUMN_CLAUSE_RE = /\b(?:WHERE|GROUP\s+BY|HAVING|ORDER\s+BY|ON)\b/i;

const pathEnd = (repo: VPTypeRepositories.RepositoryCompound) =>
    repo.path?.slice(repo.path?.lastIndexOf(".") + 1) || repo.name || "";

// ============================================================================
// WORKER SETUP
// ============================================================================

const g = globalThis as { MonacoEnvironment?: { getWorker: (_: string, label: string) => Worker } };
g.MonacoEnvironment = {
    getWorker(_: string, label: string) {
        switch (label) {
            case LanguageIdEnum.FLINK:
                return new FlinkSQLWorker();
            case LanguageIdEnum.HIVE:
                return new HiveSQLWorker();
            case LanguageIdEnum.SPARK:
                return new SparkSQLWorker();
            case LanguageIdEnum.PG:
                return new PGSQLWorker();
            case LanguageIdEnum.MYSQL:
                return new MySQLWorker();
            case LanguageIdEnum.TRINO:
                return new TrinoSQLWorker();
            case LanguageIdEnum.IMPALA:
                return new ImpalaSQLWorker();
            default:
                return new EditorWorker();
        }
    },
};

// ============================================================================
// CSS INJECTION
// ============================================================================

function injectHoverCSS(): void {
    if (typeof document === "undefined" || document.getElementById("sql-autocomplete-hover-css")) return;
    const style = document.createElement("style");
    style.id = "sql-autocomplete-hover-css";
    style.textContent = `
.monaco-editor .monaco-hover{border-radius:0!important;box-shadow:none!important;border:none!important;padding:0!important;max-width:420px!important;background:transparent!important}
.monaco-editor .monaco-resizable-hover{border-radius:10px!important;background:oklch(from var(--color-base-100) l c h/1)!important;border:1px solid oklch(from var(--color-base-content) l c h/.12)!important;box-shadow:0 8px 24px rgba(0,0,0,.12)!important;padding:0!important;min-width:240px!important;max-width:420px!important;overflow:hidden}
.monaco-editor .monaco-resizable-hover>.monaco-hover{border:none!important;background:transparent!important}
.monaco-editor .monaco-hover .hover-row{padding:0!important;margin:0!important}
.monaco-editor .monaco-hover .markdown-hover{padding:0!important;margin:0!important}
.monaco-editor .monaco-hover .markdown-hover .hover-contents{padding:10px 12px!important;margin:0!important;font-family:var(--font-robotoflex,system-ui,sans-serif)!important;font-size:12px!important;line-height:1.45!important;color:oklch(from var(--color-base-content) l c h/1)!important}
.monaco-editor .monaco-hover .markdown-hover .hover-contents table{border-collapse:collapse!important;width:100%!important;margin:0!important}
.monaco-editor .monaco-hover .markdown-hover .hover-contents thead{display:none!important}
.monaco-editor .monaco-hover .markdown-hover .hover-contents tbody td:first-child{font-size:10px!important;font-weight:600!important;letter-spacing:.05em!important;text-transform:uppercase!important;color:oklch(from var(--color-base-content) l c h/.45)!important;padding:5px 12px 5px 0!important;white-space:nowrap!important;vertical-align:top!important;width:1%!important;border:none!important;background:transparent!important}
.monaco-editor .monaco-hover .markdown-hover .hover-contents tbody td:last-child{padding:5px 0!important;vertical-align:top!important;border:none!important;background:transparent!important}
.monaco-editor .monaco-hover .markdown-hover .hover-contents tbody td code{font-family:ui-monospace,SFMono-Regular,Menlo,monospace!important;font-size:11px!important;color:oklch(from var(--color-base-content) l c h/.75)!important;background:transparent!important;padding:0!important;word-break:break-all!important}
.monaco-editor .monaco-hover .markdown-hover .hover-contents tbody tr:first-child td:last-child code{font-size:13px!important;font-weight:600!important;color:oklch(from var(--color-base-content) l c h/1)!important;background:oklch(from var(--color-base-content) l c h/.08)!important;padding:2px 6px!important;border-radius:4px!important}
.monaco-editor .monaco-hover .markdown-hover .hover-contents tbody tr:nth-child(2) td:last-child code{font-size:10px!important;font-weight:600!important;letter-spacing:.04em!important;text-transform:uppercase!important;color:oklch(from var(--color-primary) l c h/1)!important;background:oklch(from var(--color-primary) l c h/.12)!important;padding:2px 8px!important;border-radius:999px!important;word-break:normal!important}
.monaco-editor .monaco-hover .markdown-hover .hover-contents hr{border:none!important;border-top:1px solid oklch(from var(--color-base-content) l c h/.1)!important;margin:10px 0!important}`;
    document.head.appendChild(style);
}

function escapeMarkdownCell(value: string): string {
    return value.replace(/\\/g, "\\\\").replace(/`/g, "\\`").replace(/\|/g, "\\|").replace(/\n/g, " ");
}

function buildColumnHoverMarkdown(matches: ColumnInfo[]): string {
    return matches
        .map((m, i) => {
            const table = [
                "| | |",
                "|:--|:--|",
                `| ${$L.l255} | \`${escapeMarkdownCell(m.name)}\` |`,
                `| ${$L.l085} | \`${escapeMarkdownCell(m.type)}\` |`,
                `| ${$L.l108} | \`${escapeMarkdownCell(m.parent)}\` |`,
            ].join("\n");
            return i < matches.length - 1 ? `${table}\n\n---\n\n` : table;
        })
        .join("");
}

// ============================================================================
// MODEL CONTEXT
// ============================================================================

function bindModel(model: monaco.editor.ITextModel, repos: RepoNode[], dialect: LanguageIdEnum): void {
    const existing = modelContexts.get(model);
    if (existing) {
        existing.repos = repos;
        existing.colMap = buildColumnMap(repos);
        existing.dialect = dialect;
        return;
    }
    modelContexts.set(model, { repos, colMap: buildColumnMap(repos), dialect });
    attachedModels.add(model);
    model.onWillDispose(() => {
        modelContexts.delete(model);
        attachedModels.delete(model);
    });
}

function getContext(model: monaco.editor.ITextModel): SQLModelContext | undefined {
    return modelContexts.get(model);
}

// ============================================================================
// TREE TRAVERSAL
// ============================================================================

function findNode(nodes: RepoNode[], segments: string[]): RepoNode | null {
    if (segments.length === 0) return null;
    const [head, ...tail] = segments;
    const match = nodes.find((n) => pathEnd(n).toLowerCase() === head.toLowerCase());
    if (!match) {
        const fullPath = segments.join(".");
        let found: RepoNode | null = null;
        walkTree(nodes, (node) => {
            if (!found && node.path?.toLowerCase() === fullPath.toLowerCase()) found = node;
        });
        return found;
    }
    if (match.definitions) return match;
    if (tail.length === 0 || !match.items?.length) return match;
    return findNode(match.items, tail);
}

function walkTree(nodes: RepoNode[], callback: (node: RepoNode, path: string[]) => void, path: string[] = []): void {
    for (const node of nodes) {
        const currentPath = [...path, pathEnd(node)];
        callback(node, currentPath);
        if (node.items && !node.definitions) walkTree(node.items, callback, currentPath);
    }
}

function buildColumnMap(repos: RepoNode[]): Map<string, ColumnInfo[]> {
    const map = new Map<string, ColumnInfo[]>();
    walkTree(repos, (node, path) => {
        if (!node.definitions) return;
        for (const def of node.definitions) {
            const entry: ColumnInfo = { name: def.name, type: def.type, parent: path.join(".") };
            const list = map.get(def.name) ?? [];
            list.push(entry);
            map.set(def.name, list);
        }
    });
    return map;
}

// ============================================================================
// COMPLETION HELPERS
// ============================================================================

function getRange(model: monaco.editor.ITextModel, position: monaco.Position): monaco.IRange {
    const word = model.getWordUntilPosition(position);
    return {
        startLineNumber: position.lineNumber,
        startColumn: word.word != null ? word.startColumn : position.column,
        endLineNumber: position.lineNumber,
        endColumn: position.column,
    };
}

function makeItem(
    label: string,
    kind: monaco.languages.CompletionItemKind,
    detail: string,
    range: monaco.IRange,
    priority: "column" | "object" | "keyword" = "object",
): ICompletionItem {
    const rank = priority === "column" ? "0" : priority === "object" ? "1" : "2";
    return { label, kind, detail, insertText: label, sortText: rank + label.toLowerCase(), range };
}

function kindForType(type: string): monaco.languages.CompletionItemKind {
    switch (type) {
        case "datalake":
        case "warehouse":
        case "catalog":
        case "database":
            return monaco.languages.CompletionItemKind.Folder;
        case "schema":
            return monaco.languages.CompletionItemKind.Module;
        case "table":
            return monaco.languages.CompletionItemKind.Class;
        case "view":
            return monaco.languages.CompletionItemKind.Interface;
        case "procedure":
            return monaco.languages.CompletionItemKind.Method;
        default:
            return monaco.languages.CompletionItemKind.Text;
    }
}

/** Container nodes that may prefix a table reference in bound repository trees. */
function isFromNamespace(node: RepoNode): boolean {
    const t = node.type as RepoNodeType;
    return t === "catalog" || t === "database" || t === "schema" || t === "datalake" || t === "warehouse";
}

function matchesType(node: RepoNode, ctxType: string): boolean {
    const t = node.type as RepoNodeType;
    switch (ctxType) {
        case EntityContextType.CATALOG:
            return t === "catalog";
        case EntityContextType.DATABASE:
            return isFromNamespace(node);
        case EntityContextType.TABLE:
            return t === "table";
        case EntityContextType.VIEW:
            return t === "view";
        case EntityContextType.PROCEDURE:
            return t === "procedure";
        default:
            return false;
    }
}

function matchesSuggestionContext(node: RepoNode, ctxType: string, hasResolvedParent: boolean): boolean {
    if (hasResolvedParent || matchesType(node, ctxType)) return true;
    // Parser may expect TABLE/VIEW at the first FROM segment when the repo root is schema/catalog.
    if (ctxType === EntityContextType.TABLE || ctxType === EntityContextType.VIEW) return isFromNamespace(node);
    return false;
}

function addChildSuggestions(
    children: RepoNode[],
    ctxType: string,
    hasResolvedParent: boolean,
    range: monaco.IRange,
    items: ICompletionItem[],
    seen: Set<string>,
): void {
    for (const child of children) {
        const childPath = pathEnd(child);
        if (seen.has(childPath)) continue;
        if (!matchesSuggestionContext(child, ctxType, hasResolvedParent)) continue;
        const detail = child.path ? `${child.type} - ${child.path}` : child.type;
        items.push(makeItem(childPath, kindForType(child.type), detail, range, "object"));
        seen.add(childPath);
    }
}

function addColumnSuggestionsFromNode(
    node: RepoNode,
    range: monaco.IRange,
    items: ICompletionItem[],
    seen: Set<string>,
    tableShortName?: string,
): void {
    if (!node.definitions) return;
    const shortName = tableShortName ?? pathEnd(node);
    for (const def of node.definitions) {
        if (seen.has(def.name)) continue;
        items.push(
            makeItem(
                def.name,
                monaco.languages.CompletionItemKind.Field,
                `${def.type} (${shortName})`,
                range,
                "column",
            ),
        );
        seen.add(def.name);
    }
}

function addAllColumnSuggestions(
    repos: RepoNode[],
    range: monaco.IRange,
    items: ICompletionItem[],
    seen: Set<string>,
): void {
    walkTree(repos, (n, path) => {
        if (n.definitions) {
            addColumnSuggestionsFromNode(n, range, items, seen, path[path.length - 1]);
        }
    });
}

function getTextBeforeCursor(model: monaco.editor.ITextModel, position: monaco.Position): string {
    return model.getValueInRange({
        startLineNumber: 1,
        startColumn: 1,
        endLineNumber: position.lineNumber,
        endColumn: position.column,
    });
}

function getLineBeforeCursor(model: monaco.editor.ITextModel, position: monaco.Position): string {
    return model.getLineContent(position.lineNumber).slice(0, position.column - 1);
}

function getQualifiedPrefixAtPosition(model: monaco.editor.ITextModel, position: monaco.Position): string[] | null {
    const trimmed = model
        .getLineContent(position.lineNumber)
        .slice(0, position.column - 1)
        .trimEnd();
    if (!trimmed.endsWith(".")) return null;
    const match = trimmed.slice(0, -1).match(/([a-zA-Z_][a-zA-Z0-9_]*(?:\.[a-zA-Z_][a-zA-Z0-9_]*)*)$/);
    return match ? match[1].split(".") : null;
}

function isDotNavigationContext(model: monaco.editor.ITextModel, position: monaco.Position): boolean {
    return getQualifiedPrefixAtPosition(model, position) !== null;
}

function isInSelectListContext(model: monaco.editor.ITextModel, position: monaco.Position): boolean {
    const beforeCursor = getLineBeforeCursor(model, position).toUpperCase();
    const lineSelectIdx = beforeCursor.lastIndexOf("SELECT");
    if (lineSelectIdx !== -1 && !/\bFROM\b/.test(beforeCursor.slice(lineSelectIdx + 6))) return true;

    const text = getTextBeforeCursor(model, position).toUpperCase();
    const selectIdx = text.lastIndexOf("SELECT");
    return selectIdx !== -1 && !/\bFROM\b/.test(text.slice(selectIdx + 6));
}

function isInColumnSuggestionContext(model: monaco.editor.ITextModel, position: monaco.Position): boolean {
    if (isInSelectListContext(model, position)) return true;
    const text = getTextBeforeCursor(model, position).toUpperCase();
    return text.lastIndexOf("FROM") !== -1 && COLUMN_CLAUSE_RE.test(text);
}

interface TableAlias {
    node: RepoNode;
    label: string;
}

export type { TableAlias };

/** Binds whatever alias the user wrote in FROM/JOIN (not fixed names). */
function bindTableRef(
    map: Map<string, TableAlias>,
    tablePath: string,
    alias: string | undefined,
    repos: RepoNode[],
): void {
    const node = findNode(repos, tablePath.split("."));
    if (!node) return;
    const label = alias ?? pathEnd(node);
    map.set(label.toLowerCase(), { node, label });
}

function resolveAlias(map: Map<string, TableAlias>, key: string): TableAlias | undefined {
    return map.get(key.toLowerCase());
}

function buildAliasMap(sql: string, repos: RepoNode[]): Map<string, TableAlias> {
    const map = new Map<string, TableAlias>();
    TABLE_REF_RE.lastIndex = 0;
    let m: RegExpExecArray | null;
    while ((m = TABLE_REF_RE.exec(sql)) !== null) {
        bindTableRef(map, m[1], m[2], repos);
    }

    const fromSection = sql.match(
        /\bFROM\b([\s\S]*?)(?=\bWHERE\b|\bGROUP\s+BY\b|\bHAVING\b|\bORDER\s+BY\b|\bLIMIT\b|$)/i,
    )?.[1];
    if (fromSection) {
        const commaRe = /,\s*([a-zA-Z_][\w.]*(?:\.[a-zA-Z_][\w.]*)*)(?:\s+(?:AS\s+)?([a-zA-Z_][a-zA-Z0-9_]*))?/gi;
        while ((m = commaRe.exec(fromSection)) !== null) {
            bindTableRef(map, m[1], m[2], repos);
        }
    }

    return map;
}

function getPrimaryFromTable(model: monaco.editor.ITextModel, repos: RepoNode[]): RepoNode | null {
    const text = model.getValue();
    TABLE_REF_RE.lastIndex = 0;
    const match = TABLE_REF_RE.exec(text);
    if (match) return findNode(repos, match[1].split("."));
    const fallback = text.match(/\bFROM\s+([a-zA-Z_][\w.]*(?:\.[a-zA-Z_][\w.]*)*)/i);
    return fallback ? findNode(repos, fallback[1].split(".")) : null;
}

function getTableReferenceContext(model: monaco.editor.ITextModel, position: monaco.Position): string[] | null {
    const text = getTextBeforeCursor(model, position);
    const clauseRe = /\b(FROM|(?:(?:LEFT|RIGHT|INNER|FULL|CROSS)\s+)?JOIN)\s+/gi;
    let last: RegExpExecArray | null = null;
    let m: RegExpExecArray | null;
    while ((m = clauseRe.exec(text)) !== null) last = m;
    if (!last) return null;

    let fragment = text.slice(last.index + last[0].length).split(TABLE_CLAUSE_STOP_RE)[0];
    const segment = fragment.split(/[,;]/)[0]?.trim() ?? "";
    if (!segment) return [];

    const aliasMatch = segment.match(/^(.+?)\s+(?:AS\s+)?([a-zA-Z_][a-zA-Z0-9_]*)\s*$/i);
    if (aliasMatch) {
        const aliasWord = aliasMatch[2];
        const lineBefore = getLineBeforeCursor(model, position).trimEnd();
        if (new RegExp(`(?:AS\\s+)?${aliasWord}\\s*$`, "i").test(lineBefore)) return null;
        if (/\bON\b/i.test(fragment)) return null;
        return aliasMatch[1].trim().split(".");
    }

    if (/\bON\b/i.test(fragment)) return null;
    return segment.split(".");
}

function addFromClauseSuggestions(
    repos: RepoNode[],
    segments: string[],
    range: monaco.IRange,
    items: ICompletionItem[],
    seen: Set<string>,
): void {
    if (segments.length === 0) {
        addChildSuggestions(repos, EntityContextType.DATABASE, false, range, items, seen);
        return;
    }

    const node = findNode(repos, segments);
    if (node?.items?.length) {
        addChildSuggestions(node.items, EntityContextType.TABLE, true, range, items, seen);
        return;
    }

    const partial = segments[segments.length - 1];
    const parent = segments.length > 1 ? findNode(repos, segments.slice(0, -1)) : null;
    const pool = parent?.items ?? repos;

    for (const child of pool) {
        const childPath = pathEnd(child);
        if (seen.has(childPath) || !childPath.toLowerCase().startsWith(partial.toLowerCase())) continue;
        if (parent || matchesType(child, EntityContextType.DATABASE)) {
            const detail = child.path ? `${child.type} - ${child.path}` : child.type;
            items.push(makeItem(childPath, kindForType(child.type), detail, range, "object"));
            seen.add(childPath);
        }
    }
}

function addScopedColumnSuggestions(
    repos: RepoNode[],
    model: monaco.editor.ITextModel,
    range: monaco.IRange,
    items: ICompletionItem[],
    seen: Set<string>,
): void {
    const aliasMap = buildAliasMap(model.getValue(), repos);
    if (aliasMap.size > 0) {
        for (const { node, label } of aliasMap.values()) {
            if (node.definitions) addColumnSuggestionsFromNode(node, range, items, seen, label);
        }
        return;
    }

    const node = getPrimaryFromTable(model, repos);
    if (node?.definitions) {
        addColumnSuggestionsFromNode(node, range, items, seen);
    } else {
        addAllColumnSuggestions(repos, range, items, seen);
    }
}

function provideRepoCompletions(
    model: monaco.editor.ITextModel,
    position: monaco.Position,
    suggestions: Suggestions,
    ctx: SQLModelContext,
): ICompletionItem[] {
    const { repos } = ctx;
    const range = getRange(model, position);
    const items: ICompletionItem[] = [];
    const seen = new Set<string>();
    const keywordItems = (suggestions.keywords ?? []).map((kw) =>
        makeItem(kw, monaco.languages.CompletionItemKind.Keyword, "Keyword", range, "keyword"),
    );

    if (isDotNavigationContext(model, position)) {
        const dotPrefix = getQualifiedPrefixAtPosition(model, position)!;
        const node = findNode(repos, dotPrefix);
        if (node?.definitions) {
            addColumnSuggestionsFromNode(node, range, items, seen);
        } else if (node?.items?.length) {
            addChildSuggestions(node.items, EntityContextType.DATABASE, true, range, items, seen);
        } else {
            const aliasMap = buildAliasMap(model.getValue(), repos);
            const aliasKey = dotPrefix.length === 1 ? dotPrefix[0] : dotPrefix[dotPrefix.length - 1];
            const binding = resolveAlias(aliasMap, aliasKey);
            if (binding?.node.definitions)
                addColumnSuggestionsFromNode(binding.node, range, items, seen, binding.label);
        }
        return items;
    }

    let hasColumnContext = false;

    for (const syn of suggestions.syntax ?? []) {
        const raw = syn.wordRanges?.map((w) => w.text) ?? [];
        const segments = raw.length > 0 && raw[raw.length - 1] === "" ? raw.slice(0, -1) : raw;
        const node = findNode(repos, segments);
        const ctxType = syn.syntaxContextType;

        if (ctxType === EntityContextType.COLUMN) {
            hasColumnContext = true;
            addScopedColumnSuggestions(repos, model, range, items, seen);
        } else {
            addChildSuggestions(node?.items ?? repos, ctxType, node !== null, range, items, seen);
        }
    }

    if (!hasColumnContext && isInColumnSuggestionContext(model, position)) {
        addScopedColumnSuggestions(repos, model, range, items, seen);
        hasColumnContext = items.length > 0;
    }

    if (!hasColumnContext && items.length === 0) {
        const tableSegments = getTableReferenceContext(model, position);
        if (tableSegments !== null) addFromClauseSuggestions(repos, tableSegments, range, items, seen);
    }

    return items.length > 0 || hasColumnContext ? [...items, ...keywordItems] : keywordItems;
}

// ============================================================================
// PARSER WORKER (doCompletion only - never getAllEntities)
// ============================================================================

function preprocessSqlForParser(code: string): string {
    if (!code?.trim()) return code;
    let sql = code.replace(/\.(\s*)$/, `.${PARSE_STUB}$1`).replace(/,(\s*)$/, `, 1$1`);
    if (/\b(?:FROM|JOIN|INTO|UPDATE)\s+$/i.test(sql)) sql += PARSE_STUB;
    else if (/\bSELECT\s+(?:(?:DISTINCT|ALL)\s+)?$/i.test(sql)) sql += "1";
    if (!/;\s*$/.test(sql)) sql += ";";
    return sql;
}

interface SqlWorkerProxy {
    doCompletion: (code: string, position: monaco.IPosition) => Promise<Suggestions | null>;
}

const sqlWorkers = new Map<LanguageIdEnum, Promise<SqlWorkerProxy>>();

function bootSqlWorker(languageId: LanguageIdEnum): Promise<Worker> {
    const w = g.MonacoEnvironment!.getWorker("workerMain.js", languageId);
    return Promise.resolve(w).then((worker) => {
        worker.postMessage("ignore");
        worker.postMessage({ languageId });
        return worker;
    });
}

function getSqlWorker(languageId: LanguageIdEnum): Promise<SqlWorkerProxy> {
    let worker = sqlWorkers.get(languageId);
    if (!worker) {
        worker = monaco.editor
            .createWebWorker({ worker: bootSqlWorker(languageId) })
            .getProxy() as Promise<SqlWorkerProxy>;
        sqlWorkers.set(languageId, worker);
    }
    return worker;
}

async function fetchParserSuggestions(
    model: monaco.editor.ITextModel,
    position: monaco.Position,
    dialect: LanguageIdEnum,
): Promise<Suggestions> {
    try {
        const proxy = await getSqlWorker(dialect);
        return (
            (await proxy.doCompletion(preprocessSqlForParser(model.getValue()), position)) ?? {
                keywords: [],
                syntax: [],
            }
        );
    } catch {
        return { keywords: [], syntax: [] };
    }
}

function wrapCompletionItems(
    model: monaco.editor.ITextModel,
    position: monaco.Position,
    items: ICompletionItem[],
): monaco.languages.CompletionList {
    const wordInfo = model.getWordUntilPosition(position);
    const wordRange = new monaco.Range(
        position.lineNumber,
        wordInfo.startColumn,
        position.lineNumber,
        wordInfo.endColumn,
    );
    return {
        suggestions: items.map((item) => {
            const suggestion = {
                ...item,
                insertText: item.insertText ?? (typeof item.label === "string" ? item.label : item.label.label),
                range: item.range ?? wordRange,
            };
            return suggestion as monaco.languages.CompletionItem;
        }),
    };
}

// ============================================================================
// ONE-TIME INIT + LANGUAGE PROVIDERS
// ============================================================================

function initSQLAutocomplete(): void {
    if (initialized) return;
    initialized = true;

    injectHoverCSS();

    for (const dialect of ALL_SQL_DIALECTS) {
        setupLanguageFeatures(dialect, {
            completionItems: false,
            diagnostics: false,
            references: false,
            definitions: false,
        });

        monaco.languages.registerCompletionItemProvider(dialect, {
            triggerCharacters: COMPLETION_TRIGGERS,
            provideCompletionItems: async (model, position) => {
                const ctx = getContext(model);
                if (!ctx) return { suggestions: [] };

                const suggestions = isDotNavigationContext(model, position)
                    ? { keywords: [], syntax: [] }
                    : await fetchParserSuggestions(model, position, ctx.dialect);

                const items = provideRepoCompletions(model, position, suggestions, ctx);
                // business measures first (not after a dot: that is a table's columns)
                if (!isDotNavigationContext(model, position))
                    items.unshift(...measureItems(ctx, getRange(model, position)));
                return wrapCompletionItems(model, position, items);
            },
        });

        monaco.languages.registerHoverProvider(dialect, {
            provideHover(model, position) {
                const ctx = getContext(model);
                if (!ctx) return null;

                const word = model.getWordAtPosition(position);
                if (!word) return null;

                // a measure's name: what it means and how it is computed
                const measure = ctx.measures?.find((m) => m.name.toLowerCase() == word.word.toLowerCase());
                if (measure)
                    return {
                        contents: [
                            { value: `**${measure.label || measure.name}** · measure` },
                            ...(measure.description ? [{ value: measure.description }] : []),
                            { value: "```sql\n" + measure.expression + "\n```" },
                        ],
                        range: new monaco.Range(
                            position.lineNumber,
                            word.startColumn,
                            position.lineNumber,
                            word.endColumn,
                        ),
                    };
                const matches = ctx.colMap.get(word.word);
                if (!matches?.length) return null;

                return {
                    contents: [{ value: buildColumnHoverMarkdown(matches) }],
                    range: new monaco.Range(position.lineNumber, word.startColumn, position.lineNumber, word.endColumn),
                };
            },
        });
    }
}

// ============================================================================
// DIALECT MAPPER
// ============================================================================

function mapPlatformToDialect(platformKey?: string): LanguageIdEnum {
    if (!platformKey) return LanguageIdEnum.PG;
    const key = platformKey.toLowerCase().replace(/[\s-]/g, "");
    switch (key) {
        case "mysql":
        case "mariadb":
            return LanguageIdEnum.MYSQL;
        case "databricks":
        case "spark":
            return LanguageIdEnum.SPARK;
        case "hive":
            return LanguageIdEnum.HIVE;
        case "flink":
            return LanguageIdEnum.FLINK;
        case "trino":
        case "presto":
            return LanguageIdEnum.TRINO;
        case "impala":
            return LanguageIdEnum.IMPALA;
        case "snowflake":
            return LanguageIdEnum.SPARK;
        default:
            return LanguageIdEnum.PG;
    }
}

function getEditorLanguage(platformKey?: string): LanguageIdEnum {
    return mapPlatformToDialect(platformKey);
}

// ============================================================================
// PUBLIC API
// ============================================================================

/**
 * One-time page init: workers, CSS, language providers.
 * Repository data is per-model - use {@link createSQLModel} / {@link updateSQLModelRepos}.
 */
export function setupSQLAutocomplete(_repos?: RepoNode[], _platformKey?: string): void {
    initSQLAutocomplete();
}

/**
 * Create a SQL tab model with its own repository tree and dialect.
 * Attach to your shared editor with `instance.setModel(model)`.
 */
export function createSQLModel(
    initialValue = "",
    platformKey?: string,
    repos: RepoNode[] = [],
): monaco.editor.ITextModel {
    initSQLAutocomplete();
    const dialect = mapPlatformToDialect(platformKey);
    const model = monaco.editor.createModel(initialValue, dialect);
    bindModel(model, repos, dialect);
    return model;
}

/** Attach autocomplete context to an existing model. */
export function attachSQLModelAutocomplete(
    model: monaco.editor.ITextModel,
    repos: RepoNode[] = [],
    platformKey?: string,
): void {
    initSQLAutocomplete();
    bindModel(model, repos, mapPlatformToDialect(platformKey ?? model.getLanguageId()));
}

/** Update repository metadata for one model. */
export function updateSQLModelRepos(model: monaco.editor.ITextModel, repos: RepoNode[]): void {
    const ctx = getContext(model);
    if (!ctx) return;
    ctx.repos = repos ?? [];
    ctx.colMap = buildColumnMap(ctx.repos);
}

/** The table's business measures for one model (semantic layer). */
export function setSQLModelMeasures(model: monaco.editor.ITextModel, measures: Array<BusinessMeasure>): void {
    const ctx = getContext(model);
    if (ctx) ctx.measures = measures ?? [];
}

/** Update all models created via {@link createSQLModel}. */
export function updateSQLAutocompleteRepos(repos: RepoNode[]): void {
    for (const model of attachedModels) updateSQLModelRepos(model, repos);
}

export function setSQLModelLanguage(model: monaco.editor.ITextModel, platformKey?: string): void {
    const dialect = mapPlatformToDialect(platformKey);
    monaco.editor.setModelLanguage(model, dialect);
    const ctx = getContext(model);
    if (ctx) ctx.dialect = dialect;
}

export {
    LanguageIdEnum,
    findNode,
    walkTree,
    buildColumnMap,
    mapPlatformToDialect,
    getEditorLanguage,
    buildAliasMap,
    buildColumnHoverMarkdown,
};
export type { RepoNode, RepoDefinition, ColumnInfo, SQLModelContext };
