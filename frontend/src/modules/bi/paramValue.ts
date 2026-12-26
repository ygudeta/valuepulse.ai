import { signedCurrency } from "@modules/bi/headlineValue";

/** A board parameter's value as its slider label shows it. */
export const paramValue = (value: number, format?: string | null) =>
    format == "percent"
        ? `${value > 0 ? "+" : ""}${value}%`
        : format == "currency"
          ? signedCurrency(value, (n) => n.toLocaleString())
          : value.toLocaleString();
