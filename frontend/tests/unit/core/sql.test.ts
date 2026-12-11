import { describe, test, expect, vi } from "vitest";

vi.mock("monaco-editor/esm/vs/editor/editor.worker?worker", () => ({ default: class EditorWorker {} }));
vi.mock("monaco-sql-languages/esm/languages/flink/flink.worker?worker", () => ({ default: class FlinkWorker {} }));
vi.mock("monaco-sql-languages/esm/languages/spark/spark.worker?worker", () => ({ default: class SparkWorker {} }));
vi.mock("monaco-sql-languages/esm/languages/hive/hive.worker?worker", () => ({ default: class HiveWorker {} }));
vi.mock("monaco-sql-languages/esm/languages/pgsql/pgsql.worker?worker", () => ({ default: class PGWorker {} }));
vi.mock("monaco-sql-languages/esm/languages/mysql/mysql.worker?worker", () => ({ default: class MySQLWorker {} }));
vi.mock("monaco-sql-languages/esm/languages/trino/trino.worker?worker", () => ({ default: class TrinoWorker {} }));
vi.mock("monaco-sql-languages/esm/languages/impala/impala.worker?worker", () => ({ default: class ImpalaWorker {} }));
vi.mock("monaco-sql-languages/esm/all.contributions", () => ({}));

import { LanguageIdEnum, findNode, walkTree, buildColumnMap, mapPlatformToDialect, buildAliasMap, buildColumnHoverMarkdown } from "@core/sql";

const repoTree = [
    {
        id: "db1",
        name: "analytics",
        type: "database",
        path: "repo.analytics",
        items: [
            {
                id: "sch1",
                name: "public",
                type: "schema",
                path: "repo.analytics.public",
                items: [
                    {
                        id: "tbl1",
                        name: "orders",
                        type: "table",
                        path: "repo.analytics.public.orders",
                        definitions: [
                            { name: "id", type: "int" },
                            { name: "amount", type: "decimal" },
                        ],
                    },
                ],
            },
        ],
    },
] as VPTypeRepositories.RepositoryCompound[];

/** Top-level schema with nested tables (asset-style repository shape). */
const schemaRootTree = [
    {
        type: "schema",
        name: "operational",
        path: "operational",
        items: [
            {
                type: "table",
                name: "accounts",
                path: "operational.accounts",
                definitions: [{ name: "account_id", type: "int" }],
            },
        ],
    },
] as VPTypeRepositories.RepositoryCompound[];

/** Database → schema → tables (warehouse-style repository shape). */
const joinTree = [
    {
        type: "database",
        name: "warehouse",
        path: "warehouse",
        items: [
            {
                type: "schema",
                name: "reporting",
                path: "reporting",
                items: [
                    {
                        type: "table",
                        name: "orders",
                        path: "warehouse.reporting.orders",
                        definitions: [
                            { name: "order_id", type: "int" },
                            { name: "customer_id", type: "int" },
                        ],
                    },
                    {
                        type: "table",
                        name: "customers",
                        path: "warehouse.reporting.customers",
                        definitions: [
                            { name: "customer_id", type: "int" },
                            { name: "display_name", type: "varchar" },
                        ],
                    },
                ],
            },
        ],
    },
] as VPTypeRepositories.RepositoryCompound[];

describe("SQL helpers", () => {
    test("mapPlatformToDialect maps vendor keys", () => {
        expect(mapPlatformToDialect("mysql")).toBe(LanguageIdEnum.MYSQL);
        expect(mapPlatformToDialect("databricks")).toBe(LanguageIdEnum.SPARK);
        expect(mapPlatformToDialect("snowflake")).toBe(LanguageIdEnum.SPARK);
        expect(mapPlatformToDialect("unknown")).toBe(LanguageIdEnum.PG);
    });

    test("findNode walks nested repository tree", () => {
        const node = findNode(repoTree, ["analytics", "public", "orders"]);
        expect(node?.type).toBe("table");
        expect(node?.name).toBe("orders");
    });

    test("walkTree visits every node", () => {
        const names: string[] = [];
        walkTree(repoTree, (node) => names.push(node.name));
        expect(names).toEqual(["analytics", "public", "orders"]);
    });

    test("buildColumnMap indexes columns by name", () => {
        const map = buildColumnMap(repoTree);
        expect(map.get("id")?.[0]).toMatchObject({ name: "id", type: "int" });
        expect(map.get("amount")?.[0].parent).toContain("orders");
    });

    test("findNode resolves top-level schema and nested table paths", () => {
        expect(schemaRootTree[0]?.type).toBe("schema");
        expect(findNode(schemaRootTree, ["operational"])?.type).toBe("schema");
        expect(findNode(schemaRootTree, ["operational", "accounts"])?.type).toBe("table");
    });

    test("buildAliasMap resolves qualified paths and user-defined join aliases", () => {
        const orders = findNode(joinTree, ["warehouse", "reporting", "orders"])!;
        const customers = findNode(joinTree, ["warehouse", "reporting", "customers"])!;
        const orderAlias = "order_src";
        const customerAlias = "customer_src";

        const sql = [
            `SELECT ${orderAlias}.order_id, ${customerAlias}.display_name`,
            `FROM ${orders.path} ${orderAlias}`,
            `LEFT JOIN ${customers.path} ${customerAlias} ON ${orderAlias}.customer_id = ${customerAlias}.customer_id`,
        ].join("\n");

        const aliases = buildAliasMap(sql, joinTree);
        expect(aliases.get(orderAlias)?.node).toBe(orders);
        expect(aliases.get(customerAlias)?.node).toBe(customers);
        expect(aliases.get(orderAlias)?.label).toBe(orderAlias);
    });

    test("buildAliasMap supports arbitrary aliases on simple queries", () => {
        const repos = [
            {
                type: "table",
                name: "supplier",
                path: "supplier",
                definitions: [
                    { name: "supplier_id", type: "int" },
                    { name: "is_active", type: "boolean" },
                ],
            },
        ] as VPTypeRepositories.RepositoryCompound[];
        const tableAlias = "supplier_dim";
        const sql = `SELECT COUNT(DISTINCT ${tableAlias}.supplier_id) FROM supplier AS ${tableAlias} WHERE ${tableAlias}.is_active = TRUE`;
        const aliases = buildAliasMap(sql, repos);
        expect(aliases.get(tableAlias)?.node.name).toBe("supplier");
    });

    test("buildColumnHoverMarkdown renders column metadata table", () => {
        const table = findNode(repoTree, ["analytics", "public", "orders"])!;
        const column = table.definitions![0];
        const parentPath = "analytics.public.orders";
        const md = buildColumnHoverMarkdown([{ name: column.name, type: column.type, parent: parentPath }]);
        expect(md).toContain(`| Column | \`${column.name}\` |`);
        expect(md).toContain(`| Type | \`${column.type}\` |`);
        expect(md).toContain(`| Path | \`${parentPath}\` |`);
        expect(md).not.toContain("<table>");
    });
});

describe("setupSQLAutocomplete", () => {
    test("initializes without throwing when monaco is mocked", async () => {
        const { setupSQLAutocomplete } = await import("@core/sql");
        expect(() => setupSQLAutocomplete(repoTree, "postgres")).not.toThrow();
    });
});
