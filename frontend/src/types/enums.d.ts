declare global {
    namespace VPTypeEnums {
        /**
         * System wide enums
         */

        type Theme = "light" | "dark";

        type TimeDuration = "minutes" | "hours" | "days" | "weeks" | "months" | "years";

        type TimeInterval = "minute" | "hour" | "day" | "week" | "month" | "year";

        type Currency = "usd" | "cad" | "eur" | "gbp" | "jpy" | "aud" | "aed" | "btc" | "eth";

        type WidthNamed = "micro" | "tiny" | "small" | "medium" | "large" | "big" | "mega" | "extra" | "jumbo" | "full";

        type ColorNamed =
            | "base"
            | "primary"
            | "secondary"
            | "info"
            | "success"
            | "warning"
            | "error"
            | "accent"
            | "neutral"
            /** Added Ones */
            | "tertiary"
            | "ash";

        type ComponentTone = Exclude<VPTypeEnums.ColorNamed, "neutral" | "tertiary" | "ash">;

        /**
         * Resource based enums
         */

        type ScopedPermission = {
            key: string;
            label: string;
            permissions: Array<{
                key: string;
                label: string;
                list?: boolean;
            }>;
            [key: string]: any;
        };

        type Authentication = {
            method: string;
            label: string;
            credentials: Array<{
                key: string;
                label: string;
                required?: boolean;
                /** Flag to invoke after successful submission */
                defer?: boolean;
            }>;
        };

        type PlatformProfile = {
            key: string;
            label: string;
            type: VPTypeData.Artifact;
            image?: string | null;
        };

        type SupportedPlatform = VPTypeEnums.PlatformProfile & {
            /** Keys for all supported authentication methods */
            auth: Array<string>;
            resource: Array<{
                key: string;
                label: string;
                required?: boolean;
                fallback?: string;
            }>;
        };

        type Classification = {
            key: string;
            label: string;
            attributes: Array<{
                key: string;
                label: string;
            }>;
        };

        type Timezone = {
            value: string;
            abbr: string;
            offset: number;
            isdst: boolean;
            label: string;
            utc: Array<string>;
        };
    }
}
export {};
