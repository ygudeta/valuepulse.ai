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
        };
    }
}
export {};
