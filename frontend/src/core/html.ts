/**
 * An HTML snippet's text with its tags removed. The removal repeats until nothing changes, so a nested fragment such
 * as "<scr<b>ipt>" can't reassemble into a tag after one pass. Entities are left as they are.
 */
export const stripTags = (html: unknown): string => {
    let s = String(html ?? ""),
        prev: string;
    do {
        prev = s;
        s = s.replace(/<[^>]+>/g, "");
    } while (s !== prev);
    return s;
};
