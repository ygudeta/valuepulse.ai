/** Money with the sign before the symbol ("-$1.2M", never "$-1.2M"); `format` writes the absolute value. */
export const signedCurrency = (v: number, format: (abs: number) => string) => `${v < 0 ? "-" : ""}$${format(Math.abs(v))}`;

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
    if (format == "currency") return signedCurrency(v, compact);
    return compact(v);
};
