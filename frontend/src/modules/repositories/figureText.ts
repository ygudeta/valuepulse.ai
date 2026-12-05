import { $U } from "@core/utilities";

/**
 * A repository figure (rows, columns, tables) for display. Unknown counts arrive as null or a negative
 * number (e.g. PostgreSQL reports -1 rows before a table is first analyzed): show "—" instead of "-1".
 */
export const figureText = (value: unknown) =>
    value == null || (typeof value == "number" && value < 0) ? "—" : $U.number.humanized(value as any);
