import m from "mithril";
import type { Placement } from "@floating-ui/dom";
import type { HubConnection } from "@microsoft/signalr";

declare global {
    namespace VPTypeApp {
        type HTMLMarkup = string;

        type MarkdownDocument = string;

        type DateTime = Date | string | number;

        type ColorStore = {
            stop: number;
            /** palette id ("pulse", "classic", "colorblind"); default "pulse" */
            palette?: string;
            /** entity -> slot, so a key keeps its colour across the board's charts */
            keys?: Record<string, number>;
            next?: number;
            /** slots taken by the chart being built */
            used?: Array<number>;
            /** colours set for values on the board (Edit colours): "Cancelled" -> "#cf2845"; wins over the slots */
            fixed?: Record<string, string>;
        };

        type CommandNode<C = m.ComponentTypes<any>, A = m.Attributes> = {
            component: C;
            attributes: A;
        };

        type ScreenProperties = {
            /** Internal ID of the screen. */
            id?: string;
            /** Screen modes. */
            mode?: "modal" | "drawer";
            /** Screen controls (maximize & minimize).  */
            controls?: boolean;
            /** Initial screen state. */
            max?: boolean;
            /** Defined screen size. */
            size?: VPTypeEnums.WidthNamed;
            /** Standalone screen - remove others. */
            only?: Boolean;
            /** Custom class name */
            className?: string;
        };

        type ActionStatus = {
            /** Busy state to notify ongoing actions (eg. form submit, loading...). */
            busy?: boolean;
            /** Error content to display as message (eg. request fail). */
            error?: string | null | Error;
            /** Touched status update after correspoding action. */
            touched?: boolean;
        };

        type ActionStatusMulti = VPTypeApp.ActionStatus | Array<VPTypeApp.ActionStatus>;

        type DialogAttributes = m.Attributes & {
            _index?: number;
            _status?: VPTypeApp.ActionStatus;
            _screen?: VPTypeApp.ScreenProperties;
        };

        type ToastAttributes = m.Attributes & {
            /** Standalone toast - remove others. */
            only?: Boolean;
            key?: string;
            message?: string;
            type?: "info" | "error" | "warning" | "success";
            /** a standing notice (the two-step verification reminder): top-right on desktop, never over the page's content */
            corner?: boolean;
            data?: {
                time?: VPTypeApp.DateTime;
                path?: string;
                code?: number;
                params?: string;
                method?: string;
                request?: string;
                response?: string;
            };
        };

        type ListSelection<T> = {
            set: Set<string>;
            all: (id?: string) => void;
            get: (id?: string) => {
                any: boolean;
                odd: boolean;
                all: boolean;
                list: Array<T>;
            };
            update: (latest: Array<T>) => void;
            reset: () => void;
        };

        type RequestOptions<T> = m.RequestOptions<T> & {
            url: string;
            status?: VPTypeApp.ActionStatusMulti;
            error?: (e?: Error) => string;
        };

        type ArchetypeInputs = {
            /** Resource path for the data. */
            path: string;
            route?: string;
            /** Parameters to patch the path. */
            params?: Record<string, string | number | boolean | undefined | Array<number> | Array<string>>;
            status?: VPTypeApp.ActionStatusMulti;
            options?: Omit<m.RequestOptions<T>, "url" | "params">;
        };

        type ArchetypeState<
            T,
            A extends boolean = false, //Flag for collection(list)
            V = A extends true ? Array<T> : T,
        > = Required<VPTypeApp.ArchetypeInputs> & {
            /** Uniue ID */
            id: string;
            /** Payload metadata */
            meta?: Record<string, any>;
            /** Payload data */
            data?: V;
            /** Clone of the state.data, used for client-side utilities */
            clone?: V;
            /** Response error */
            error?: any;
            /** Checks if any data request operation is run */
            touched?: boolean;
            /** Data fetching status */
            loading?: boolean;
            done?: boolean;
            /** State XHR request object */
            xhr?: XMLHttpRequest;
            /** The current promise representing the pending state of the operation. */
            response?: Promise<Awaited<V>>;
            /** Object tool for managing selected list. */
            selection?: A extends true ? VPTypeApp.ListSelection<T> : null;
            /** Picking ensurance status */
            picking?: boolean;
            /**
             * Data getter function.
             * This function is used to update the state's `data` property.
             * It returns a Promise that resolves with the fetched and potentially transformed data.
             */
            get: (args?: {
                /** Whether to drop old data before fetching */
                drop?: boolean;
                /** Delegate actions status (busy...) */
                delegate?: boolean;
                /** Options to pass to the `fetch` call. */
                options?: Omit<m.RequestOptions<T>, "url" | "params">;
                /** Callbefore function to fire before fetching. */
                callbefore?: (state: VPTypeApp.ArchetypeState<T, A, V>) => VPTypeApp.ArchetypeState<T, A, V> | void;
                /** Callback function to transform or get the state.*/
                callback?: (state: VPTypeApp.ArchetypeState<T, A, V>) => VPTypeApp.ArchetypeState<T, A, V> | void;
                page?: boolean;
                /** Reset params */
                reset?: boolean;
                /** Clear params except */
                except?: Array<string>;
            }) => Promise<Awaited<V>>;
        };

        type ArchetypeStateAny = VPTypeApp.ArchetypeState<any> | VPTypeApp.ArchetypeState<any, true>;

        type EventsStore<T = Event> = {
            element?: Node;
            types: {
                [type: string]: {
                    attached: boolean;
                    listener: (event: T) => void;
                    delegates: Map<string, (event: T) => void>;
                    propagate?: boolean;
                };
            };
        };

        type FilterSelect = {
            id: string;
            /** Dashboard page (tab) id it filters; none = every page. */
            page?: string;
            type: "select";
            label: string;
            note?: string;
            mode?: "single" | "multi"; //Fallback is "single"
            options: Array<{
                id: string;
                label: string;
                color?: VPTypeEnums.ComponentTone;
            }>;
            value?: Array<string>;
        };

        type FilterRange = {
            id: string;
            /** Dashboard page (tab) id it filters; none = every page. */
            page?: string;
            type: "range";
            label: string;
            note?: string;
            step?: number;
            mode?: "number" | "date"; //Fallback is "number"
            min?: number | VPTypeApp.DateTime;
            max?: number | VPTypeApp.DateTime;
            value?: {
                min?: number | VPTypeApp.DateTime;
                max?: number | VPTypeApp.DateTime;
            };
        };

        type FilterDate = {
            id: string;
            /** Dashboard page (tab) id it filters; none = every page. */
            page?: string;
            type: "date";
            label: string;
            note?: string;
            min?: VPTypeApp.DateTime;
            max?: VPTypeApp.DateTime;
            value?: VPTypeApp.DateTime;
        };

        type HubInstance = {
            url: string;
            error?: Error | null;
            waiting?: boolean;
            connected?: boolean;
            /** Stops reconnect loops when the owner unmounts. */
            closed?: boolean;
            connection?: HubConnection;
            onconnect?: (connection: HubConnection) => void;
            listen?: () => void;
            retryTimer?: ReturnType<typeof setTimeout>;
            /** The automatic retries are used up: the page shows "Not connected" and a Reconnect button. */
            gaveUp?: boolean;
            /** Ends "Connecting" after a while. */
            waitTimer?: ReturnType<typeof setTimeout>;
        };

        type ExtendExcept<T, K extends keyof T, V> = T extends Record<K, V> ? never : T;

        type ExtendWithin<T, K extends keyof T, V> = T extends Record<K, V> ? T : never;

        type MapValue<M extends Map<any, any>> = M extends Map<infer _, infer V> ? V : never;
    }
}
export {};
