import { describe, test, expect, vi, beforeAll } from "vitest";
import { LanguageIdEnum } from "monaco-sql-languages";

class EditorWorker {}
class FlinkSQLWorker {}
class HiveSQLWorker {}
class SparkSQLWorker {}
class PGSQLWorker {}
class MySQLWorker {}
class TrinoSQLWorker {}
class ImpalaSQLWorker {}

vi.mock("monaco-editor/esm/vs/editor/editor.worker?worker", () => ({ default: EditorWorker }));
vi.mock("monaco-sql-languages/esm/languages/flink/flink.worker?worker", () => ({ default: FlinkSQLWorker }));
vi.mock("monaco-sql-languages/esm/languages/spark/spark.worker?worker", () => ({ default: SparkSQLWorker }));
vi.mock("monaco-sql-languages/esm/languages/hive/hive.worker?worker", () => ({ default: HiveSQLWorker }));
vi.mock("monaco-sql-languages/esm/languages/pgsql/pgsql.worker?worker", () => ({ default: PGSQLWorker }));
vi.mock("monaco-sql-languages/esm/languages/mysql/mysql.worker?worker", () => ({ default: MySQLWorker }));
vi.mock("monaco-sql-languages/esm/languages/trino/trino.worker?worker", () => ({ default: TrinoSQLWorker }));
vi.mock("monaco-sql-languages/esm/languages/impala/impala.worker?worker", () => ({ default: ImpalaSQLWorker }));
vi.mock("monaco-sql-languages/esm/all.contributions", () => ({}));

describe("Monaco workers bootstrap", () => {
    beforeAll(async () => {
        await import("@core/workers");
    });

    test("registers MonacoEnvironment on globalThis", () => {
        expect((globalThis as any).MonacoEnvironment?.getWorker).toBeTypeOf("function");
    });

    test("getWorker returns dialect-specific workers", () => {
        const getWorker = (globalThis as any).MonacoEnvironment.getWorker as (_: unknown, label: string) => unknown;
        expect(getWorker(null, LanguageIdEnum.MYSQL)).toBeInstanceOf(MySQLWorker);
        expect(getWorker(null, LanguageIdEnum.PG)).toBeInstanceOf(PGSQLWorker);
        expect(getWorker(null, LanguageIdEnum.FLINK)).toBeInstanceOf(FlinkSQLWorker);
    });

    test("getWorker falls back to editor worker", () => {
        const getWorker = (globalThis as any).MonacoEnvironment.getWorker as (_: unknown, label: string) => unknown;
        expect(getWorker(null, "typescript")).toBeInstanceOf(EditorWorker);
    });
});
