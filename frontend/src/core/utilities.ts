import { displayAfter, displayBefore } from "@core/chartDisplay";
import * as monaco from "monaco-editor";
import * as htmlToImage from "html-to-image";
import m from "mithril";
import { $L } from "@core/locales";
import { $V } from "@core/values";
import { $A } from "./associatives";
import { hubTransport } from "./hubTransport";
import { answerCheckLink } from "./answerCheckLink";
import { LanguageIdEnum, TokenClassConsts, postfixTokenClass } from "monaco-sql-languages";
import { type HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from "@microsoft/signalr";
import {
    computePosition,
    flip,
    shift,
    hide,
    offset,
    autoUpdate,
    type Placement,
    type Strategy,
} from "@floating-ui/dom";
import type {
    BarSeriesOption,
    BoxplotSeriesOption,
    ChordSeriesOption,
    EChartsInitOpts,
    FunnelSeriesOption,
    GaugeSeriesOption,
    GraphSeriesOption,
    HeatmapSeriesOption,
    LegendComponentOption,
    LineSeriesOption,
    PieSeriesOption,
    RadarSeriesOption,
    SankeySeriesOption,
    ScatterSeriesOption,
    SunburstSeriesOption,
    TooltipComponentOption,
    TreemapSeriesOption,
    TreeSeriesOption,
    VisualMapComponentOption,
    XAXisComponentOption,
    YAXisComponentOption,
} from "echarts";
import { stripTags } from "@core/html";

/** Points on a category axis past which a zoom slider is added. */
const ZOOM_AFTER = 150;
const dataZoom = {
    bottom: 33,
    right: 5,
    height: 20,
    handleSize: "150%",
    selectedDataBackground: {
        lineStyle: { color: "#4169e1", width: 1 },
        areaStyle: { color: "#4169e1", opacity: 0.1 },
    },
    fillerColor: "rgba(65, 105, 225, 0.05)", // Light royal blue
    borderColor: "#AAAAAA",
};

export const $U = {
    /** Randomization */
    random: {
        /** Generate Random Unique ID. */
        id: () => $V.appSlang + "_" + crypto.randomUUID(),
        /** Random number within a specific range */
        between: (min = 0, max = 100) => Math.floor(Math.random() * (max - min + 1)) + min,
        //Random items from array
        items: (arr: Array<any>, min = 1, max = 1) => {
            const count = Math.floor(Math.random() * (max - min + 1)) + min,
                shuffled = [...arr];
            for (let i = shuffled.length - 1; i > 0; i--) {
                const j = Math.floor(Math.random() * (i + 1));
                [shuffled[i], shuffled[j]] = [shuffled[j], shuffled[i]];
            }
            return shuffled.slice(0, count);
        },
    },
    /** Value converters. */
    convert: {
        /** Convert REM to PX */
        remToPx: (rem: number) => rem * $V.rootFontSize,
    },
    /** Routes tools */
    routes: {
        /** Resolve route, serve module & set params. */
        resolve: (module: m.ComponentTypes, title = "") => ({
            onmatch: (args: {}, path: string, route: string) => {
                const resolved = $V.routes.resolved,
                    state = resolved.state;
                /** Close any dialog & floatings */
                $V.dialogs.list.clear();
                $V.floatings.list.clear();
                /** Set resolved args globaly */
                Object.assign(resolved, { args, path, route });
                if (route == state?.route) {
                    Object.assign($U.object.filter(state.params, args, ["skip", "limit"]), args);
                    state?.get({ drop: true, page: true });
                } else {
                    resolved.state = null;
                }
                $U.dialog.close();
                document.title = (title ? title + " - " : "") + $L.l002;
                /** Return module component */
                return module;
            },
        }),
        /** Get patched route */
        patch: (params: Record<string, any>, remove?: Array<string>) => {
            const { args, route } = $V.routes.resolved,
                props = Object.assign({}, args, params);
            remove?.forEach((field) => delete props[field]);
            return m.buildPathname(route, props);
        },
        /** Get collection virtually */
        virtual: (state: VPTypeApp.ArchetypeState<any, true>, params = {}) => {
            Object.assign(state.params, params);
            state.get({ drop: true, reset: false });
        },
        /** Filter initializer & tools */
        filter: (params: Record<string, any>, options: Array<{ field: string; [key: string]: any }>) => {
            options.forEach((option) => {
                const { field } = option;
                const value = params[field];
                Array.isArray(value) || (params[field] = value === undefined ? [] : [value]);
                "pick" in option && (option.selected = params[field] || []);
                option.entities = [];
                option.target = params;
            });
            return {
                reload: () => {
                    options.forEach(({ field, selected, entities }) => {
                        delete params[field];
                        delete $V.routes.resolved.args[field];
                        selected && (selected.length = 0);
                        entities && (entities.length = 0);
                    });
                    params.skip = 0;
                    m.route.set($U.routes.patch(params));
                    document.body.click();
                },
                apply: () => {
                    options.forEach(({ field, selected }) => selected && (params[field] = selected));
                    params.skip = 0;
                    m.route.set($U.routes.patch(params));
                    document.body.click();
                },
                isFiltered: () => {
                    for (const { field } of options) {
                        if (field in $V.routes.resolved.args) return true;
                    }
                    return false;
                },
            };
        },
    },
    /** Object tools. */
    object: {
        /** Deep object/value clone. */
        clone: <T>(source: T, callback?: (cloned: T) => T | void) => {
            let cloned;
            try {
                cloned = structuredClone(source || undefined);
            } catch (e) {
                cloned = JSON.parse(JSON.stringify(source));
            }
            callback?.(cloned as T);
            return cloned;
        },
        deepCleanClone: <T>(obj: T, ignoreKeys: string[] = [], callback?: (cloned: T) => T | void) => {
            let cloned;
            const ignoreSet = new Set(ignoreKeys),
                seen = new WeakMap();
            function runner(value: any): any {
                if (value === null || typeof value !== "object") return value; //Primitives
                const isDOM =
                    typeof value.nodeType === "number" &&
                    typeof value.nodeName === "string" &&
                    typeof value.ownerDocument === "object";
                if (isDOM || (typeof Node !== "undefined" && value instanceof Node)) return undefined; //Skip DOM
                if (seen.has(value)) return seen.get(value); //Skip Circular
                if (value instanceof Date) return new Date(value.getTime()); //Dates
                if (Array.isArray(value)) return value.map(runner).filter((item) => item !== undefined); //Arrays
                const clone: Record<string, any> = {};
                for (const key of Object.keys(value)) {
                    const val = value[key];
                    if (ignoreSet.has(key) || typeof val === "function" || typeof val === "symbol") continue; //Skip ignored, functions & proxies
                    const cleanedValue = runner(val);
                    cleanedValue !== undefined && (clone[key] = cleanedValue); //Strip undefined
                }
                return clone;
            }
            cloned = runner(obj);
            callback?.(cloned as T);
            return cloned;
        },
        /** Merge source fileds by reserving the target. */
        merge: <T, U>(target?: T, source?: U): T & U => Object.assign(target || {}, source, Object.assign({}, target)),
        /** Clear object to maintain reference. */
        clear: (target = {}, except?: Array<string>) => {
            Object.keys(target).forEach((key) => except?.includes(key) || delete target[key as keyof typeof target]);
            return target;
        },
        /** Shallow object populate clamped by target keys. */
        populate: (target = {}, source = {}, extraKeys?: Array<string>) => {
            for (const key in target) {
                (target as any)[key] = (source as any)[key];
            }
            for (const key of extraKeys || []) {
                (target as any)[key] = (source as any)[key];
            }
            return target;
        },
        /** Keep fields that are only found in the source. */
        filter: (target = {} as Record<string, any>, source = {}, exceptions: Array<string> = []) => {
            for (const field in target) {
                if (!(field in source) && !exceptions.includes(field)) delete target[field];
            }
            return target;
        },
    },
    /** Wait - Sleep promise */
    wait: (milliseconds = 100) => new Promise((resolve) => setTimeout(resolve, milliseconds)),
    /** Text tools. */
    text: {
        /** Adds an ellipsis (...) to a string if it exceeds a certain length. */
        ellipsis: (text = "", length: number = 10) =>
            text && text.length > length ? text.substring(0, Math.round(length) - 3) + "..." : text,
        /** Text supplant with % placeholder modifier */
        supplant: (content: string, tokens: Record<string, m.Children>) => {
            const vnodeArray = content
                .split(/(%.*?%)/)
                .filter((value) => value !== "")
                .map((value: m.Children) => {
                    for (let key in tokens) {
                        if ("%" + key + "%" == value) {
                            value = tokens[key];
                            break;
                        }
                    }
                    return value;
                });
            return vnodeArray;
        },
        /** Type writer */
        typeWriter: async (element: HTMLElement, texts: Array<string>, speed = 100, pause = 4000) => {
            const deleteSpeed = speed / 2;
            while (true) {
                for (const sentence of texts) {
                    for (const char of sentence) {
                        element.textContent += char;
                        await $U.wait(speed);
                    }
                    await $U.wait(pause);
                    while ((element.textContent ?? "").length > 0) {
                        element.textContent = (element.textContent ?? "").slice(0, -1);
                        await $U.wait(deleteSpeed);
                    }
                    await $U.wait(1000);
                }
            }
        },
        /** Safe startswith - multi */
        atLeastOneStartsWith: (source: string, ...targets: (string | undefined)[]) =>
            targets
                .filter((target) => target != undefined)
                .some((target) => source.toLocaleLowerCase().startsWith(target.toLocaleLowerCase())),
        /** Safe endswith - multi */
        atLeastOneEndsWith: (source: string, ...targets: (string | undefined)[]) =>
            targets
                .filter((target) => target != undefined)
                .some((target) => source.toLocaleLowerCase().endsWith(target.toLocaleLowerCase())),
    },
    /** Number tools. */
    number: {
        humanized: (value?: string | number, fix = 1, numberOnly = false) => {
            if (numberOnly && typeof value !== "number") return value;
            if (String(value).trim() === "") return "";
            //const numRaw = parseFloat((value || 0).toString().replaceAll(",", "")) || 0;
            const numRaw = Number(value);
            if (isNaN(numRaw)) return value;
            let isNegative = numRaw < 0,
                num = Math.abs(numRaw),
                suffixIndex = 0;
            const suffixes = ["", $L.l669, $L.l670, $L.l671, $L.l672, $L.l673];
            while (num >= 1000 && suffixIndex < suffixes.length - 1) {
                num /= 1000;
                suffixIndex++;
            }
            return (isNegative ? "-" : "") + parseFloat(num.toFixed(fix)) + suffixes[suffixIndex];
        },
        fixed: (value?: string | number, fix = 2) => parseFloat((Number(value) || 0).toFixed(fix)),
        /**
         * A value as a business reader expects it, by the format the backend detected:
         * "percent" (0.8 -> 80%), "percent100" (80 -> 80%), "currency" ($1.2K), otherwise humanized.
         */
        formatted: (value?: string | number, format?: string | null): string | number => {
            const n = Number(value);
            if (value === null || value === undefined || String(value).trim() === "" || isNaN(n)) return value ?? "";
            // "format|decimals" when the user fixed the decimals in the widget editor; "exact" = 1,234.5
            const [kind, dec] = String(format ?? "").split("|"),
                decimals = dec === undefined || dec === "" ? null : Math.max(0, Math.min(6, Number(dec) || 0)),
                exact = (v: number, d: number | null) =>
                    v.toLocaleString(undefined, {
                        minimumFractionDigits: d ?? 0,
                        maximumFractionDigits: d ?? 2,
                    });
            if (kind == "percent")
                return decimals === null
                    ? `${parseFloat((n * 100).toFixed(Math.abs(n) < 0.1 ? 2 : 1))}%`
                    : `${(n * 100).toFixed(decimals)}%`;
            if (kind == "percent100")
                return decimals === null ? `${parseFloat(n.toFixed(1))}%` : `${n.toFixed(decimals)}%`;
            if (kind == "currency")
                return `${n < 0 ? "-" : ""}$${
                    decimals === null ? $U.number.humanized(Math.abs(n)) : exact(Math.abs(n), decimals)
                }`;
            if (kind == "exact") return exact(n, decimals);
            return (decimals === null ? $U.number.humanized(n) : $U.number.humanized(n, decimals)) as string | number;
        },
        /**
         * One number look for KPI cards (answers, AutoChart, dashboards) and chart axes/tooltips:
         * under 10,000 separators and at most 2 decimals; from 10,000 compact (12.4K, 1.2M, 3B, 2T);
         * percent 1 decimal under 100; currency "$1.2M"; true minus; missing is "—".
         * The user's own choice in the widget editor keeps winning: the "Number" format ("exact", written out in
         * full) and a decimals override ("format|2").
         */
        kpi: (value?: string | number | null, format?: string | null): string => {
            const missing = "—";
            if (value === null || value === undefined || String(value).trim() === "") return missing;
            const raw = typeof value == "string" ? value.replace(/,/g, "").trim() : value,
                n = Number(raw);
            if (!isFinite(n)) return typeof value == "string" && isNaN(n) ? value : missing;
            const [kind, dec] = String(format ?? "").split("|"),
                minus = (s: string) => s.replace(/^-/, "−");
            if (kind == "exact" || (dec !== undefined && dec !== "")) return minus(String($U.number.formatted(n, format)));
            const compact = (abs: number) => {
                    if (abs < 10000)
                        return abs.toLocaleString(undefined, { minimumFractionDigits: 0, maximumFractionDigits: 2 });
                    const units = ["", "K", "M", "B", "T"];
                    let v = abs,
                        i = 0;
                    while (v >= 1000 && i < units.length - 1) {
                        v /= 1000;
                        i++;
                    }
                    // 999,950 rounds up to "1000K": carry it into the next unit
                    if (parseFloat(v.toFixed(1)) >= 1000 && i < units.length - 1) {
                        v /= 1000;
                        i++;
                    }
                    return `${parseFloat(v.toFixed(1))}${units[i]}`;
                },
                sign = n < 0 ? "−" : "";
            if (kind == "percent" || kind == "percent100") {
                const p = Math.abs(kind == "percent" ? n * 100 : n);
                return `${sign}${p < 100 ? p.toFixed(1) : Math.round(p).toLocaleString()}%`;
            }
            if (kind == "currency") return `${sign}$${compact(Math.abs(n))}`;
            return `${sign}${compact(Math.abs(n))}`;
        },
        /** The one sentence a screen reader reads for a KPI card: "Net revenue 1.2M, up, note". */
        /** Change against the previous window: direction, tone and magnitude; null when there is nothing to compare. */
        kpiChange: (compare: any, format?: string | null) => {
            const cur = Number(compare?.current),
                prev = Number(compare?.previous);
            if (!compare || isNaN(cur) || isNaN(prev)) return null;
            // nothing in either window (a measure the dates do not reach): no comparison rather than "0.0%"
            if (cur == 0 && prev == 0) return null;
            const diff = cur - prev,
                isPct = format == "percent" || format == "percent100",
                points = Math.abs(format == "percent" ? diff * 100 : diff),
                relative = prev ? diff / Math.abs(prev) : 0,
                flat = isPct ? points < 0.05 : Math.abs(relative) < 0.005,
                good = compare.betterWhen == "lower" ? diff < 0 : diff > 0;
            return {
                direction: (flat ? "" : diff > 0 ? "up" : "down") as "" | "up" | "down",
                tone: (flat ? "flat" : good ? "good" : "bad") as "flat" | "good" | "bad",
                text: flat
                    ? `0.0${isPct ? " pts" : "%"}`
                    : isPct
                      ? `${points.toFixed(1)} pts`
                      : prev
                        ? `${Math.abs(relative * 100).toFixed(1)}%`
                        : `${$U.number.formatted(Math.abs(diff), format)}`,
            };
        },
        kpiSentence: (name: string, value: string, direction?: string, note?: string) =>
            [
                `${name} ${value}`,
                direction == "up" ? $L.l6786.toLowerCase() : direction == "down" ? $L.l6787.toLowerCase() : "",
                note,
            ]
                .filter(Boolean)
                .join(", "),
        mapToRange: (x: number, originalMin: number, originalMax: number, newMin = 8, newMax = 64) => {
            if (originalMax === originalMin) return newMin; // avoid divide-by-zero
            const ratio = (x - originalMin) / (originalMax - originalMin);
            return newMin + ratio * (newMax - newMin);
        },
    },
    /** DOM tools. */
    dom: {
        /** Double rAF, guaranteed style update. */
        nextFrame: async (threshold = 200) =>
            Promise.race([
                new Promise((resolve) => requestAnimationFrame(() => requestAnimationFrame(resolve))),
                $U.wait(threshold),
            ]),
        /** Parse duration for animation and transition. */
        parseDuration: (duration: string) =>
            duration.split(",").map((time) => (parseFloat(time) || 0) * (time.includes("ms") ? 1 : 1000)),
        /** Get longest duration of animation or transition.*/
        getDuration: (element: Element): number => {
            const style = window.getComputedStyle(element);
            return Math.max(
                0,
                ...$U.dom
                    .parseDuration(style.transitionDuration)
                    .map((duration, index) => duration + $U.dom.parseDuration(style.transitionDelay)[index]),
                ...$U.dom
                    .parseDuration(style.animationDuration)
                    .map((duration, index) => duration + $U.dom.parseDuration(style.animationDelay)[index]),
            );
        },
        /** Waits for a DOM element to finish its current CSS transition or animation. */
        waitForAnimation: (element?: Element | null, threshold = 150): Promise<Element | undefined> => {
            if (!element) return Promise.resolve(undefined);
            const duration = $U.dom.getDuration(element);
            return new Promise((resolve) => {
                if (duration <= 0) return requestAnimationFrame(() => resolve(element));
                let isResolved = false;
                const forceResolve = () => {
                        if (isResolved) return;
                        isResolved = true;
                        element.removeEventListener("transitionend", onEnd);
                        element.removeEventListener("animationend", onEnd);
                        clearTimeout(timer);
                        resolve(element);
                    },
                    timer = setTimeout(forceResolve, duration + threshold),
                    onEnd = (e: Event) => {
                        if (e.target === element) forceResolve();
                    };
                element.addEventListener("transitionend", onEnd);
                element.addEventListener("animationend", onEnd);
            });
        },
        /** Safe Redraw, mainly used for event based actions. */
        redraw: () => requestAnimationFrame(() => requestAnimationFrame(() => m.redraw())),
        /** Center page header  */
        centerPageHeader: ({ dom }: { dom: Element }) => {
            const title = dom.querySelector("[data-pageheader-title]") as HTMLElement,
                tools = dom.querySelector("[data-pageheader-tools]") as HTMLElement,
                titleWidth = title.clientWidth,
                toolsWidth = tools.clientWidth;
            if (titleWidth > toolsWidth) return (tools.style.minWidth = titleWidth + "px");
            if (titleWidth < toolsWidth) title.style.minWidth = toolsWidth + "px";
        },
        /** Float Element relative to the anchor */
        float: ({
            referenceDOM,
            floatingDOM,
            margin = 0.625,
            placement,
            hideOverflow,
            display = "block",
            strategy = "fixed",
        }: {
            referenceDOM: HTMLElement;
            floatingDOM: HTMLElement;
            margin?: number;
            placement?: Placement;
            hideOverflow?: boolean;
            display?: string;
            strategy?: Strategy;
        }) =>
            autoUpdate(referenceDOM, floatingDOM, () =>
                computePosition(referenceDOM, floatingDOM, {
                    strategy,
                    placement,
                    middleware: [
                        offset($U.convert.remToPx(margin)),
                        flip(),
                        shift({ padding: 8 }),
                        hideOverflow !== false && hide({ padding: 5 }),
                    ],
                }).then(({ x, y, middlewareData }) => {
                    Object.assign(floatingDOM.style, {
                        left: `${x}px`,
                        top: `${y}px`,
                        display: middlewareData.hide?.referenceHidden ? "none" : display,
                    });
                }),
            ),
    },
    /** Date tools */
    date: {
        /** Safe date constructor */
        safe: (date?: any): Date => {
            const d = new Date(date);
            return isNaN(d.getTime()) ? new Date() : d;
        },
        /* Localized date */
        local: (date: any, option: keyof typeof $V.formats.date = "long") =>
            $U.date.safe(date).toLocaleDateString("en-US", $V.formats.date[option] as Intl.DateTimeFormatOptions),
        /** Humanized time */
        humanized: (() => {
            let langs = {
                    prefix: "",
                    suffix: $L.l192,
                    seconds: $L.l181,
                    minute: $L.l182,
                    minutes: $L.l183,
                    hour: $L.l184,
                    hours: $L.l185,
                    day: $L.l186,
                    days: $L.l187,
                    month: $L.l188,
                    months: $L.l189,
                    year: $L.l190,
                    years: $L.l191,
                },
                intervalsInSeconds = [
                    ["year", 31536000],
                    ["month", 2592000],
                    ["day", 86400],
                    ["hour", 3600],
                    ["minute", 60],
                ] as const;
            type LangKey = keyof typeof langs;
            return (date: any): string => {
                // time elaplsed from now in seconds
                let elapsed = Math.floor((Date.now() - $U.date.safe(date).getTime()) / 1000);
                elapsed < 0 && (elapsed = 0);

                for (const [key, seconds] of intervalsInSeconds) {
                    const interval = Math.floor(elapsed / seconds);
                    if (interval >= 1) {
                        const langKey = interval === 1 ? key : ((key + "s") as LangKey);
                        return (
                            langs.prefix +
                            langs[langKey].replace("%time%", interval.toString()) +
                            langs.suffix
                        ).trim();
                    }
                }

                // fallback to seconds
                return (langs.prefix + langs.seconds + langs.suffix).trim();
            };
        })(),
        /** Time round */
        round: (length: number, factor: number, bold?: boolean) => {
            const value = Math.round(length / factor);
            return bold ? m.trust(`<b>${value}</b>`) : value;
        },
        /** Duration time */
        duration: (length = 0, bold?: boolean) =>
            length >= 86400000
                ? [$U.date.round(length, 86400000, bold), " ", $L.l229] //Days
                : length >= 3600000
                  ? [$U.date.round(length, 3600000, bold), " ", $L.l228] //Hours
                  : length >= 60000
                    ? [$U.date.round(length, 60000, bold), " ", $L.l227] //Minutes
                    : [$U.date.round(length, 1000, bold), " ", $L.l638], //Seconds
    },
    /** Color tools */
    color: {
        /** Get looped rgb color from $A.colors.rgb */
        /** True when the app is in dark mode (charts take the palette's dark steps). */
        isDark: () => typeof document != "undefined" && document.documentElement?.dataset?.theme == "dark",
        /** The board's palette in the current mode (hex, in slot order). */
        palette: (name?: string) => {
            const p = $A.colors.palettes[name || "pulse"] ?? $A.colors.palettes.pulse;
            return $U.color.isDark() ? p.dark : p.light;
        },
        /**
         * The next chart colour. With a key (series or category name) the colour follows the entity: the same
         * key gets the same slot everywhere the store is shared (one board), whatever order it appears in.
         */
        getRGB: (colorStore: VPTypeApp.ColorStore = { stop: 0 }, raw = false, key?: string | number) => {
            const list = $U.color.palette(colorStore.palette),
                k = key === undefined || key === null ? undefined : String(key);
            let hex: string;
            const fixed = k !== undefined ? colorStore.fixed?.[k] ?? colorStore.fixed?.[k.toLowerCase()] : undefined;
            if (fixed && /^#[0-9a-f]{6}$/i.test(fixed)) hex = fixed;
            else if (k !== undefined && /^other$/i.test(k))
                hex = $U.color.isDark() ? $A.colors.other.dark : $A.colors.other.light;
            else if (k !== undefined) {
                colorStore.keys ??= {};
                colorStore.keys[k] ??= colorStore.next = (colorStore.next ?? -1) + 1;
                // the entity's own slot, unless another series of this chart already has it: then the next free one
                const used = (colorStore.used ??= []);
                let slot = colorStore.keys[k] % list.length;
                for (let i = 0; i < list.length && used.includes(slot); i++) slot = (slot + 1) % list.length;
                used.push(slot);
                hex = list[slot];
            } else hex = list[colorStore.stop++ % list.length];
            const rgb = $U.color.hexToRgbRaw(hex);
            return raw ? rgb : `rgb(${rgb})`;
        },
        rgbRawToHex: (rgb: string) => {
            const [r, g, b] = rgb.split(",").map((str) => parseInt(str.trim(), 10));
            const toHex = (n: number): string => {
                const hex = n.toString(16);
                return hex.length === 1 ? "0" + hex : hex;
            };
            return `#${toHex(r)}${toHex(g)}${toHex(b)}`.toUpperCase();
        },
        hexToRgbRaw: (hex: string) => {
            const cleanHex = hex.replace("#", ""),
                r = parseInt(cleanHex.substring(0, 2), 16),
                g = parseInt(cleanHex.substring(2, 4), 16),
                b = parseInt(cleanHex.substring(4, 6), 16);
            return `${r}, ${g}, ${b}`;
        },
    },
    /** Chart tools */
    chart: {
        colorGradient: (stops: Array<[number, string]>, type: "linear" | "radial" = "linear") =>
            type == "linear"
                ? {
                      type,
                      x: 0,
                      y: 0,
                      x2: 0,
                      y2: 1,
                      colorStops: stops.map(([offset, color]) => ({ offset, color })),
                  }
                : {
                      type,
                      x: 0.4,
                      y: 0.3,
                      r: 1,
                      colorStops: stops.map(([offset, color]) => ({ offset, color })),
                  },
        /**
         * Category axis labels a business reader expects: month-end dates as "Jan '24", other dates as "Jan 5",
         * long names shortened.
         */
        /**
         * Chart text, readable in both modes (Databricks-like sizes): axis 12px, legend 12px, value labels 11px.
         * Light ink on white clears 4.5:1; dark ink on the dark card surface clears 7:1.
         */
        ink: () => {
            const dark = $U.color.isDark();
            return {
                // solid inks, >= 7:1 on the card (Snowflake / Databricks weight), never a faded grey
                axis: dark ? "#c2c8d1" : "#465062",
                legend: dark ? "#e4e8ee" : "#262d3a",
                label: dark ? "#d7dce4" : "#343c4b",
                size: { axis: 12, legend: 12, label: 11 },
            };
        },
        /**
         * The hover card of a cartesian chart: the category (or date) as a heading, then one row per series - colour
         * dot, name, value in the series' own unit ($, %) - right-aligned in tabular figures, largest first when they
         * share a unit. Text wears text inks; only the dot carries the series colour.
         */
        axisTooltip: (params: any, dataset?: any) => {
            const list = (Array.isArray(params) ? params : [params]).filter(Boolean);
            if (!list.length) return "";
            const dark = $U.color.isDark(),
                muted = dark ? "#aab2c0" : "#5b6475",
                strong = dark ? "#f1f3f6" : "#1d2230",
                dims = (dataset?.dimensions ?? []) as Array<any>,
                esc = (v: any) =>
                    String(v ?? "").replace(
                        /[&<>"]/g,
                        (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" })[c]!,
                    ),
                rows = list.map((p: any) => {
                    const col =
                            [...(p.encode?.x ?? []), ...(p.encode?.y ?? [])].find((i: number) => i != 0) ??
                            p.seriesIndex + 1,
                        raw = Array.isArray(p.value) ? p.value[col] : p.value,
                        format = dims[col]?.format,
                        color =
                            typeof p.color == "string"
                                ? p.color
                                : (p.color?.colorStops?.at(-1)?.color ?? p.borderColor ?? "#888");
                    return { name: p.seriesName, value: Number(raw), raw, format, color };
                }),
                sameUnit = new Set(rows.map((r) => r.format ?? "")).size == 1;
            sameUnit && rows.length > 3 && rows.sort((a, b) => (b.value || 0) - (a.value || 0));
            const head = $U.chart.axisCategoryLabel(list[0].axisValue ?? list[0].name, dataset);
            return (
                `<div style="min-width:170px;font-variant-numeric:tabular-nums">` +
                `<div style="font-weight:600;color:${strong};margin-bottom:6px">${esc($U.chart.readable(head))}</div>` +
                rows
                    .map(
                        (r) =>
                            `<div style="display:flex;align-items:center;gap:8px;line-height:20px">` +
                            `<span style="width:8px;height:8px;border-radius:50%;flex:none;background:${r.color}"></span>` +
                            `<span style="flex:1;color:${muted};white-space:nowrap;overflow:hidden;text-overflow:ellipsis;max-width:220px">${esc($U.chart.readable(r.name))}</span>` +
                            `<b style="color:${strong};margin-left:16px">${
                                r.raw == null || r.raw === "" ? "–" : esc($U.number.kpi(r.value, r.format))
                            }</b></div>`,
                    )
                    .join("") +
                `</div>`
            );
        },
        /**
         * A stored value as a reader sees it: snake_case words become words ("call_center" -> "Call center",
         * "Main_Cabin" -> "Main Cabin"); codes ("ATL-JFK"), dates and numbers are left alone. Display only: the data
         * (and click-to-filter) keep the raw value.
         */
        readable: (value: any) => {
            // a lone lowercase word reads as a label too ("confirmed" -> "Confirmed"); codes and mixed case are left alone
            if (typeof value == "string" && /^[a-z]{3,}$/.test(value))
                return value.charAt(0).toUpperCase() + value.slice(1);
            if (typeof value != "string" || !/^[A-Za-z][A-Za-z0-9]*(_[A-Za-z0-9]+)+$/.test(value)) return value;
            const words = value.split("_").join(" ");
            return value == value.toLowerCase() ? words.charAt(0).toUpperCase() + words.slice(1) : words;
        },
        /** Axis and legend text: readable words, compact numbers. */
        valueLabel: (value: any) =>
            // a year (1993, "2026") is a label, not a quantity: never "2K"
            /^(19|20)\d{2}$/.test(String(value ?? "").trim())
                ? String(value).trim()
                : typeof value == "string" && isNaN(Number(value))
                  ? $U.chart.readable(value)
                  : $U.number.humanized(value),
        axisCategoryLabel: (value: any, dataset?: any) => {
            const text = String(value ?? "");
            const iso = /^(\d{4})-(\d{2})-(\d{2})/.exec(text);
            if (iso) {
                const date = new Date(Date.UTC(+iso[1], +iso[2] - 1, +iso[3])),
                    rows = (dataset?.source ?? []) as Array<Array<any>>,
                    monthly =
                        rows.length > 1 &&
                        rows.slice(0, 6).every((row) => /^\d{4}-\d{2}-(01|28|29|30|31)/.test(String(row?.[0] ?? ""))),
                    month = date.toLocaleString("en-US", { month: "short", timeZone: "UTC" });
                return monthly
                    ? `${month} '${String(date.getUTCFullYear()).slice(2)}`
                    : `${month} ${date.getUTCDate()}`;
            }
            const label = String($U.chart.valueLabel(value));
            return label.length > 16 ? label.slice(0, 15) + "…" : label;
        },
        getSetSeriesItemRGB: (name: string, rgbRaw: string, widget?: VPTypeBI.WidgetCommon) => {
            const widgetSeriesItem = widget?.series?.find(({ id }) => id == name),
                // a colour the owner picked stays; every other colour follows the board's palette
                rgb = widgetSeriesItem?.custom
                    ? widgetSeriesItem.rgb || $U.color.hexToRgbRaw(widgetSeriesItem.color || "#888888")
                    : rgbRaw,
                colorHex = $U.color.rgbRawToHex(rgb);
            //Update item (side effect)
            if (widgetSeriesItem) {
                widgetSeriesItem.color = colorHex;
                widgetSeriesItem.rgb = rgb;
            }
            //Add item (side effect)
            else {
                widget?.series?.push({
                    id: name as string,
                    name: name as string,
                    color: colorHex,
                    rgb,
                });
            }
            //Sync item (side effect)
            widget?._temp?.series?.push(name);
            //Return raw rgb
            return rgb;
        },
        /** Chart option for a widget, with the widget's display settings (sort, labels, legend, goal) applied. */
        buildOption: (args: {
            colorStore?: VPTypeApp.ColorStore;
            view?: VPTypeData.ChartView;
            option?: EChartsInitOpts;
            widget?: VPTypeBI.WidgetCommon;
        }): EChartsInitOpts => {
            const display = args.widget?.display,
                view = args.view && display ? displayBefore(args.view, display) : args.view;
            // a new chart: no slot used yet (two series of one chart never share a colour)
            args.colorStore && (args.colorStore.used = []);
            const option = $U.chart.buildOptionRaw({ ...args, view });
            return view && display ? displayAfter(option, view, display, $U.number.formatted) : option;
        },
        buildOptionRaw: ({
            colorStore = { stop: 0 },
            view,
            option,
            widget,
        }: {
            colorStore?: VPTypeApp.ColorStore;
            view?: VPTypeData.ChartView;
            option?: EChartsInitOpts;
            widget?: VPTypeBI.WidgetCommon;
        }) => {
            const fallback = option || ({} as EChartsInitOpts);
            if (view) {
                widget && (widget._temp.series = []);
                const { type, tree, graph, dataset, encode } = view,
                    /** Points the analyst marked (e.g. where the data feed changed): a dashed line with a label. */
                    markLine = (view as any).annotations?.length
                        ? {
                              symbol: ["none", "none"],
                              silent: true,
                              lineStyle: { type: "dashed", color: "#e5484d", width: 1.5 },
                              // one horizontal label above the first marker; later markers are lines only (no overlap)
                              label: {
                                  formatter: "{b}",
                                  position: "end",
                                  color: "#e5484d",
                                  fontSize: 11,
                                  fontWeight: 600,
                              },
                              data: (view as any).annotations.map((a: any, i: number) => ({
                                  xAxis: a.x,
                                  name: i == 0 ? a.label : "",
                                  label: { show: i == 0 },
                              })),
                          }
                        : undefined,
                    isBoxplot = type == "boxplot",
                    /**
                     * Candlestick (candle)
                     * ECharts follows the International/Japanese financial convention by default,
                     * which is the opposite of the US/European standard.
                     * In the US, Green usually means "Price went up" and Red means "Price went down."
                     * In ECharts (by default), it is the other way around.
                     * If needed, use "color0" & "borderColor0" in "itemStyle".
                     * */
                    isCandle = type == "candle",
                    isBoxPlotCandle = isBoxplot || isCandle,
                    commonOptions = {
                        dataset,
                        backgroundColor: "transparent",
                        tooltip: {
                            valueFormatter: (value: number) => $U.number.kpi(value),
                            textStyle: { fontSize: 12.5 },
                            className: `vp-chart-tooltip-${type}`,
                            trigger: "item",
                        } as TooltipComponentOption,
                        // compact legend at the top right (business dashboards read title -> legend -> chart)
                        legend: {
                            type: "scroll",
                            show: isBoxPlotCandle ? false : true,
                            top: 0,
                            right: 0,
                            icon: "circle",
                            itemWidth: 8,
                            itemHeight: 8,
                            itemGap: 14,
                            textStyle: { fontSize: $U.chart.ink().size.legend, color: $U.chart.ink().legend },
                            formatter: (value) => String($U.chart.valueLabel(value)),
                        } as LegendComponentOption,
                        animation: true,
                        animationEasing: "cubicOut",
                    },
                    axisOptions = {
                        axisLabel: {
                            fontSize: $U.chart.ink().size.axis,
                            color: $U.chart.ink().axis,
                            formatter: (value: any) => $U.chart.valueLabel(value),
                        },
                        axisTick: { show: false },
                        // gridlines are solid hairlines one shade off the surface (dashes read as thresholds)
                        splitLine: {
                            lineStyle: {
                                type: "solid",
                                width: 1,
                                color: "rgba(140,150,170,0.16)",
                            },
                        },
                        axisLine: { lineStyle: { opacity: 0 } },
                    } as XAXisComponentOption | YAXisComponentOption;
                if (type == "scatter") {
                    /**
                     * A correlation: one point per entity (route, airport), the first measure across, the second
                     * up, so the eye sees whether one rises with the other. Needs a label column and two measures;
                     * otherwise it is drawn as dots over categories below.
                     */
                    const dims = (dataset.dimensions ?? []) as Array<any>,
                        numeric = dims
                            .map((d, i) => ({ d, i }))
                            .filter(({ d, i }) => i > 0 && (d?.type == "number" || d?.type == undefined)),
                        labelIdx = dims.findIndex((d) => d?.type && d.type != "number");
                    if (numeric.length >= 2 && labelIdx >= 0 && (dataset.source?.length ?? 0) > 2) {
                        const [xd, yd] = numeric,
                            xf = xd.d?.format,
                            yf = yd.d?.format,
                            rgb = $U.chart.getSetSeriesItemRGB(
                                yd.d?.name,
                                $U.color.getRGB(colorStore, true, yd.d?.name),
                                widget,
                            ),
                            rows = (dataset.source ?? []) as Array<Array<any>>,
                            points = rows.map((r) => [Number(r[xd.i]), Number(r[yd.i]), r[labelIdx]]),
                            top = new Set(
                                [...points]
                                    .sort((a, b) => (b[1] as number) - (a[1] as number))
                                    .slice(0, 5)
                                    .map((p) => p[2]),
                            ),
                            title = (d: any) => String($U.chart.readable(d?.displayName || d?.name || "")),
                            valueAxis = (format: string, name: string, x: boolean) => ({
                                ...axisOptions,
                                type: "value",
                                scale: true,
                                name,
                                // x title under the axis, y title above it: horizontal, never clipped
                                nameLocation: x ? "middle" : "end",
                                nameGap: x ? 26 : 12,
                                nameRotate: 0,
                                // the y title starts at the axis and runs right (centred, a long one ran off the left edge)
                                nameTextStyle: {
                                    fontSize: $U.chart.ink().size.axis,
                                    color: $U.chart.ink().axis,
                                    align: x ? "center" : "left",
                                    padding: x ? 0 : [0, 0, 0, -8],
                                },
                                axisLabel: {
                                    ...(axisOptions as any).axisLabel,
                                    formatter: (v: any) => $U.number.kpi(v, format),
                                },
                            });
                        return {
                            ...commonOptions,
                            dataset: undefined,
                            legend: { show: false },
                            tooltip: {
                                ...commonOptions.tooltip,
                                trigger: "item",
                                formatter: (p: any) =>
                                    `<b>${$U.chart.readable(p.value[2])}</b><br/>${title(xd.d)}: ${$U.number.kpi(p.value[0], xf)}<br/>${title(yd.d)}: ${$U.number.kpi(p.value[1], yf)}`,
                            },
                            grid: {
                                left: 12,
                                right: 24,
                                top: 34,
                                bottom: 34,
                                outerBoundsMode: "same",
                                outerBoundsContain: "axisLabel",
                            } as any,
                            xAxis: valueAxis(xf, title(xd.d), true),
                            yAxis: valueAxis(yf, title(yd.d), false),
                            series: [
                                {
                                    type: "scatter",
                                    data: points,
                                    symbolSize: 11,
                                    itemStyle: { color: `rgba(${rgb},0.75)`, borderColor: "#fff", borderWidth: 1 },
                                    label: {
                                        show: true,
                                        position: "top",
                                        fontSize: $U.chart.ink().size.label,
                                        color: $U.chart.ink().label,
                                        formatter: (p: any) =>
                                            top.has(p.value[2]) ? String($U.chart.readable(p.value[2])) : "",
                                    },
                                    labelLayout: { hideOverlap: true },
                                },
                            ],
                        } as EChartsInitOpts;
                    }
                }
                switch (type) {
                    case "bar":
                    case "line":
                    case "area":
                    case "combo":
                    case "scatter":
                    case "boxplot":
                    case "candle":
                        if (!isBoxPlotCandle) {
                            commonOptions.tooltip.trigger = "axis";
                            // one row per series: dot, name, value in its own unit (%, $), largest first
                            (commonOptions.tooltip as any).formatter = (params: any) =>
                                $U.chart.axisTooltip(params, dataset);
                            (commonOptions.tooltip as any).confine = true;
                            (commonOptions.tooltip as any).axisPointer = {
                                type: type == "bar" || type == "combo" ? "shadow" : "line",
                                shadowStyle: { color: "rgba(140,150,170,0.10)" },
                                lineStyle: { color: "rgba(140,150,170,0.6)", type: "dashed" },
                            };
                        }
                        /**
                         * Value axes by format: one axis when every series shares a format (labels as %, $ or
                         * numbers); a second axis on the right when a chart mixes, say, a rate with minutes, so
                         * the smaller-scale series isn't flattened against the other.
                         */
                        const valueAxes = (() => {
                            const fmt = (d: any) => d?.format || "number",
                                first = isBoxPlotCandle ? 0 : 1,
                                dims = (dataset.dimensions ?? []).slice(first) as Array<any>,
                                peak = (i: number) =>
                                    Math.max(
                                        0,
                                        ...(dataset.source ?? []).map((row: any) =>
                                            Math.abs(Number(row?.[i + first]) || 0),
                                        ),
                                    ),
                                axisFor = (format: string, right = false) => ({
                                    ...axisOptions,
                                    position: right ? "right" : "left",
                                    splitLine: right ? { show: false } : (axisOptions as any).splitLine,
                                    axisLabel: {
                                        ...(axisOptions as any).axisLabel,
                                        formatter: (value: any) => $U.number.kpi(value, format),
                                    },
                                }),
                                formats = [...new Set(dims.map(fmt))] as Array<string>;
                            // two formats (a rate next to minutes) -> one axis each
                            if (formats.length == 2)
                                return {
                                    axes: [axisFor(formats[0]), axisFor(formats[1], true)],
                                    index: (d: any) => (fmt(d) == formats[1] ? 1 : 0),
                                };
                            // same format, very different scales (7 minutes vs 400K minutes) -> the small one on the right
                            if (dims.length == 2) {
                                const [a, b] = [peak(0), peak(1)],
                                    small =
                                        a && b && Math.max(a, b) / Math.min(a, b) > 20
                                            ? a < b
                                                ? dims[0]
                                                : dims[1]
                                            : null;
                                if (small)
                                    return {
                                        axes: [axisFor(formats[0] ?? "number"), axisFor(formats[0] ?? "number", true)],
                                        index: (d: any) => (d === small ? 1 : 0),
                                    };
                            }
                            return { axes: axisFor(formats[0] ?? "number"), index: () => 0 };
                        })();
                        const isArea = type == "area",
                            // several series: thin lines only (stacked translucent fills turn into a muddy block)
                            seriesCount = Math.max(0, (dataset.dimensions?.length ?? 1) - 1),
                            isCombo = type == "combo",
                            isScatter = type == "scatter",
                            /**
                             * Ranked categories read best as horizontal bars (long names stay legible, largest on
                             * top), when the bars share one value axis.
                             */
                            isHorizontal = (() => {
                                if (type != "bar" || Array.isArray(valueAxes.axes)) return false;
                                const first = (dataset.dimensions?.[0] ?? {}) as any,
                                    labels = (dataset.source ?? []).map((row: any) => String(row?.[0] ?? ""));
                                if (first.type == "time" || labels.some((l: string) => /^\d{4}-\d{2}/.test(l)))
                                    return false;
                                const avg =
                                    labels.reduce((n: number, l: string) => n + l.length, 0) /
                                    Math.max(1, labels.length);
                                return labels.length >= 6 || avg > 9;
                            })(),
                            pointCount = dataset.source?.length ?? 0;
                        // emphasis: the categories the question is about (the first rows of the answer, before any
                        // re-sorting) are drawn in colour with their value; the rest are grey context
                        const emphasized = (() => {
                            const n = Number((view as any).emphasis) || 0;
                            if (!n || seriesCount != 1 || type != "bar") return undefined;
                            // remembered on the view: the options are rebuilt on the same, already re-sorted rows
                            const v = view as any;
                            v._emphasized ||= (dataset.source ?? []).slice(0, n).map((row: any) => String(row?.[0]));
                            return new Set<string>(v._emphasized);
                        })();
                        if (isHorizontal) {
                            const userSort =
                                widget?.display?.sort && widget.display.sort != "auto"
                                    ? widget.display.sort
                                    : widget?.display?.top
                                      ? "desc"
                                      : undefined;
                            // a horizontal category axis runs bottom-up: largest at the top by default, or the
                            // user's order (already applied, first row = top) reversed onto the axis
                            // with emphasis, the emphasized end of the ranking goes on top (the worst first when the
                            // question is about the lowest); a sort, so building the options twice gives the same order
                            const rows = [...(dataset.source ?? [])],
                                value = (r: any) => Number(r?.[1]) || 0,
                                mean = (list: Array<any>) =>
                                    list.reduce((n, r) => n + value(r), 0) / Math.max(1, list.length),
                                lowEnd =
                                    !!emphasized &&
                                    mean(rows.filter((r: any) => emphasized.has(String(r?.[0])))) < mean(rows);
                            dataset.source = userSort
                                ? rows.reverse()
                                : rows.sort((a: any, b: any) => (lowEnd ? value(b) - value(a) : value(a) - value(b)));
                        }
                        // values on both sides of zero: the category axis sits on zero and is drawn as a hairline baseline
                        const signedValues = (dataset.source ?? []).some((row: any) =>
                            (Array.isArray(row) ? row.slice(1) : []).some((v: any) => Number(v) < 0),
                        );
                        const categoryAxis = {
                            ...axisOptions,
                            ...(signedValues
                                ? {
                                      axisLine: {
                                          show: true,
                                          onZero: true,
                                          lineStyle: { opacity: 1, width: 1, color: "rgba(140,150,170,0.55)" },
                                      },
                                  }
                                : {}),
                            type: "category",
                            axisLabel: {
                                ...(axisOptions as any).axisLabel,
                                hideOverlap: true,
                                // a ranked list names every bar (up to 30); ECharts would otherwise label every other one
                                ...(isHorizontal && (dataset.source?.length ?? 0) <= 30 ? { interval: 0 } : {}),
                                formatter: (value: any) => $U.chart.axisCategoryLabel(value, dataset),
                            },
                            ...(isHorizontal ? { splitLine: { show: false } } : {}),
                        };
                        // every series named in the legend: up to 8 wrap onto extra rows instead of paging ("1/2" hides series)
                        const legendRows = (() => {
                            if (isBoxPlotCandle || seriesCount < 2 || seriesCount > 8) return 1;
                            const width = (dataset.dimensions ?? [])
                                .slice(1)
                                .reduce(
                                    (w: number, d: any) =>
                                        w +
                                        String($U.chart.valueLabel(d?.displayName || d?.name || "")).length * 6.6 +
                                        22,
                                    0,
                                );
                            return Math.max(1, Math.ceil(width / 520));
                        })();
                        return {
                            ...commonOptions,
                            legend: {
                                ...(commonOptions as any).legend,
                                ...(seriesCount >= 2 && seriesCount <= 8
                                    ? { type: "plain", left: 0, right: 0, align: "auto" }
                                    : {}),
                            },
                            boundaryGap: false,
                            // axis labels stay inside the card (no clipped "-12-31"); a second axis gets room on the right
                            grid: {
                                left: 4,
                                right: Array.isArray(valueAxes.axes) ? 4 : 12,
                                top: isBoxPlotCandle ? 12 : 34 + (legendRows - 1) * 20,
                                bottom: dataset.source.length > ZOOM_AFTER ? 62 : isBoxPlotCandle ? 8 : 30,
                                outerBoundsMode: "same",
                                outerBoundsContain: "axisLabel",
                            } as any,
                            xAxis: isHorizontal ? valueAxes.axes : categoryAxis,
                            // percentage / currency axis labels when every value series shares that format
                            yAxis: isHorizontal ? categoryAxis : valueAxes.axes,
                            // a zoom slider only when there's too much to read at once (years of months fit;
                            // Tableau, Power BI and Databricks show none by default)
                            dataZoom: dataset.source.length > ZOOM_AFTER ? dataZoom : undefined,
                            series: dataset.dimensions
                                ?.slice(isBoxPlotCandle ? 0 : 1)
                                .map((dimension: any, index: number) => {
                                    const { name, displayName, format } = dimension;
                                    const rgb = $U.chart.getSetSeriesItemRGB(
                                            name,
                                            $U.color.getRGB(colorStore, true, name),
                                            widget,
                                        ),
                                        // combo: amounts as bars on the left axis, the other unit (a rate) as a line on the
                                        // right; one unit: the first measure as bars, the rest as lines over them
                                        comboLine = Array.isArray(valueAxes.axes)
                                            ? valueAxes.index(dimension) == 1
                                            : index > 0,
                                        kind = isArea
                                            ? "line"
                                            : isCombo
                                              ? comboLine
                                                  ? "line"
                                                  : "bar"
                                              : isCandle
                                                ? "candlestick"
                                                : type,
                                        isBar = kind == "bar",
                                        column = (isBoxPlotCandle ? 0 : 1) + index,
                                        signedBars =
                                            isBar &&
                                            !isCombo &&
                                            (dataset.dimensions?.length ?? 0) - 1 == 1 &&
                                            (dataset.source ?? []).some((row: any) => Number(row?.[column]) < 0),
                                        lossColor = $U.color.isDark()
                                            ? $A.colors.diverging.dark[0]
                                            : $A.colors.diverging.light[0];
                                    return {
                                        // business name in legends and tooltips (the dimension name is a SQL alias)
                                        name: displayName || name,
                                        encode,
                                        yAxisIndex: isHorizontal ? undefined : valueAxes.index(dimension),
                                        markLine: index == 0 ? markLine : undefined,
                                        // the emphasized bars carry their value (selective direct labels, never every bar)
                                        ...(isBar && emphasized
                                            ? {
                                                  label: {
                                                      show: true,
                                                      position: isHorizontal ? "right" : "top",
                                                      fontSize: $U.chart.ink().size.label,
                                                      fontWeight: 600,
                                                      color: $U.chart.ink().label,
                                                      formatter: (p: any) =>
                                                          emphasized.has(
                                                              String(Array.isArray(p?.value) ? p.value[0] : p?.name),
                                                          )
                                                              ? $U.number.formatted(
                                                                    Array.isArray(p?.value)
                                                                        ? p.value[column]
                                                                        : p?.value,
                                                                    format,
                                                                )
                                                              : "",
                                                  },
                                              }
                                            : {}),
                                        tooltip: {
                                            valueFormatter: (value: number) => $U.number.kpi(value, format),
                                        },
                                        type: kind,
                                        barGap: "18%",
                                        barCategoryGap: "38%",
                                        barMaxWidth: 26,
                                        barMinHeight: 1,
                                        boxWidth: [10, 30],
                                        //stack: "total",
                                        itemStyle: {
                                            // 4px rounded data ends, square on the baseline
                                            borderRadius: isHorizontal ? [0, 4, 4, 0] : [4, 4, 0, 0],
                                            color: isCandle
                                                ? $U.chart.colorGradient([
                                                      [0, `rgba(${rgb},${0.6})`],
                                                      [0.5, `rgba(${rgb},${0.8})`],
                                                      [1, `rgba(${rgb},${1})`],
                                                  ])
                                                : signedBars
                                                  ? (p: any) =>
                                                        // the bad side is orange: below zero, or above it when lower is better
                                                        Number(Array.isArray(p?.value) ? p.value[column] : p?.value) <
                                                            0 !=
                                                        (widget?.display?.better == "lower")
                                                            ? lossColor
                                                            : `rgba(${rgb},0.92)`
                                                  : isBar && emphasized
                                                    ? (p: any) =>
                                                          emphasized.has(
                                                              String(Array.isArray(p?.value) ? p.value[0] : p?.name),
                                                          )
                                                              ? `rgba(${rgb},0.95)`
                                                              : $U.color.isDark()
                                                                ? $A.colors.other.dark
                                                                : $A.colors.other.light
                                                    : isBar
                                                      ? `rgba(${rgb},0.92)`
                                                      : isBoxplot
                                                        ? `rgba(${rgb},${0.05})`
                                                        : `rgb(${rgb})`,
                                            borderColor: isBoxPlotCandle ? `rgb(${rgb})` : undefined,
                                            borderWidth: isBoxPlotCandle ? 2 : undefined,
                                        },
                                        /** Line, Scatter related */
                                        smooth: 0.35,
                                        // dots only when there are few points; long series read as a clean line
                                        showSymbol: isScatter || pointCount <= 24,
                                        symbolSize: isScatter ? 14 : isCombo ? 5 : 5,
                                        lineStyle: { width: 2 },
                                        // hover: a line steps forward and the others recede a little; bars never fade
                                        emphasis: { focus: kind == "line" && seriesCount > 1 ? "series" : "none" },
                                        blur: { lineStyle: { opacity: 0.35 }, itemStyle: { opacity: 0.45 } },
                                        areaStyle:
                                            isArea && seriesCount == 1
                                                ? {
                                                      color: $U.chart.colorGradient([
                                                          [0, `rgba(${rgb},${0.16})`],
                                                          [1, `rgba(${rgb},${0})`],
                                                      ]),
                                                  }
                                                : undefined,
                                    } as BarSeriesOption | LineSeriesOption | ScatterSeriesOption | BoxplotSeriesOption;
                                }),
                        } as EChartsInitOpts;
                    case "pie":
                    case "donut":
                        const isDonut = type == "donut",
                            sliceValue = (dataset.dimensions?.[1] ?? {}) as any,
                            // a total in the middle only means something for amounts (flights, revenue), not
                            // for averages or rates: five airports' average delays don't add up to 41 minutes
                            additive = !(
                                String(sliceValue.format ?? "").startsWith("percent") ||
                                /avg|average|mean|rate|ratio|pct|percent|share/i.test(
                                    `${sliceValue.name ?? ""} ${sliceValue.displayName ?? ""}`,
                                )
                            );
                        isDonut || (commonOptions.legend.icon = "circle");
                        /**
                         * At most 7 slices plus a grey "Other": more slices cycle the palette (two categories the same
                         * colour) and become slivers no one can read. Solid colours, a 2px gap in the card's colour
                         * between slices (dataviz rules: no gradients, thin spacers).
                         */
                        const PIE_MAX = 7,
                            pieRows = [...(dataset.source as Array<Array<any>>)].sort(
                                (a, b) => (Number(b[1]) || 0) - (Number(a[1]) || 0),
                            ),
                            folded =
                                pieRows.length > PIE_MAX + 1 && additive
                                    ? [
                                          ...pieRows.slice(0, PIE_MAX),
                                          [
                                              `${$L.l341} (${pieRows.length - PIE_MAX})`,
                                              pieRows.slice(PIE_MAX).reduce((sum, r) => sum + (Number(r[1]) || 0), 0),
                                              ...pieRows[0]!.slice(2).map(() => null),
                                          ],
                                      ]
                                    : (dataset.source as Array<Array<any>>),
                            otherName = folded !== dataset.source ? String(folded[folded.length - 1]![0]) : null,
                            surface = $U.color.isDark() ? "#1d232a" : "#ffffff";
                        return {
                            ...commonOptions,
                            dataset: { ...dataset, source: folded },
                            color: folded.map(([name]) =>
                                name === otherName
                                    ? "rgb(156,163,175)"
                                    : `rgb(${$U.chart.getSetSeriesItemRGB(
                                          name as string,
                                          $U.color.getRGB(colorStore, true, name as string),
                                          widget,
                                      )})`,
                            ),
                            title:
                                isDonut && additive
                                    ? {
                                          text: $U.number.humanized(
                                              folded.reduce((prev, curr) => prev + (Number(curr[1]) || 0), 0),
                                          ),
                                          top: "45%",
                                          left: "center",
                                          textVerticalAlign: "middle",
                                          textStyle: { fontSize: 20, fontWeight: 600, color: $U.chart.ink().legend },
                                      }
                                    : undefined,
                            series: [
                                {
                                    type: "pie",
                                    center: ["50%", "54%"],
                                    radius: [isDonut ? "52%" : "0%", "72%"],
                                    encode,
                                    itemStyle: { borderRadius: 3, borderColor: surface, borderWidth: 2 },
                                    avoidLabelOverlap: true,
                                    minShowLabelAngle: 4,
                                    label: {
                                        color: $U.chart.ink().label,
                                        fontSize: $U.chart.ink().size.label,
                                        formatter: (p: any) => String($U.chart.valueLabel(p.name)),
                                    },
                                    labelLine: { smooth: 0.2, length: 8, length2: 12 },
                                    emphasis: { scaleSize: 4 },
                                } as PieSeriesOption,
                            ],
                        } as EChartsInitOpts;
                    case "sankey":
                    case "chord":
                        const isChord = type == "chord";
                        return {
                            ...commonOptions,
                            series: [
                                {
                                    type,
                                    encode,
                                    layout: "none",
                                    top: 5,
                                    bottom: 5,
                                    left: 2,
                                    nodeWidth: 5,
                                    nodeGap: 20,
                                    label: { fontSize: 11 },
                                    emphasis: { focus: "adjacency" },
                                    itemStyle: { borderRadius: 2 },
                                    lineStyle: {
                                        color: "gradient",
                                        curveness: 0.5,
                                        opacity: 0.15,
                                    },
                                    datasetIndex: 0,
                                    dataX: dataset.dimensions,
                                    data: dataset.dimensions.map((dimension) => ({
                                        ...dimension,
                                        itemStyle: {
                                            color: `rgb(${$U.chart.getSetSeriesItemRGB(
                                                dimension.name,
                                                $U.color.getRGB(colorStore, true, dimension.name),
                                                widget,
                                            )})`,
                                        },
                                    })),
                                    links: dataset.source.map(([source, target, value]) => ({ source, target, value })),
                                    center: isChord ? ["50%", "45%"] : undefined,
                                    /** Chord related */
                                    radius: ["70%", "80%"],
                                } as SankeySeriesOption | ChordSeriesOption,
                            ],
                        } as EChartsInitOpts;
                    case "gauge":
                        return {
                            ...commonOptions,
                            series: [
                                {
                                    type,
                                    encode,
                                    //name: dataset.dimensions[0].name,
                                    radius: "90%",
                                    center: ["50%", "55%"],
                                    color: `rgb(${$U.chart.getSetSeriesItemRGB(
                                        dataset.dimensions[0].name,
                                        $U.color.getRGB(colorStore, true, dataset.dimensions[0].name),
                                        widget,
                                    )})`,
                                    progress: { show: true, width: 6, roundCap: true },
                                    axisLine: { lineStyle: { width: 6 }, roundCap: true },
                                    axisTick: { show: true, length: 2, distance: 5 },
                                    axisLabel: { distance: 10, fontSize: 11, color: $U.chart.ink().axis },
                                    splitLine: { length: 6, distance: 5, lineStyle: { width: 2 } },
                                    anchor: { show: true, showAbove: true, size: 14, itemStyle: { borderWidth: 2 } },
                                    detail: {
                                        valueAnimation: true,
                                        fontSize: 20,
                                        offsetCenter: [0, "70%"],
                                        formatter: (value: number) => $U.number.fixed(value, 1) + "%",
                                    },
                                } as GaugeSeriesOption,
                            ],
                        } as EChartsInitOpts;
                    case "radar":
                        commonOptions.legend.data = dataset.source.map(([name]) => name) as Array<string>;
                        return {
                            ...commonOptions,
                            radar: {
                                center: ["50%", "44%"],
                                radius: "70%",
                                indicator: dataset.dimensions.slice(1),
                                axisNameGap: 7,
                                axisName: { fontSize: 12, color: $U.chart.ink().axis },
                            },
                            color: dataset.source.map(
                                ([name]) =>
                                    `rgb(${$U.chart.getSetSeriesItemRGB(
                                        name as string,
                                        $U.color.getRGB(colorStore, true, name as string),
                                        widget,
                                    )})`,
                            ),
                            series: [
                                {
                                    type,
                                    encode,
                                    smooth: true,
                                    symbolSize: 5,
                                    lineStyle: { width: 2, join: "round" },
                                    areaStyle: { opacity: 0.05 },
                                    data: dataset.source.map((row) => ({
                                        name: row[0],
                                        value: row.slice(1),
                                    })),
                                } as RadarSeriesOption,
                            ],
                        } as EChartsInitOpts;
                    case "funnel":
                        return {
                            ...commonOptions,
                            color: dataset.source.map(
                                ([name]) =>
                                    `rgb(${$U.chart.getSetSeriesItemRGB(
                                        name as string,
                                        $U.color.getRGB(colorStore, true, name as string),
                                        widget,
                                    )})`,
                            ),
                            series: [
                                {
                                    type,
                                    encode,
                                    left: "10%",
                                    right: "10%",
                                    gap: 1,
                                    top: 10,
                                    bottom: 35,
                                    minSize: "10%",
                                    label: { position: "inside" },
                                } as FunnelSeriesOption,
                            ],
                        } as EChartsInitOpts;
                    case "heatmap":
                        axisOptions.splitArea = { show: true };
                        const heatmapRGB = $U.chart.getSetSeriesItemRGB(
                                (dataset.dimensions.at(-1)?.name || $L.l352) as string,
                                $U.color.getRGB(
                                    colorStore,
                                    true,
                                    (dataset.dimensions.at(-1)?.name || $L.l352) as string,
                                ),
                                widget,
                            ),
                            // the values are the measure column only (the hour of day is a number too, but a category)
                            heatCol = dataset.dimensions.length - 1,
                            heatmapValues = (dataset.source as Array<Array<any>>)
                                .map((row) => Number(row?.[heatCol]))
                                .filter((value) => !isNaN(value)),
                            heatLo = Math.min(...heatmapValues),
                            heatHi = Math.max(...heatmapValues),
                            // a signed measure: diverging around zero, the scale symmetric so zero is the grey middle
                            heatSigned = heatLo < 0 && heatHi > 0,
                            heatAbs = Math.max(Math.abs(heatLo), Math.abs(heatHi));
                        // category order: numbers (hours) numerically, everything else as the query ordered it. The
                        // category columns become text, or ECharts would read hour 10 as the 11th row.
                        const heatSource = (dataset.source as Array<Array<any>>).map((row) =>
                                Array.isArray(row)
                                    ? row.map((v, i) => (i < heatCol && typeof v == "number" ? String(v) : v))
                                    : row,
                            ),
                            heatDataset = {
                                ...dataset,
                                source: heatSource,
                                dimensions: (dataset.dimensions as Array<any>).map((d, i) =>
                                    i < heatCol && typeof d == "object" ? { ...d, type: "ordinal" } : d,
                                ),
                            };
                        const heatAxis = (field: any) => {
                            const at = dataset.dimensions.findIndex(
                                    (d: any) =>
                                        (typeof d == "object" ? d?.name : d) ==
                                        (Array.isArray(field) ? field[0] : field),
                                ),
                                seen =
                                    at < 0
                                        ? []
                                        : [...new Set((dataset.source as Array<Array<any>>).map((r) => r?.[at]))];
                            const numeric = seen.length && seen.every((v) => v !== null && v !== "" && !isNaN(Number(v)));
                            return {
                                ...(numeric ? { data: [...seen].sort((a, b) => Number(a) - Number(b)).map(String) } : {}),
                                // every category labelled (ECharts' auto interval hid "-", "+" beside a long one), short
                                // ones in full, long ones cut; a blank value reads "(blank)" instead of no label
                                axisLabel: {
                                    ...(axisOptions as any).axisLabel,
                                    ...(seen.length <= 24 ? { interval: 0 } : {}),
                                    width: 90,
                                    overflow: "truncate",
                                    formatter: (v: any) => (v === null || v === undefined || String(v).trim() === "" || v === "null" ? $L.l6208 : $U.chart.valueLabel(v)),
                                },
                            };
                        };
                        return {
                            ...commonOptions,
                            dataset: heatDataset,
                            xAxis: {
                                ...axisOptions,
                                type: "category",
                                ...heatAxis((encode as any)?.x ?? dataset.dimensions[0]?.name),
                            },
                            yAxis: {
                                ...axisOptions,
                                type: "category",
                                ...heatAxis((encode as any)?.y ?? dataset.dimensions[1]?.name),
                            },
                            grid: {
                                left: 10,
                                right: 64,
                                top: 4,
                                bottom: 25,
                                outerBoundsMode: "same",
                                outerBoundsContain: "axisLabel",
                            } as any,
                            visualMap: {
                                min: heatSigned ? -heatAbs : heatLo,
                                max: heatSigned ? heatAbs : heatHi,
                                calculable: true,
                                orient: "vertical",
                                right: 0,
                                top: "center",
                                itemHeight: 120,
                                itemWidth: 12,
                                inRange: {
                                    // magnitude is one hue, light to dark (the sequential ramp), unless the owner picked a colour
                                    color: widget?.series?.find(
                                        ({ id }) => id == (dataset.dimensions.at(-1)?.name || $L.l352),
                                    )?.custom
                                        ? [`rgba(${heatmapRGB},${0.1})`, `rgb(${heatmapRGB})`]
                                        : heatSigned
                                          ? // lower is better (a delay): below zero is the good, blue side
                                            ((d: Array<string>) =>
                                                widget?.display?.better == "lower" ? [...d].reverse() : d)(
                                                $U.color.isDark()
                                                    ? $A.colors.diverging.dark
                                                    : $A.colors.diverging.light,
                                            )
                                          : $U.color.isDark()
                                            ? $A.colors.sequential.dark
                                            : $A.colors.sequential.light,
                                },
                                formatter: (value) => $U.number.humanized(value as any),
                            } as VisualMapComponentOption,
                            series: [
                                {
                                    type,
                                    encode,
                                    // the value in each cell when the grid is small enough to read it: dark ink on
                                    // light cells, white on dark ones (the ramp runs light->dark in light mode, dark->light in dark)
                                    label: {
                                        show: dataset.source.length <= 48,
                                        fontSize: 11,
                                        formatter: (p: any) => {
                                            const v = Array.isArray(p.value) ? p.value[p.value.length - 1] : p.value,
                                                format = (dataset.dimensions?.at(-1) as any)?.format,
                                                min = Math.min(...heatmapValues),
                                                max = Math.max(...heatmapValues),
                                                t = max > min ? (Number(v) - min) / (max - min) : 0,
                                                darkCell = heatSigned
                                                    ? Math.abs(Number(v)) / (heatAbs || 1) > 0.55
                                                    : $U.color.isDark()
                                                      ? t < 0.6
                                                      : t > 0.45;
                                            return `{${darkCell ? "w" : "d"}|${$U.number.formatted(v, format)}}`;
                                        },
                                        rich: {
                                            w: { color: "#ffffff", fontSize: 11, fontWeight: 600 },
                                            d: { color: "#1d2230", fontSize: 11, fontWeight: 600 },
                                        },
                                    },
                                } as HeatmapSeriesOption,
                            ],
                        } as EChartsInitOpts;
                    case "tree":
                    case "treemap":
                    case "sunburst":
                        const isTree = type == "tree",
                            isTreemap = type == "treemap",
                            isSunburst = type == "sunburst";
                        isTree &&
                            tree.forEach((item) =>
                                item.children?.forEach((child, index) => index % 2 === 1 && (child.collapsed = true)),
                            );
                        return {
                            ...commonOptions,
                            color: tree.map(
                                ({ name }) =>
                                    `rgb(${$U.chart.getSetSeriesItemRGB(
                                        name,
                                        $U.color.getRGB(colorStore, true, name),
                                        widget,
                                    )})`,
                            ),
                            series: [
                                {
                                    type,
                                    data: tree,
                                    sort: null as any, //Disable auto sort
                                    ...(isTreemap
                                        ? { left: 0, right: 0, top: 0, bottom: 30 } //treemap
                                        : { top: "1%", left: "10%", bottom: "1%", right: "20%" }), //tree
                                    radius: [10, "95%"],
                                    center: ["50%", "50%"],
                                    itemStyle: {
                                        borderRadius: 4,
                                        borderWidth: isSunburst ? 2 : 0.5,
                                        ...(isTreemap ? { borderColor: "none" } : {}),
                                    },
                                    breadcrumb: {
                                        height: 20,
                                        bottom: 0,
                                        itemStyle: { textStyle: { fontSize: 12 } },
                                    },
                                    // readable names on the shapes ("major_hub" -> "Major hub"); data keeps the raw value
                                    label: { formatter: (p: any) => String($U.chart.readable(p.name)) },
                                    upperLabel: { formatter: (p: any) => String($U.chart.readable(p.name)) },
                                    ...(isTree
                                        ? {
                                              /** Tree Related */
                                              initialTreeDepth: 2,
                                              leaves: {
                                                  label: {
                                                      position: "right",
                                                      verticalAlign: "middle",
                                                      align: "left",
                                                  },
                                              },
                                              label: {
                                                  position: "left",
                                                  verticalAlign: "middle",
                                                  align: "right",
                                                  fontSize: 11,
                                                  formatter: (p: any) => String($U.chart.readable(p.name)),
                                              },
                                          }
                                        : {}),
                                } as TreemapSeriesOption | SunburstSeriesOption | TreeSeriesOption,
                            ],
                        } as EChartsInitOpts;
                    case "bubble":
                        const groupedBubble = dataset.source.reduce((acc, curr) => {
                            const first = curr[0] as string;
                            let firstSet = acc.find((obj: any) => obj.name === first) as Record<string, any>;
                            if (!firstSet) {
                                firstSet = { name: first, data: [] };
                                acc.push(firstSet as any);
                            }
                            firstSet.data.push(curr.slice(1));
                            return acc;
                        }, []) as unknown as Array<{ name: string; data: Array<string | number> }>;
                        return {
                            ...commonOptions,
                            grid: { left: 0, right: 0, top: 10, bottom: 50 },
                            xAxis: { ...axisOptions, type: "category" },
                            yAxis: axisOptions,
                            dataZoom: dataset.source.length > $V.sizes.chart.series ? dataZoom : undefined,
                            series: groupedBubble.map(({ name, data }) => {
                                const rgb = $U.chart.getSetSeriesItemRGB(
                                    name,
                                    $U.color.getRGB(colorStore, true, name),
                                    widget,
                                );
                                return {
                                    name,
                                    data,
                                    type: "scatter",
                                    encode: {
                                        x: 2, // Income
                                        y: 1, // LifeExpectancy
                                        tooltip: [1, 2],
                                    },
                                    symbolSize: (data: any) => Math.sqrt(data[3]) / 5e2,
                                    color: $U.chart.colorGradient(
                                        [
                                            [0, `rgba(${rgb},${0.2})`],
                                            [1, `rgba(${rgb},${1})`],
                                        ],
                                        "radial",
                                    ),
                                };
                            }),
                        } as EChartsInitOpts;
                    case "graph":
                        commonOptions.legend.icon = "circle";
                        const graphNumbers = graph.nodes.map((node) => node.value),
                            graphMin = Math.min(...graphNumbers),
                            graphMax = Math.max(...graphNumbers);
                        graph.nodes.forEach(
                            (node) => ((node as any).symbolSize = $U.number.mapToRange(node.value, graphMin, graphMax)),
                        );
                        return {
                            ...commonOptions,
                            series: [
                                {
                                    type,
                                    data: graph.nodes,
                                    links: graph.links,
                                    categories: graph.categories.map((category) => {
                                        const rgb = $U.chart.getSetSeriesItemRGB(
                                            category.name,
                                            $U.color.getRGB(colorStore, true, category.name),
                                            widget,
                                        );
                                        return {
                                            ...category,
                                            itemStyle: {
                                                color: $U.chart.colorGradient(
                                                    [
                                                        [0, `rgba(${rgb},${0.5})`],
                                                        [0.5, `rgba(${rgb},${1})`],
                                                        [1, `rgba(${rgb},${0.5})`],
                                                    ],
                                                    "radial",
                                                ),
                                            },
                                        };
                                    }),
                                    layout: "force",
                                    force: { repulsion: 200, edgeLength: [70, 140], gravity: 0.1 },
                                    roam: true,
                                    label: { show: true, position: "right" },
                                    lineStyle: { color: "source", curveness: 0.1 },
                                } as GraphSeriesOption,
                            ],
                        } as EChartsInitOpts;
                    default:
                        return fallback;
                }
            } else {
                return fallback;
            }
        },
    },
    /** Data tools */
    data: {
        isTabular: (item?: VPTypeRepositories.RepositoryCompound) =>
            item?.type == "table" || item?.type == "view" || item?.type == "procedure",
        isFoundation: (item?: VPTypeRepositories.RepositoryCompound) =>
            item?.type == "table" ||
            item?.type == "view" ||
            item?.type == "procedure" ||
            item?.type == "file" ||
            item?.type == "api" ||
            item?.type == "dashboard",
        isContainer: (item?: VPTypeRepositories.RepositoryCompound) =>
            item?.type == "database" || item?.type == "catalog" || item?.type == "schema",
        isChart: (type?: VPTypeData.DashboardType) =>
            type == "area" ||
            type == "bar" ||
            type == "boxplot" ||
            type == "bubble" ||
            type == "candle" ||
            type == "chord" ||
            type == "combo" ||
            type == "funnel" ||
            type == "gauge" ||
            type == "graph" ||
            type == "heatmap" ||
            type == "line" ||
            type == "pie" ||
            type == "donut" ||
            type == "radar" ||
            type == "sankey" ||
            type == "scatter" ||
            type == "sunburst" ||
            type == "tree" ||
            type == "treemap",
        queryType: ({ entity, from }: VPTypeExplorer.Query["source"]) => {
            // a saved query whose product, table or connection was deleted has no entity: no type (never a crash)
            if (!entity) return undefined;
            switch (from) {
                case "connection":
                    return entity.platform.type;
                case "repository":
                    return entity.type;
                case "product":
                    if (entity.kit == "asset") return entity.repository.type;
                    if (entity.assets?.some(({ repository }) => $U.data.isTabular(repository))) return "table";
                    return "360";
            }
        },
        toCSV: (table?: VPTypeExplorer.ResultTable) => {
            if (!table) return "";
            const headers = table.columns.map((column) => column.name),
                escape = (value: string | null | undefined) =>
                    value == null ? "" : `"${String(value).replace(/"/g, '""')}"`,
                csvLines = [];
            csvLines.push(headers.join(","));
            for (const row of table.rows) {
                const line = row.map((cell) => escape(cell)).join(",");
                csvLines.push(line);
            }
            return csvLines.join("\n");
        },
    },
    /** Open or close toast notifications. */
    toast: {
        open: (attributes: VPTypeApp.ToastAttributes = {}) => {
            const toasts = $V.toasts.list;
            attributes.only && toasts.clear();
            toasts.set((attributes.key = $U.random.id()), attributes);
            console.log("toast_attributes", attributes);
        },
    },
    /** Open or close modals and drawers in the dialog list. */
    dialog: {
        open: async <T>(component: m.ComponentTypes<T>, attributes = {} as T & VPTypeApp.DialogAttributes) => {
            /** Close any floatings */
            $V.floatings.list.clear();
            const _screenFallback = {
                id: (component as any)._id || $U.random.id(),
                mode: "modal",
                controls: false,
                max: false,
                only: false,
                size: $V.sizes.dialog.fallback as VPTypeEnums.WidthNamed,
            };
            attributes.key = _screenFallback.id;
            attributes._screen || (attributes._screen = {});
            attributes._status || (attributes._status = {});
            $U.object.merge(attributes._screen, _screenFallback);
            attributes._screen.only && $V.dialogs.list.clear();
            $V.dialogs.list.set(attributes._screen.id as string, { component, attributes });
            $V.dialogs.wrapper?.show();
            await $U.dom.nextFrame();
            m.redraw();
        },
        close: async (attributes?: VPTypeApp.DialogAttributes, all?: false) => {
            const dialogs = $V.dialogs.list;
            all ? dialogs.clear() : dialogs.delete(attributes?._screen?.id || Array.from(dialogs.keys()).pop() || "");
            dialogs.size || $V.dialogs.wrapper?.close();
            await $U.dom.nextFrame();
            m.redraw();
        },
        useEscapeKey: () =>
            $U.events.set(
                ["keydown"],
                $V.events,
                (event) => (event as KeyboardEvent).key === "Escape" && $U.dialog.close(),
            ),
    },
    /** Local storage management */
    storage: {
        get: <K extends keyof typeof $V.storage>(key: K) => {
            try {
                Object.assign($V.storage, JSON.parse(window.localStorage.getItem($V.appSlang) || ""));
            } catch (_) {}
            return $V.storage[key];
        },
        set: <K extends keyof typeof $V.storage>(key: K, value: (typeof $V.storage)[K]) => {
            $V.storage[key] = value;
            window.localStorage.setItem($V.appSlang, JSON.stringify($V.storage));
        },
    },
    /** Theme controller. */
    theme: {
        set: (mode?: VPTypeEnums.Theme | false, closeFloating?: boolean) => {
            /** Update direct UI & state. */
            const isDark = mode
                ? mode == "dark"
                : mode === false || $U.storage.get("theme_system")
                  ? window?.matchMedia("(prefers-color-scheme: dark)").matches
                  : $U.storage.get("theme_dark");
            document.documentElement.dataset.theme = isDark ? "dark" : "light";
            mode == undefined || $U.storage.set("theme_system", !mode);
            $U.storage.set("theme_dark", isDark);

            /** Update package instances. */
            monaco.editor.setTheme(isDark ? "vp-dark" : "vp-light");
            $V.charts.forEach((chart) => chart.setTheme(isDark ? "dark" : "default"));
            $V.maps.instances.forEach(({ dark, light, map }) => {
                map.removeLayer(isDark ? light : dark);
                (isDark ? dark : light).addTo(map);
            });
            closeFloating && document.body.click();
            $U.dom.redraw();
        },
        swap: () => $U.theme.set($V.storage.theme_dark ? "light" : "dark"),
        monaco: () => {
            /** token colours meet WCAG AA (4.5:1) on the editor background in both themes */
            const vpMonacoLight = {
                    base: "vs",
                    inherit: true,
                    rules: [
                        {
                            token: postfixTokenClass(TokenClassConsts.COMMENT), //                                  Ash Italic
                            foreground: "6b7280",
                            fontStyle: "italic",
                        },
                        {
                            token: postfixTokenClass(TokenClassConsts.DELIMITER), //                                Black Bold
                            foreground: "000000",
                            fontStyle: "bold",
                        },
                        { token: postfixTokenClass(TokenClassConsts.IDENTIFIER), foreground: "093248" }, //         Dark Blue
                        { token: postfixTokenClass(TokenClassConsts.KEYWORD), foreground: "005ce6" }, //            Blue
                        { token: postfixTokenClass(TokenClassConsts.OPERATOR_KEYWORD), foreground: "1f7a50" }, //   Green
                        { token: postfixTokenClass(TokenClassConsts.KEYWORD_SCOPE), foreground: "5a6f00" }, //      Lemon Dark
                        { token: postfixTokenClass(TokenClassConsts.PREDEFINED), foreground: "9a2fc0" }, //         Purple
                        { token: "number", foreground: "c81010" }, //                                               Red
                        { token: "string.sql", foreground: "b45309" }, //                                           Orange
                    ],
                    colors: {
                        "editor.background": "#fbfbfb00", //Transparent(last 00)
                        "editorLineNumber.foreground": "#7c8699",
                        "editorLineNumber.activeForeground": "#000000",
                    },
                } as monaco.editor.IStandaloneThemeData,
                vpMonacoDark = {
                    base: "vs-dark",
                    inherit: true,
                    rules: [
                        {
                            token: postfixTokenClass(TokenClassConsts.COMMENT), //                                  Ash Italic
                            foreground: "8b95a8",
                            fontStyle: "italic",
                        },
                        {
                            token: postfixTokenClass(TokenClassConsts.DELIMITER), //                                White Bold
                            foreground: "ffffff",
                            fontStyle: "bold",
                        },
                        { token: postfixTokenClass(TokenClassConsts.IDENTIFIER), foreground: "b7e6ff" }, //         Light Blue
                        { token: postfixTokenClass(TokenClassConsts.KEYWORD), foreground: "4aa8f5" }, //            Blue
                        { token: postfixTokenClass(TokenClassConsts.OPERATOR_KEYWORD), foreground: "2ab589" }, //   Green
                        { token: postfixTokenClass(TokenClassConsts.KEYWORD_SCOPE), foreground: "aab32d" }, //      Lemon Light
                        { token: postfixTokenClass(TokenClassConsts.PREDEFINED), foreground: "c77fe0" }, //         Purple
                        { token: "number", foreground: "ef6b6b" }, //                                               Red
                        { token: "string.sql", foreground: "ffb637" }, //                                           Orange
                    ],
                    colors: {
                        "editor.background": "#1b202600", //Transparent(last 00)
                        "editorLineNumber.foreground": "#7a8396",
                        "editorLineNumber.activeForeground": "#ffffff",
                    },
                } as monaco.editor.IStandaloneThemeData;

            monaco.editor.defineTheme("vp-light", vpMonacoLight);
            monaco.editor.defineTheme("vp-dark", vpMonacoDark);
        },
    },
    /** Events tools of delegated actions. */
    events: {
        set: (
            types: Array<keyof HTMLElementEventMap>,
            store: VPTypeApp.EventsStore,
            action?: VPTypeApp.EventsStore["types"][string]["listener"],
            id: string = $U.random.id(),
            propagate = false,
            redraw = true,
        ) => {
            for (const type of types) {
                store.types[type] = store.types[type] ?? {
                    propagate,
                    attached: false,
                    listener(event) {
                        store.types[type].propagate || event.stopPropagation();
                        const delegates = store.types[type].delegates;
                        if (delegates.size) {
                            for (const action of delegates.values()) {
                                action(event);
                            }
                            redraw && $U.dom.redraw();
                            //console.log("running delegates...", type, store.element);
                        }
                    },
                    delegates: new Map(),
                };
                action && store.types[type].delegates.set(id, action);
            }
            return {
                attach: () => $U.events.attach(store),
            };
        },
        remove: (types: Array<keyof HTMLElementEventMap>, store: VPTypeApp.EventsStore, id: string, clean = false) => {
            for (const type of types) {
                const delegates = store.types[type]?.delegates;
                delegates?.delete(id);
                if (clean && !delegates?.size) {
                    store.element?.removeEventListener(type, store.types[type].listener);
                    delete store.types[type];
                }
            }
        },
        attach: (store: VPTypeApp.EventsStore) => {
            for (const [type, event] of Object.entries(store.types)) {
                if (!event.attached) {
                    store.element?.addEventListener(type, event.listener);
                    event.attached = true;
                }
            }
            //$U.dom.redraw();
        },
        detach: (store: VPTypeApp.EventsStore) => {
            for (const [type, { listener }] of Object.entries(store.types)) {
                store.element?.removeEventListener(type, listener);
                delete store.types[type];
            }
            //$U.dom.redraw();
        },
        nobubble: (event: Event) => event.stopImmediatePropagation(),
    },
    /**
     * Mithril component helpers.
     * Refer https://mithril.js.org/jsx.html
     * Force TypeScript to treat components as valid JSX components
     */
    component: {
        closure: <T>(create: m.ClosureComponent<T>) =>
            create as any as (attrs: T & m.CommonAttributes<T, unknown>) => JSX.Element,
        pojo: <T>(create: m.Component<T>) =>
            create as any as (attrs: T & m.CommonAttributes<T, unknown>) => JSX.Element,
    },
    /** List data selection state. */
    selection: <T>(entity: Array<T>, selector = "id"): VPTypeApp.ListSelection<T> => ({
        set: new Set(),
        all(id = selector) {
            (entity || []).forEach((item) => this.set.add((item as Record<string, any>)[id]));
        },
        get(id = selector) {
            const size = this.set.size,
                list = entity || [];
            return {
                any: !!size,
                odd: !!size && size < list.length,
                all: size > 0 && size === list.length,
                list: list.filter((item) => this.set.has((item as Record<string, any>)[id])),
            };
        },
        update: (latest: typeof entity) => (entity = latest),
        reset() {
            this.set.clear();
        },
    }),
    /** HTTP calls and resource archetype methods. */
    http: {
        /** Generic network call & triggers a redraw. */
        fetch: async <T = any>(options: VPTypeApp.RequestOptions<T>) => {
            const status = options.status,
                statuses = (Array.isArray(status) ? status : [status]).filter((status) => !!status);
            statuses.forEach((status) => (status.busy = true));
            $V.fetching = true;
            return m
                .request(options)
                .then((response) => Promise.resolve(response))
                .catch((e) => {
                    // a deactivated person: remember why for the sign-in page, whichever call (app start, background)
                    // saw it first; the 401 redirect itself happens in query()
                    if (e?.code == 401 && e?.response?.code == "account_deactivated")
                        try {
                            sessionStorage.setItem("vp_auth_notice", "deactivated");
                        } catch {}
                    // the session still needs its second sign-in step: go to the code screen, no error toast
                    if (e?.code == 403 && e?.response?.code == "mfa_required") {
                        statuses.forEach((status) => (status.error = undefined));
                        if (!m.route.get()?.startsWith("/mfa")) {
                            try {
                                sessionStorage.setItem("vp_mfa_return", m.route.get() || "/");
                            } catch {}
                            m.route.set("/mfa");
                        }
                        return Promise.reject(e);
                    }
                    // a request the server refused for a reason the person can act on: say that reason, not "something went wrong"
                    const reason = [400, 403, 409, 422].includes(e?.code)
                            ? (e?.response?.message ?? e?.response?.error)
                            : undefined,
                        message = options.error
                            ? options.error(e)
                            : typeof reason == "string" && reason
                              ? reason
                              : $L.l104;
                    // no access: a calm notice with the reason (no technical details), shown once a minute, not an error
                    const quiet = e.code == 403 && !options.error;
                    if (quiet && !options.background) {
                        const seen = (($U as any)._noAccessSeen ??= new Map<string, number>()) as Map<string, number>,
                            text = typeof reason == "string" && reason ? reason : $L.l4462;
                        if (Date.now() - (seen.get(text) ?? 0) > 60_000) {
                            seen.set(text, Date.now());
                            $U.toast.open({ type: "warning", message: text });
                        }
                    }
                    e.code == 401 ||
                        quiet ||
                        options.background ||
                        $U.toast.open({
                            type: "error",
                            message,
                            data: {
                                time: new Date(),
                                code: e.code,
                                path: options.url,
                                params: JSON.stringify(options.params, null, 4),
                                method: options.method,
                                request: JSON.stringify(options.body, null, 4),
                                response: JSON.stringify(e, null, 4),
                            },
                        });
                    statuses.forEach((status) => (status.error = message));
                    return Promise.reject(e);
                })
                .finally(() => {
                    $V.fetching = false;
                    statuses.forEach((status) => {
                        status.busy = false;
                        status.touched = true;
                    });
                    $U.dom.redraw(); //Safe redraw after next frame
                });
        },
        /** API bounded routes query. */
        query: async <T = any>(options: VPTypeApp.RequestOptions<T>) => {
            const isProto = options.url.startsWith("/proto"),
                getUrl = () => {
                    if (isProto) {
                        const id = options.params?.id,
                            isIdJson = id?.endsWith?.(".json");
                        return isIdJson ? "/" + options.url.split("/").slice(1, -1).join("/") + "/" + id : options.url;
                    } else {
                        return $V.api.endpoints.root + options.url;
                    }
                };
            return $U.http
                .fetch(
                    Object.assign(options, {
                        url: getUrl(),
                        withCredentials: true,
                    }),
                )
                .catch((e) => {
                    /** Status codes & related actions */
                    switch (e.code) {
                        case 400: //Bad Request
                            break;
                        case 401: //Unauthorized
                            console.log("Unauthorized");
                            // a deactivated person: the sign-in page explains why instead of just showing the buttons
                            if (e?.response?.code == "account_deactivated")
                                try {
                                    sessionStorage.setItem("vp_auth_notice", "deactivated");
                                } catch {}
                            m.route.set($V.routes.list.auth);
                            break;
                        case 403: //Forbidden
                        case 404: //Not Found
                        case 500: //Internal Server Error
                        case 502: //Bad Gateway
                        case 503: //Service Unavailable
                            break;
                    }
                    return Promise.reject(e);
                });
        },
        /** Deduplicate concurrent get() calls on the same archetype state. */
        ensure: (state: VPTypeApp.ArchetypeStateAny, args: Parameters<VPTypeApp.ArchetypeStateAny["get"]>[0] = {}) => {
            if (state.loading || state.picking) return state.response;
            state.picking = true;
            return state.get(args as any).finally(() => delete state.picking);
        },
        /** Stateful management for document resource archetypes (JSON object). */
        document: <T>({ path, params = {}, status, options: choices = {} }: VPTypeApp.ArchetypeInputs) => {
            const state = {
                path,
                params,
                meta: {},
                data: null,
                clone: null,
                loading: false,
                touched: false,
                get: (args = {}) => {
                    const { drop, options = choices, delegate = true, callbefore, callback } = args;
                    drop && (state.data = undefined);
                    callbefore?.(state);
                    options.background === true || (state.loading = true);
                    m.redraw();
                    return (state.response = $U.http
                        .query({
                            status: delegate ? status : undefined,
                            url: state.path,
                            params: state.params,
                            config: (xhr: XMLHttpRequest) => (state.xhr = xhr),
                            ...options,
                        })
                        .then((payload: any) => {
                            const data = payload?.data || payload;
                            if (!data) return Promise.reject(data);
                            Object.assign(state.meta as {}, payload?.meta);
                            state.data = data;
                            state.clone = $U.object.clone(state.data);
                            callback?.(state);
                            delete state.error;
                            return Promise.resolve(data as T);
                        })
                        .catch((e) => Promise.reject((state.error = e)))
                        .finally(() => {
                            state.loading = false;
                            state.touched = true;
                        }));
                },
            } as VPTypeApp.ArchetypeState<T>;
            return state;
        },
        collection: <T>({ path, params = {}, status, route }: VPTypeApp.ArchetypeInputs) => {
            const fallback: Array<T> = [],
                resolved = $V.routes.resolved,
                state = {
                    id: $U.random.id(),
                    path,
                    route,
                    params: {},
                    meta: {},
                    data: fallback,
                    clone: fallback,
                    done: false,
                    loading: false,
                    touched: false,
                    selection: $U.selection(fallback),
                    get: (args = {}) => {
                        const {
                            drop,
                            options = {},
                            delegate = true,
                            reset = true,
                            callbefore,
                            callback,
                            page,
                            except,
                        } = args;
                        if (page && state.id != resolved.state?.id) return;
                        callbefore?.(state);
                        options.background === true || (state.loading = true);
                        m.redraw();
                        drop && reset && !page && initialize.params(except); //After redraw (not to loose loaded data)
                        return (state.response = $U.http
                            .query({
                                status: delegate ? status : undefined,
                                url: state.path,
                                params: state.params,
                                config: (xhr: XMLHttpRequest) => (state.xhr = xhr),
                                ...options,
                            })
                            .then((payload: any) => {
                                const data = payload?.data || payload || [];
                                if (!data) return Promise.reject(data);
                                drop && initialize.data();
                                data.length < (state.params?.[$V.parameters.queries.limit] as number)
                                    ? (state.done = true)
                                    : drop || (state.params[$V.parameters.queries.skip] += data.length || 0);
                                Object.assign(state.meta as {}, payload?.meta, { count: data?.length || 0 });
                                state.data?.push(...data);
                                state.clone = $U.object.clone(state.data);
                                state.selection?.update(state.data || []);
                                callback?.(state);
                                delete state.error;
                                return Promise.resolve(state.data as Array<T>);
                            })
                            .catch((e) => Promise.reject((state.error = e)))
                            .finally(() => {
                                state.loading = false;
                                state.touched = true;
                            }));
                    },
                } as VPTypeApp.ArchetypeState<T, true>,
                initialize = {
                    data: () => {
                        $U.object.clear(state.meta);
                        state.data = state.clone = [];
                        state.loading = state.touched = state.done = false;
                        state.selection = $U.selection(state.data);
                    },
                    params: (except?: Array<string>) => {
                        $U.object.clear(state.params, except);
                        Object.assign(state.params, {
                            [$V.parameters.queries.limit]: $V.sizes.collection.limit,
                            ...params,
                            [$V.parameters.queries.skip]: $V.sizes.collection.skip,
                        });
                    },
                };
            initialize.data();
            initialize.params();
            route && (resolved.state = state as any);
            return state;
        },
    },
    /** Authentication & Authorization tools */
    auth: {
        getAndSetUser: () =>
            $U.http.query({ url: $V.api.endpoints.users.me }).then((response) => {
                const user = response?.data || response;
                $V.user.me = user;
                return user;
            }),
        getAndSetRole: () =>
            $U.http
                .query({
                    url: $V.api.endpoints.roles.document,
                    params: { id: $V.user.me.role?.id },
                })
                .then((response) => ($V.user.role = response?.data || response)),
        login: () =>
            $U.auth
                .getAndSetUser()
                .then($U.auth.getAndSetRole)
                .then(() => ($V.user.logged = true)),
        logout: () => {
            $V.user.loggingOut = true;
            return $U.http
                .query({ url: $V.api.auth.logout, method: "POST" })
                .then(() => {
                    m.route.set($V.routes.list.auth);
                    $V.user.logged = false;
                })
                .finally(() => ($V.user.loggingOut = false));
        },
        can: (
            permissionKey?: string,
            scopeKey?: string,
            entity?: VPTypeEntities.Basic | VPTypeWorkflows.WorkflowLight,
        ) => {
            /** Proto case (localhost no longer bypasses: what you see follows your role, as in production) */
            if ($V.api.isProto) return true;
            /** Params missing case */
            if (!permissionKey || !(scopeKey || entity)) return false;
            /** Permission case */
            const role = $V.user.role,
                allowedKeys = new Set<string>(),
                entityPermissions = entity?.permissions;
            // Everything the person holds now (role + permissions added for them), as the server sees it
            const effective = ($V.user.me as any)?.effective as Array<string> | undefined;
            if (scopeKey && effective?.includes(`${scopeKey}:${permissionKey}`)) return true;
            // From role
            if (role) {
                let scopeInRole = undefined,
                    roleScopes = role.scopes;
                for (let i = 0; i < roleScopes.length; i++) {
                    if (roleScopes[i].key == scopeKey) {
                        scopeInRole = roleScopes[i];
                        break;
                    }
                }
                if (scopeInRole) {
                    const scopePermissions = scopeInRole.permissions;
                    for (let i = 0; i < scopePermissions.length; i++) {
                        allowedKeys.add(scopePermissions[i].key);
                    }
                }
            }
            // From entity
            if (entityPermissions) {
                for (let i = 0; i < entityPermissions.length; i++) {
                    allowedKeys.add(entityPermissions[i].key);
                }
            }
            return allowedKeys.has(permissionKey);
        },
    },
    /** SignalR socket connection tools */
    socket: {
        disconnect: (hub: VPTypeApp.HubInstance) => {
            hub.closed = true;
            hub.waiting = hub.connected = false;
            clearTimeout(hub.retryTimer);
            hub.retryTimer = undefined;
            clearTimeout(hub.waitTimer);
            hub.waitTimer = undefined;
            const { connection } = hub;
            hub.connection = undefined;
            connection?.stop().catch(() => {});
        },
        /** the person asked to connect again (the automatic retries gave up): "Connecting" again, and start over */
        reconnect: (hub: VPTypeApp.HubInstance) => {
            clearTimeout(hub.retryTimer);
            hub.retryTimer = undefined;
            hub.error = null;
            // a connection that never started, or is still retrying on its own, is replaced by a fresh one
            // (its events are ignored from now on: the handlers check that they still belong to hub.connection)
            const old = hub.connection;
            if (old && old.state !== HubConnectionState.Connected) {
                hub.connection = undefined;
                old.stop().catch(() => {});
            }
            return $U.socket.connect(hub, true);
        },
        connect: (hub: VPTypeApp.HubInstance, manual = false) => {
            if (manual) hub.gaveUp = false;
            // "Connecting" never lasts longer than this: after it the input says "Not connected" and Reconnect works.
            // A dead connection is noticed after the client's own 30 s server timeout, so 30 + 45 stays inside 90 s.
            const MAX_WAIT = 45000;
            const wait = () => {
                    if (hub.gaveUp) return;
                    hub.waiting = true;
                    if (hub.waitTimer) return;
                    hub.waitTimer = setTimeout(() => {
                        hub.waitTimer = undefined;
                        if (hub.closed || hub.connected) return;
                        hub.gaveUp = true;
                        hub.waiting = false;
                        m.redraw();
                    }, MAX_WAIT);
                },
                ready = (connection: HubConnection) => {
                    clearTimeout(hub.waitTimer);
                    hub.waitTimer = undefined;
                    hub.gaveUp = false;
                    const transport = hubTransport(connection);
                    if (transport == "LongPolling")
                        console.warn("hub_transport", hub.url, transport, "(fell back to long polling: it can miss the server's timeout under load)");
                    else console.info("hub_transport", hub.url, transport);
                },
                listen = (args: Omit<Parameters<typeof $U.socket.listen>[0], "hub">) =>
                    $U.socket.listen({ hub, ...args }),
                bind = () => hub.listen?.(),
                retry = (fn: () => void, delay = $V.sizes.chat.retry) => {
                    clearTimeout(hub.retryTimer);
                    hub.retryTimer = setTimeout(() => !hub.closed && fn(), delay);
                },
                start = (delay = $V.sizes.chat.retry) => {
                    const connection = hub.connection;
                    if (!connection || hub.closed || connection.state !== HubConnectionState.Disconnected) return;
                    wait();
                    hub.connected = false;
                    connection
                        .start()
                        .then(() => {
                            if (hub.closed || hub.connection !== connection)
                                return void connection.stop().catch(() => {});
                            hub.connected = true;
                            hub.waiting = false;
                            hub.error = null;
                            ready(connection);
                            hub.onconnect?.(connection);
                            bind();
                            m.redraw();
                        })
                        .catch((error) => {
                            // a page that disconnects and reconnects quickly (route change, remount) stops the first
                            // connection mid-negotiation: that FailedToNegotiate belongs to a replaced connection, ignore it
                            if (hub.closed || hub.connection !== connection) return;
                            console.error("hub_start_error", hub.url, error);
                            hub.error = error;
                            hub.connected = false;
                            wait();
                            m.redraw();
                            retry(() => start(Math.min(delay * 2, $V.sizes.chat.max)), delay);
                        });
                };

            hub.closed = false;
            switch (hub.connection?.state) {
                case HubConnectionState.Connected:
                    hub.waiting = false;
                    return { listen };
                case HubConnectionState.Connecting:
                case HubConnectionState.Reconnecting:
                    wait();
                    return { listen };
            }

            const connection = (hub.connection = new HubConnectionBuilder()
                .withUrl($V.api.endpoints.root + hub.url)
                .configureLogging(LogLevel.Information)
                // about 67 s of retries, then onclose: "Not connected" and a Reconnect button, never "Connecting" for ever
                .withAutomaticReconnect([0, 2000, 5000, 10000, 20000, 30000])
                .build());

            connection.onreconnected(() => {
                if (hub.closed || hub.connection !== connection) return;
                hub.connected = true;
                hub.waiting = false;
                hub.error = null;
                ready(connection);
                bind();
                m.redraw();
            });
            connection.onreconnecting((error) => {
                if (hub.closed || hub.connection !== connection) return;
                if (error) console.warn("hub_reconnecting", hub.url);
                wait();
                hub.connected = false;
                m.redraw();
            });
            connection.onclose((error) => {
                if (hub.closed || hub.connection !== connection) return;
                console.error("hub_disconnected", hub.url);
                hub.error = error;
                hub.connected = false;
                // the automatic retries are used up: say so, and keep trying quietly in the background
                clearTimeout(hub.waitTimer);
                hub.waitTimer = undefined;
                hub.gaveUp = true;
                hub.waiting = false;
                hub.connection = undefined;
                m.redraw();
                retry(() => $U.socket.connect(hub));
            });
            start();
            return { listen };
        },
        chat: async ({
            hub,
            transient,
            conversations,
            chunkAction,
            wrapper,
            session,
            payload,
            method = $V.api.hub.methods.chat,
            retryDelay = $V.sizes.chat.retry,
            onResponse,
            onLost,
        }: {
            hub: VPTypeApp.HubInstance;
            transient: VPTypeAIChats.Transient;
            conversations: VPTypeAIChats.Conversations;
            chunkAction?: VPTypeAIChats.ChunkAction;
            wrapper?: Element | null;
            payload?: VPTypeAIChats.PayloadBuilder;
            session?: string;
            method?: string;
            retryDelay?: number;
            /** called with the answer once it is in the conversation (e.g. Explorer runs PulseIQ's query) */
            onResponse?: (response: any) => void;
            /** the connection dropped before the answer arrived (the server keeps working and saves it): recover it */
            onLost?: (question: string, askedAt: number) => void;
        }) => {
            if (hub.closed) return (transient.error = new Error("connection"));
            if (!hub.connected || transient.asking) {
                if (!hub.waiting && retryDelay > $V.sizes.chat.max) return (transient.error = new Error("connection"));
                const delay = Math.min(retryDelay, $V.sizes.chat.max);
                return setTimeout(
                    () =>
                        $U.socket.chat({
                            hub,
                            transient,
                            conversations,
                            chunkAction,
                            wrapper,
                            payload,
                            method,
                            session,
                            retryDelay: delay * 2,
                            onResponse,
                            onLost,
                        }),
                    delay,
                );
            }
            const message = transient.html?.trim() || chunkAction?.prompt,
                scroll = async (top = false) => {
                    await $U.dom.nextFrame();
                    top
                        ? wrapper
                              ?.querySelector(".ConversationList > [data-last]")
                              ?.scrollIntoView({ behavior: "smooth", block: "start" })
                        : wrapper?.scrollTo({
                              behavior: "smooth",
                              top: wrapper.scrollHeight,
                          });
                };
            if (message) {
                conversations.push({
                    type: "prompt",
                    html: message,
                    shadow: transient.shadow,
                    hidden: transient.hidden,
                });
                message == $V.api.hub.prompts.productIntroduction ||
                    conversations.push({
                        type: "thought",
                        steps: [],
                    });
            }
            if (payload || message) {
                transient.asking = true;
                const askedAt = Date.now();
                // steps of this question go to this chat (not whichever chat registered the listener last)
                hub.connection && $U.socket.bindSteps({ connection: hub.connection, conversations, wrapper });
                scroll();
                //Call server
                console.log(
                    "request",
                    ...(payload?.({ hub, transient, chunkAction, session }) || [
                        {
                            message,
                            shadow: transient.shadow,
                            hidden: transient.hidden,
                        },
                    ]),
                );
                hub.connection
                    ?.invoke(
                        method,
                        ...(payload?.({ hub, transient, chunkAction, session }) || [
                            {
                                message,
                                shadow: transient.shadow,
                                hidden: transient.hidden,
                            },
                        ]),
                    )
                    .then((response) => {
                        console.log("chat_response", response);
                        // the full answer takes the place of its partial (table and query shown first)
                        (conversations?.at(-1) as any)?.partial ? conversations.splice(-1, 1, response) : conversations?.push(response);
                        transient.error = null;
                        transient.hidden = false;
                        transient.html = transient.shadow = undefined;
                        scroll(true);
                        onResponse?.(response);
                    })
                    .catch((error) => {
                        console.log("invoke_error", error);
                        // a dropped connection (network blip, reconnect) cancels the call but not the work on the
                        // server, which saves the answer to the chat: let the page wait for it instead of failing
                        if (message)
                            return (onLost ?? ((q: string, t: number) => $U.socket.recover({ question: q, askedAt: t, transient, conversations, wrapper })))(message, askedAt);
                        transient.error = error;
                    })
                    .finally(() => {
                        transient.asking = false;
                        m.redraw();
                    });
            }
        },
        /**
         * The connection dropped while an answer was being made: the server finishes and saves it to the person's
         * chat. Look for it among their newest chats (the one whose last question is this one, with an answer after
         * it) and put the answer into this conversation; give up after about 20 minutes.
         */
        recover: ({
            question,
            askedAt,
            transient,
            conversations,
            wrapper,
        }: {
            question: string;
            askedAt: number;
            transient: VPTypeAIChats.Transient;
            conversations: VPTypeAIChats.Conversations;
            wrapper?: Element | null;
        }) => {
            const plain = (h: any) => stripTags(h).replace(/\s+/g, " ").trim();
            const q = plain(question);
            transient.recovering = true;
            $U.toast.open({ type: "warning", message: $L.l5724 });
            let tries = 0;
            const look = async () => {
                if (!transient.recovering) return;
                tries++;
                try {
                    const list: any = await $U.http.query({ url: $V.api.endpoints.threads.collection, params: { limit: 5 }, background: true } as any);
                    for (const t of ((list?.data ?? list ?? []) as Array<any>).filter((t) => !t.updatedAt || new Date(t.updatedAt).getTime() >= askedAt - 60000)) {
                        const res: any = await $U.http.query({ url: $V.api.endpoints.threads.document.replace(":id", String(t.id)), background: true } as any);
                        const conv: Array<any> = (res?.data ?? res)?.conversations ?? [];
                        const i = conv.map((c) => c?.type).lastIndexOf("prompt");
                        const answer = i >= 0 && plain(conv[i]?.html) == q ? conv.slice(i + 1).filter((c) => c?.type && c.type != "prompt" && c.type != "thought") : [];
                        if (!answer.length) continue;
                        transient.recovering = false;
                        conversations.push(...answer);
                        m.redraw();
                        await $U.dom.nextFrame();
                        wrapper?.querySelector(".ConversationList > [data-last]")?.scrollIntoView({ behavior: "smooth", block: "start" });
                        return;
                    }
                } catch {
                    /* keep looking */
                }
                if (tries < 120) setTimeout(look, 10000);
                else ((transient.recovering = false), (transient.error = new Error("connection")), m.redraw());
            };
            setTimeout(look, 5000);
        },
        /**
         * Routes the hub's reasoning steps into one conversation list. Several chats can share a hub connection
         * (every Explorer tab does), so each question binds the steps to the list of the tab that asked it.
         */
        bindSteps: ({
            connection,
            conversations,
            wrapper,
            transform,
        }: {
            connection: any;
            conversations: VPTypeAIChats.Conversations;
            wrapper?: Element | null;
            transform?: (response: any) => VPTypeAIChats.Step;
        }) => {
            // the chat's connection (not a dashboard's): PulseIQ answers ask it for their checks once they are on screen
            if (!transform) answerCheckLink.connection = connection;
            [$V.api.hub.events.thoughtStep, $V.api.hub.events.dashboardBuildStep].forEach((event) => {
                connection.off(event);
                connection.on(event, async (response: any) => {
                    //To be revised (remove logic of "hasSteps" after backend is ready for all chat types)
                    const lastConversation = conversations.at(-1),
                        steps = response?.steps,
                        hasSteps = Array.isArray(response?.steps),
                        step = transform?.(response) || response;
                    lastConversation?.type == "thought"
                        ? lastConversation.steps?.push(...(hasSteps ? steps : [step]))
                        : conversations.push({
                              type: "thought",
                              steps: hasSteps ? steps : [step],
                          });
                    m.redraw();
                    await $U.dom.nextFrame();
                    wrapper?.scrollTo({ behavior: "smooth", top: wrapper.scrollHeight });
                });
            });
            // the table and the query arrive before the summary and the chart: shown now, replaced by the full answer
            connection.off($V.api.hub.events.partialAnswer);
            connection.on($V.api.hub.events.partialAnswer, async (response: any) => {
                const last: any = conversations.at(-1),
                    partial = { ...response, partial: true };
                last?.partial ? conversations.splice(-1, 1, partial) : conversations.push(partial);
                m.redraw();
                await $U.dom.nextFrame();
                wrapper?.scrollTo({ behavior: "smooth", top: wrapper.scrollHeight });
            });
        },
        listen: ({
            hub,
            wrapper,
            transient,
            transform,
            conversations,
        }: {
            hub: VPTypeApp.HubInstance;
            wrapper?: Element | null;
            transient: VPTypeAIChats.Transient;
            conversations: VPTypeAIChats.Conversations;
            transform?: (response: any) => VPTypeAIChats.Step;
        }) => {
            hub.listen = () => {
                const connection = hub.connection;
                if (!connection) return;
                //Initial responses
                [$V.api.hub.events.initialKPIs, $V.api.hub.events.initialChat].forEach((event) => {
                    connection.off(event);
                    connection.on(event, (response) => {
                        console.log("initial", response);
                        transient.asking = false;
                        transient.error = null;
                        conversations.push(response);
                        m.redraw();
                    });
                });
                //Thought steps
                $U.socket.bindSteps({ connection, conversations, wrapper, transform });
            };
            hub.listen();
        },
    },
    /** Safe image source. */
    imageSource: (src?: string | null) => {
        //Undefined
        if (!src) return undefined;
        //URL
        if (src.startsWith("http") || src.startsWith("blob:http")) return src;
        //Format
        if (/\.(jpe?g|png|gif|bmp|tiff?|webp|svg|ico|heic|heif|avif)$/i.test(src)) return src;
        //Base64
        let format = "jpeg";
        for (let key in Object.keys($V.base64.images)) {
            if (src.startsWith(key)) {
                format = $V.base64.images[key as keyof typeof $V.base64.images];
                break;
            }
        }
        return `data:image/${format};base64,${src}`;
    },
    /** Pagination calculator. */
    paginate: (
        /** Total number of items to be paged */
        totalItems: number,
        /** Current offset (skip) */
        skip = 0,
        /** Number of items per page */
        pageSize = 100,
        /** Maximum number of page navigation links to display */
        maxPages = 10,
    ) => {
        const totalPages = Math.ceil(totalItems / pageSize);
        if (!totalPages) return { currentPage: 0, totalPages: 0, pages: [] as number[] };

        const currentPage = Math.min(Math.max(1, Math.floor(skip / pageSize) + 1), totalPages),
            span = Math.min(maxPages, totalPages),
            half = Math.floor(maxPages / 2),
            startPage = Math.max(1, Math.min(currentPage - half, totalPages - span + 1)),
            endPage = startPage + span - 1;

        return {
            currentPage,
            totalPages,
            pages: Array.from({ length: endPage - startPage + 1 }, (_, i) => startPage + i),
        };
    },
    /** Register monaco-sql-laguages for colorization */
    bootstrapSQLColorizer: async () => {
        const allLanguages = monaco.languages.getLanguages(),
            sqlIDs = Object.values(LanguageIdEnum) as string[],
            loadingPromises = allLanguages
                .filter((lang) => sqlIDs.includes(lang.id))
                .map(async (lang: any) => {
                    if (lang.loader) {
                        const { language, conf } = await lang.loader();
                        monaco.languages.setMonarchTokensProvider(lang.id, language);
                        monaco.languages.setLanguageConfiguration(lang.id, conf);
                    }
                });
        await Promise.all(loadingPromises);
    },
    /** Export to different formats*/
    export: {
        /** Text Content */
        text: (content = "", title = "", extension = "txt") => {
            const dataString = "data:text/plain;charset=utf-8," + encodeURIComponent(content),
                link = document.createElement("a");
            link.download = `${$V.appSlang}_${title}_${Date.now()}.${extension}`;
            link.href = dataString;
            link.click();
            link.remove();
        },
        /** Image selected element(png). */
        image: async (element?: HTMLElement | null, titleOrReturn?: string | boolean, scale = 2) => {
            if (!element) return;
            const isDark = $V.storage.theme_dark,
                save = async (theme: "dark" | "light") => {
                    element.setAttribute("data-export-image", "");
                    $U.theme.set(theme);
                    await $U.dom.nextFrame();
                    await $U.wait(500);
                    return htmlToImage
                        .toPng(element, {
                            fontEmbedCSS: `
                                @font-face {
                                    font-family: 'RobotoFlex';
                                    src: url("/fonts/RobotoFlex-Variable.woff2") format('woff2');
                                    font-weight: 100 900;
                                    font-display: swap;
                                }
                                .GraphBoard, .GraphBoard * {
                                    font-family: 'RobotoFlex', sans-serif !important;
                                }
                                path {
                                    fill: transparent;
                                    stroke-dasharray: 4px;
                                    stroke: var(--stroke) ;
                                }
                                [data-stop-begin] {
                                    stop-color: oklch(from var(--color-primary) l c h / 1);
                                }
                                [data-stop-end] {
                                    stop-color: oklch(from var(--color-secondary) l c h / 0.4);
                                }
                            `,
                            filter: (dom) =>
                                dom.tagName !== "BUTTON" &&
                                dom.className != "vp:i-[ooui--info]" &&
                                !("widgetMove" in (dom?.dataset || {})) &&
                                !(dom.tagName === "IMG" && dom.classList.contains("ProseMirror-separator")),
                            pixelRatio: scale,
                            imagePlaceholder:
                                "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==",
                        })
                        .then((dataURL) => {
                            if (titleOrReturn === true) return dataURL;
                            const link = document.createElement("a");
                            link.download = `${$V.appSlang}_${titleOrReturn || ""}_${Date.now()}_${theme}.png`;
                            link.href = dataURL;
                            link.click();
                            link.remove();
                        })
                        .finally(() => {
                            element.removeAttribute("data-theme");
                            element.removeAttribute("data-export-image");
                        });
                };
            const first = await save(isDark ? "dark" : "light"),
                last = await save(isDark ? "light" : "dark");
            $U.theme.set(isDark ? "dark" : "light");
            return {
                dark: isDark ? first : last,
                light: isDark ? last : first,
            };
        },
        /** Print selected element. */
        print: async (node?: Element | null, title?: string) => {
            if (!node) return;
            const printWindow = window.open("", "_blank", "width=800,height=1100");
            if (!printWindow) return;
            const clonedNode = node.cloneNode(true) as HTMLEmbedElement,
                clonedCanvases = clonedNode.querySelectorAll("canvas"),
                clonedSvgs = clonedNode.querySelectorAll("canvas"),
                printDocument = printWindow?.document,
                maskedStyles = printDocument.createElement("style");
            maskedStyles.textContent = `
            @media print {
                * {
                    -webkit-print-color-adjust: exact !important;
                    print-color-adjust: exact !important;
                    color-adjust: exact !important;
                }
                button { display: none;}
            }
        `;
            node.querySelectorAll("canvas").forEach((canvas, index) => {
                const image = document.createElement("img");
                image.src = canvas.toDataURL();
                image.style.cssText = canvas.style.cssText;
                clonedCanvases[index].parentNode?.replaceChild(image, clonedCanvases[index]);
            });
            node.querySelectorAll("svg").forEach((svg, index) => {
                const image = document.createElement("img");
                image.src = URL.createObjectURL(
                    new Blob([new XMLSerializer().serializeToString(svg)], { type: "image/svg+xml;charset=utf-8" }),
                );
                image.style.cssText = svg.style.cssText;
                clonedSvgs[index].parentNode?.replaceChild(image, clonedSvgs[index]);
            });
            document
                .querySelectorAll('style, link[rel="stylesheet"]')
                .forEach((style) => printDocument.head.appendChild(style.cloneNode(true)));
            printDocument.head.appendChild(maskedStyles);
            printDocument.title = title || $V.appSlang + "_" + $L.l503 + "_" + Date.now();
            printDocument.documentElement.setAttribute("data-theme", "light");
            printDocument.body.innerHTML = clonedNode.outerHTML;
            setTimeout(() => {
                printWindow.print();
                printWindow.close();
            }, 500);
        },
    },
    /** Editors Initializer */
    editor: {
        code: () => {
            const codeEditorContainer = document.createElement("div"),
                codeEditorInstance = monaco.editor.create(codeEditorContainer as HTMLElement, {
                    minimap: { maxColumn: 60 },
                    wordBasedSuggestions: "off",
                    quickSuggestions: {
                        other: true, // as user types
                        comments: true,
                        strings: true,
                    },
                    suggest: {
                        snippetsPreventQuickSuggestions: false,
                    },
                    stickyScroll: {
                        enabled: false,
                    },
                    scrollbar: {
                        verticalSliderSize: 8,
                        verticalScrollbarSize: 8,
                        horizontalSliderSize: 8,
                        horizontalScrollbarSize: 8,
                        useShadows: false,
                        alwaysConsumeMouseWheel: false,
                    },
                }),
                resizeObserver = new ResizeObserver(() => requestAnimationFrame(() => codeEditorInstance.layout()));
            resizeObserver.observe(codeEditorContainer);
            Object.assign(codeEditorContainer.style, { "flex-grow": "1" });
            return {
                resizeObserver,
                codeEditorInstance,
                codeEditorContainer,
            };
        },
        pushModelValue: (model: monaco.editor.ITextModel, value = "") => {
            model.pushEditOperations(
                [],
                [
                    {
                        range: model.getFullModelRange(),
                        text: value,
                        forceMoveMarkers: true,
                    },
                ],
                () => null,
            );
            model.pushStackElement();
        },
    },
    /** Menu Options Builder */
    menuOptions: (sections: Array<(undefined | JSX.Element)[]>) => {
        const result: JSX.Element[] = [];
        let needsSeparator = false;
        for (const group of sections) {
            let groupHasItems = false;
            for (const item of group) {
                if (item == undefined) continue;
                if (!groupHasItems) {
                    if (needsSeparator) result.push(m("li"));
                    groupHasItems = true;
                    needsSeparator = true;
                }
                result.push(item);
            }
        }
        return result;
    },
};
