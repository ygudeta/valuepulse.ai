/**
 * Two happy-dom gaps that make an HTML sanitizer misbehave in tests, though browsers are fine. Call this before the
 * first safeHtml() in a test file, so the sanitizer is built on top of these.
 *
 * 1. Node.prototype's own `nodeName` getter returns "" (each subclass overrides it). The sanitizer reads names through
 *    that base getter, as it does in browsers to resist DOM clobbering, so every element looked nameless.
 * 2. A NodeIterator stops when the node it just returned is removed. Browsers move the iterator back to the node before
 *    the removed one (DOM spec "NodeIterator pre-removing steps"); the sanitizer relies on that when it drops a tag.
 */
export const browserLikeSanitizerDom = () => {
    Object.defineProperty(window.Node.prototype, "nodeName", {
        configurable: true,
        get(this: any) {
            switch (this.nodeType) {
                case 1:
                    return this.tagName;
                case 3:
                    return "#text";
                case 4:
                    return "#cdata-section";
                case 7:
                    return this.target;
                case 8:
                    return "#comment";
                case 9:
                    return "#document";
                case 10:
                    return this.name;
                default:
                    return "#document-fragment";
            }
        },
    });

    const SHOW: Record<number, number> = {
        1: 0x1,
        2: 0x2,
        3: 0x4,
        4: 0x8,
        7: 0x40,
        8: 0x80,
        9: 0x100,
        10: 0x200,
        11: 0x400,
    };
    /** the node before `n` in document order (its previous sibling's last descendant, or its parent) */
    const previous = (n: Node): Node | null => {
        let p = n.previousSibling;
        if (!p) return n.parentNode;
        while (p.lastChild) p = p.lastChild;
        return p;
    };
    const following = (n: Node, root: Node): Node | null => {
        if (n.firstChild) return n.firstChild;
        for (let c: Node | null = n; c && c !== root; c = c.parentNode) if (c.nextSibling) return c.nextSibling;
        return null;
    };
    (document as any).createNodeIterator = function (root: Node, whatToShow = 0xffffffff, filter?: NodeFilter | null) {
        let reference: Node = root,
            before = true,
            back: Node | null = null;
        const accepts = (n: Node) => {
            if (!(whatToShow & (SHOW[n.nodeType] ?? 0))) return false;
            const f = typeof filter == "function" ? filter : filter?.acceptNode?.bind(filter);
            return !f || f(n) == 1;
        };
        return {
            root,
            whatToShow,
            filter,
            nextNode() {
                // the node returned last was removed: continue from the node that came before it
                if (reference !== root && !root.contains(reference) && back) reference = back;
                let n: Node | null = reference;
                for (;;) {
                    if (before) before = false;
                    else n = n && following(n, root);
                    if (!n) return null;
                    if (accepts(n)) {
                        reference = n;
                        back = previous(n);
                        return n;
                    }
                }
            },
            previousNode: () => null,
            detach() {},
        };
    };
};
