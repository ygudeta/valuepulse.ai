import DOMPurify from "dompurify";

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

/* ---------------------------------------------------------------- safe HTML for model-written text */

/** Formatting the answers use: text, lists, tables, code, links, citation favicons and the server's small widgets. */
const SAFE_TAGS = [
    "p",
    "br",
    "hr",
    "b",
    "strong",
    "i",
    "em",
    "u",
    "s",
    "del",
    "ins",
    "mark",
    "small",
    "sub",
    "sup",
    "abbr",
    "q",
    "cite",
    "code",
    "pre",
    "kbd",
    "samp",
    "blockquote",
    "ul",
    "ol",
    "li",
    "dl",
    "dt",
    "dd",
    "h1",
    "h2",
    "h3",
    "h4",
    "h5",
    "h6",
    "table",
    "thead",
    "tbody",
    "tfoot",
    "tr",
    "th",
    "td",
    "caption",
    "colgroup",
    "col",
    "a",
    "span",
    "div",
    "section",
    "article",
    "header",
    "footer",
    "details",
    "summary",
    "figure",
    "figcaption",
    "time",
    "img",
    "button",
];
const SAFE_ATTRS = [
    "class",
    "href",
    "title",
    "target",
    "rel",
    "colspan",
    "rowspan",
    "scope",
    "align",
    "start",
    "reversed",
    "type",
    "value",
    "src",
    "alt",
    "loading",
    "referrerpolicy",
    "width",
    "height",
    "datetime",
    "open",
    "role",
    "aria-label",
    "aria-hidden",
    "style",
    "lang",
    "dir",
];
/** http(s), mailto and relative links only: no javascript:, data:, vbscript: or any other scheme */
const SAFE_URI = /^(?:(?:https?|mailto):|[^a-z]|[a-z+.-]+(?:[^a-z+.\-:]|$))/i;
/** cosmetic inline styles only: nothing that loads a URL, positions over the page or runs an old expression() */
const RISKY_STYLE = /url\s*\(|expression\s*\(|@import|behavior\s*:|-moz-binding|javascript:|position\s*:|z-index/i;

const cleaned = new Map<string, string>();
let purifier: ReturnType<typeof DOMPurify> | undefined;
const sanitizer = () => {
    if (purifier) return purifier;
    const p = DOMPurify(window);
    p.addHook("afterSanitizeAttributes", (node) => {
        const el = node as Element;
        if (!el.tagName) return;
        if (el.hasAttribute("style") && RISKY_STYLE.test(el.getAttribute("style") ?? "")) el.removeAttribute("style");
        if (el.tagName == "A") {
            const target = el.getAttribute("target");
            if (target && target != "_blank") el.removeAttribute("target");
            if (el.hasAttribute("href")) el.setAttribute("rel", "noopener noreferrer");
        }
        if (el.tagName == "BUTTON") el.setAttribute("type", "button");
        // a picture shows only from an absolute https/http address (citation favicons, story thumbnails); `src=x` or data: goes
        if (el.tagName == "IMG" && !/^https?:\/\//i.test(el.getAttribute("src") ?? "")) el.remove();
    });
    return (purifier = p);
};

/**
 * Model-written or agent-written HTML (answer summaries, research slides, assistant replies) made safe to render with
 * m.trust. The model can repeat warehouse values, documents or user text word for word, so its HTML is never trusted:
 * an allow-list keeps formatting (paragraphs, emphasis, lists, tables, code, links) and drops scripts, iframes, forms,
 * event handlers (onerror, onclick…), javascript:/data: links and pictures without an http(s) address.
 */
export const safeHtml = (html: unknown): string => {
    const text = String(html ?? "");
    if (!text) return "";
    if (typeof window == "undefined") return text.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
    const known = cleaned.get(text);
    if (known != undefined) return known;
    const out = sanitizer().sanitize(text, {
        ALLOWED_TAGS: SAFE_TAGS,
        ALLOWED_ATTR: SAFE_ATTRS,
        ALLOW_DATA_ATTR: true,
        ALLOWED_URI_REGEXP: SAFE_URI,
        FORBID_TAGS: [
            "script",
            "style",
            "iframe",
            "object",
            "embed",
            "form",
            "input",
            "textarea",
            "select",
            "svg",
            "math",
            "link",
            "meta",
            "base",
        ],
        RETURN_TRUSTED_TYPE: false,
    }) as string;
    // answers redraw often while they stream: the same text is cleaned once
    if (cleaned.size > 500) cleaned.clear();
    cleaned.set(text, out);
    return out;
};
