import DOMPurify from "dompurify";
import { Marked } from "marked";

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

/* ---------------------------------------------------------------- markup the model writes as text */

const FORMAT_TAGS = new Set(SAFE_TAGS);
/** one complete start or end tag at `lastIndex`: a name, attributes (quoted or not) and the closing ">" */
const COMPLETE_TAG = /<(\/?)([a-zA-Z][a-zA-Z0-9-]*)((?:\s+[^\s"'<>\/=]+(?:\s*=\s*(?:"[^"]*"|'[^']*'|[^\s"'<>`]+))?)*)\s*\/?>/y;

/**
 * Model text with the markup it quotes kept as text. Answers repeat warehouse values and documents word for word, so a
 * sentence like `The value '<img src=x onerror=...>' starts with…` or `regions starting with "<img"` is prose, not a
 * tag: given to the HTML parser, the first loses its quoted value and the second swallows the rest of the sentence.
 * Every "<" that does not open a complete, allow-listed formatting tag (the tags safeHtml keeps: <b>, <strong>, <em>,
 * <br>, <code>, lists, tables, links…) becomes "&lt;", so it shows as typed. <img> counts as formatting only with an
 * http(s) address (citation favicons). Disallowed or unknown tags (<script>, <iframe>, <img src=x>, <region>),
 * unclosed tags and comments end up as visible text. Only "<" changes: entities and "&" stay as they are, so nothing
 * is encoded twice. safeHtml still runs after this on everything that is rendered.
 */
export const literalMarkup = (html: unknown): string => {
    const s = String(html ?? "");
    if (!s.includes("<")) return s;
    let out = "",
        from = 0,
        at: number;
    while ((at = s.indexOf("<", from)) >= 0) {
        out += s.slice(from, at);
        COMPLETE_TAG.lastIndex = at;
        const tag = COMPLETE_TAG.exec(s),
            name = tag?.[2].toLowerCase() ?? "",
            allowed =
                !!tag &&
                FORMAT_TAGS.has(name) &&
                (name != "img" || (!tag[1] && /\ssrc\s*=\s*["']?https?:\/\//i.test(tag[3])));
        if (allowed) {
            out += tag![0];
            from = at + tag![0].length;
        } else {
            out += "&lt;";
            from = at + 1;
        }
    }
    return out + s.slice(from);
};

/** markdown whose raw HTML is model text: allow-listed formatting tags pass, any other markup shows as text */
const modelMarked = new Marked({
    renderer: {
        html: ({ text }) => literalMarkup(text),
    },
});

/**
 * Model-written markdown (answer summaries, slide text, WorkIQ answers) as HTML. Markdown escapes its own text and
 * code; raw HTML in it goes through literalMarkup. Render the result through safeHtml (or modelHtml) as usual.
 */
export const modelMarkdown = (text: unknown): string => modelMarked.parse(String(text ?? ""), { async: false }) as string;

/** Model-written HTML ready for m.trust: quoted markup kept as text (literalMarkup), then sanitised (safeHtml). */
export const modelHtml = (html: unknown): string => safeHtml(literalMarkup(html));
