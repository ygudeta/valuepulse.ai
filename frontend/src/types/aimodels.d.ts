declare global {
    namespace VPTypeAIModels {
        type Provider = {
            id: string;
            name: string;
            settings: Array<{
                key: string;
                label: string;
                required?: boolean;
            }>;
            image?: string | null;
            description?: string;
            /** configured | connected (Databricks via its connection) | running (local server) | invalid | offline | notConfigured */
            status?: string;
        };

        type Model = {
            id: string;
            name: string;
            /** Costs per 1M tokens */
            costs: {
                input: number;
                output: number;
                reason?: number;
                cache?: number;
            };
            /** Limits of tokens */
            limits: {
                context: number;
                input?: number;
                output?: number;
            };
            image?: string | null;
            description?: string;
        };

        type Component = {
            id: string;
            name: string;
            type: string;
            section: {
                key: string;
                label: string;
            };
            tier: {
                key: string;
                label: string;
                info: string;
                description: string;
            };
            isFallback?: boolean;
            model?: VPTypeAIModels.Model;
            provider?: VPTypeAIModels.Provider;
            settings?: { [key]: string | number };
            description?: string;
            /** override (this component) | company (company default) | routing (platform routing) | default (platform default) */
            source?: "override" | "company" | "routing" | "default";
            sourceLabel?: string;
            /** What the component runs on without its own override */
            inherited?: { model?: VPTypeAIModels.Model; provider?: VPTypeAIModels.Provider; sourceLabel: string };
            /** Max output tokens set by an admin (undefined = automatic) */
            maxTokens?: number;
            maxTokensSource?: "override" | "company";
            usage?: {
                days: number;
                requests: number;
                inputTokens: number;
                outputTokens: number;
                cost: number;
                lastUsedAt?: string;
                lastModel?: string;
            };
        };
    }
}
export {};
