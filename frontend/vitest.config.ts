import { resolve } from "path";
import { defineConfig } from "vitest/config";
import tsconfig from "./tsconfig.json";

const alias = Object.fromEntries(
    Object.entries(tsconfig.compilerOptions.paths).map(([key, paths]) => [
        key.replace("/*", ""),
        resolve(__dirname, (paths as string[])[0].replace("/*", "")),
    ]),
);

export default defineConfig({
    resolve: { alias },
    oxc: {
        jsx: {
            runtime: "classic",
            pragma: "m",
            pragmaFrag: "m.Fragment",
            development: false,
        },
    },
    test: {
        environment: "happy-dom",
        setupFiles: ["./tests/setup.ts"],
        include: ["tests/**/*.test.ts"],
        exclude: ["node_modules", "dist"],
        testTimeout: 10_000,
        // Tests use the built-in API roots, never a developer's local override from .env.local.
        env: { VITE_API_ROOT: "" },
        pool: "forks",
        coverage: {
            provider: "v8",
            reportsDirectory: "./coverage",
            reporter: ["text", "text-summary", "html"],
            include: [
                "src/core/**/*.ts",
                "src/elements/**/*.tsx",
                "src/modules/**/*.ts",
                "src/modules/**/*.tsx",
            ],
            exclude: [
                "src/**/*.d.ts",
                "src/types/**",
                "src/core/app.ts",
                "src/core/sql.ts",
            ],
            thresholds: {
                lines: 32,
                statements: 32,
                "src/core/locales.ts": { lines: 100, statements: 100 },
                "src/core/values.ts": { lines: 100, statements: 100 },
                "src/core/utilities.ts": { lines: 58, statements: 58, branches: 50 },
                "src/core/associatives.ts": { lines: 70, statements: 70 },
                "src/modules/bi/BIWidgetTools.ts": { lines: 35, statements: 35 },
            },
        },
    },
});
