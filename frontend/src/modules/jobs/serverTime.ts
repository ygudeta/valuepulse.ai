/**
 * Job / workflow times come from the API as UTC without a zone ("2026-12-04T17:41:00"), which the browser reads as
 * local time, so a run at 12:41 in New York showed as 5:41 PM. Mark zone-less timestamps as UTC before formatting.
 */
export const utc = <T>(d: T): T | string =>
    typeof d == "string" && /^\d{4}-\d\d-\d\dT\d\d:\d\d/.test(d) && !/(Z|[+-]\d\d:?\d\d)$/i.test(d) ? `${d}Z` : d;
