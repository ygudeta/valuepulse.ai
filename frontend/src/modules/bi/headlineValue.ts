/** "$260.9M", "77.9%", "50.7M": a headline number the way a board card should show it. */
export const headlineValue = (v?: number | null, format?: string) => {
    if (v == null || Number.isNaN(v)) return "–";
    const compact = (n: number) =>
        new Intl.NumberFormat("en-US", {
            notation: Math.abs(n) >= 10000 ? "compact" : "standard",
            maximumFractionDigits: 1,
        }).format(n);
    if (format == "percent") return `${(v * 100).toFixed(1)}%`;
    if (format == "percent100") return `${v.toFixed(1)}%`;
    if (format == "currency") return `${v < 0 ? "-" : ""}$${compact(Math.abs(v))}`;
    return compact(v);
};
