import m from "mithril";
import { $L } from "@core/locales";
import { PageWrapper } from "@elements/PageWrapper";
import {
    flatNav,
    helpHref,
    loadIndex,
    loadPage,
    renderPage,
    searchDocs,
    type HelpHeading,
    type HelpHit,
    type HelpIndex,
} from "@modules/help/helpDocs";

/**
 * Help & docs (/help, /help/<page id>): the user guide that ships with this build (see guide.plugin.ts).
 * Left: the guide's navigation (docs.json tabs › groups › pages) and a search over titles and text. Middle: the page.
 * Right: "On this page" from its h2/h3. Open to everyone signed in (PageWrapper sends others to sign in).
 */
type Rendered = { id: string; title: string; description: string; html: string; headings: Array<HelpHeading> };

export const HelpPage: m.ClosureComponent = () => {
    let index: HelpIndex | null = null,
        page: Rendered | null = null,
        status: "loading" | "ready" | "notfound" | "error" = "loading",
        key = "",
        tab = "",
        query = "",
        hits: Array<HelpHit> | null = null,
        searchSeq = 0,
        searchTimer: ReturnType<typeof setTimeout> | undefined,
        activeHeading = "",
        pendingHash = "",
        main: HTMLElement | null = null;
    const open = new Set<string>();

    const currentId = () => (m.route.param("page") as string | undefined)?.replace(/\/+$/, "") || "index";
    const known = (id: string) => !!index?.pages[id];
    const placeOf = (id: string) => (index ? flatNav(index).find((x) => x.id == id) : undefined);

    const load = async () => {
        const id = currentId();
        key = id;
        pendingHash = decodeURIComponent(location.hash.slice(1));
        status = "loading";
        m.redraw();
        index ??= await loadIndex();
        if (index.missing) return ((status = "notfound"), m.redraw());
        const place = placeOf(id);
        if (place) (tab = place.tab), open.add(`${place.tab}›${place.group}`);
        else tab ||= index.tabs[0]?.tab ?? "";
        if (!known(id)) return ((page = null), (status = "notfound"), m.redraw());
        const md = await loadPage(id);
        if (key != id) return; // another page was opened meanwhile
        if (md == null) return ((status = "error"), m.redraw());
        page = { id, ...renderPage(md, id, known) };
        status = "ready";
        activeHeading = "";
        m.redraw();
        // after the new page is drawn: go to the asked section, else to the top
        requestAnimationFrame(() => {
            const target = pendingHash ? document.getElementById(pendingHash) : null;
            if (target) target.scrollIntoView({ block: "start" });
            else main?.scrollTo({ top: 0 });
        });
    };

    const go = (href: string) => {
        const [path, hash = ""] = href.split("#") as [string, string?];
        if (path == location.pathname && hash) return scrollToId(hash);
        m.route.set(path);
        if (hash) history.replaceState(history.state, "", `${path}#${hash}`);
    };
    const scrollToId = (id: string) => {
        document.getElementById(id)?.scrollIntoView({ behavior: "smooth", block: "start" });
        history.replaceState(history.state, "", `${location.pathname}#${id}`);
        activeHeading = id;
    };

    /** Links in a page: guide pages and app routes stay in the app; external ones already open in a new tab */
    const onContentClick = (e: MouseEvent) => {
        const a = (e.target as HTMLElement).closest("a");
        if (!a || e.metaKey || e.ctrlKey || e.shiftKey) return;
        const href = a.getAttribute("href") ?? "";
        if (a.hasAttribute("data-help-anchor")) (e.preventDefault(), scrollToId(href.slice(1)));
        else if (a.hasAttribute("data-help-page") || a.hasAttribute("data-help-app")) (e.preventDefault(), go(href));
    };

    /** "On this page": the last heading scrolled past is the current one */
    const onScroll = () => {
        if (!page?.headings.length || !main) return;
        const top = main.getBoundingClientRect().top + 96;
        let current = page.headings[0]!.id;
        for (const h of page.headings) {
            const el = document.getElementById(h.id);
            if (el && el.getBoundingClientRect().top <= top) current = h.id;
        }
        if (current != activeHeading) (activeHeading = current), m.redraw();
    };

    const search = (value: string) => {
        query = value;
        clearTimeout(searchTimer);
        if (!value.trim()) return (hits = null);
        const mine = ++searchSeq;
        searchTimer = setTimeout(async () => {
            const found = await searchDocs(value);
            if (mine == searchSeq) (hits = found), m.redraw();
        }, 120);
    };

    const sidebar = () => {
        const id = page?.id ?? currentId();
        const tabs = index?.tabs ?? [];
        const shown = tabs.find((t) => t.tab == tab) ?? tabs[0];
        return (
            <aside data-help-sidebar>
                <a data-help-home href={helpHref("index")} onclick={(e: MouseEvent) => (e.preventDefault(), go(helpHref("index")))}>
                    <i class="vp:i-[solar--book-2-bold-duotone] vp:text-primary vp:text-lg" />
                    <b>{$L.l6550}</b>
                </a>
                <label data-help-search>
                    <i class="vp:i-[hugeicons--search-01]" />
                    <input
                        type="search"
                        placeholder={$L.l6551}
                        aria-label={$L.l6551}
                        value={query}
                        oninput={(e: InputEvent) => search((e.target as HTMLInputElement).value)}
                        onkeydown={(e: KeyboardEvent) => {
                            if (e.key == "Enter" && hits?.[0]) go(helpHref(hits[0].id));
                            if (e.key == "Escape") search("");
                        }}
                    />
                </label>
                {hits ? (
                    <nav data-help-hits>
                        {!hits.length && <p>{$L.l6555}</p>}
                        {hits.map((h) => (
                            <a
                                href={helpHref(h.id)}
                                data-active={h.id == id || undefined}
                                onclick={(e: MouseEvent) => (e.preventDefault(), go(helpHref(h.id)))}
                            >
                                <b>{h.title}</b>
                                {h.group && <small>{h.group}</small>}
                                <span>{h.snippet}</span>
                            </a>
                        ))}
                    </nav>
                ) : (
                    [
                        tabs.length > 1 && (
                            <div data-help-tabs role="tablist">
                                {tabs.map((t) => (
                                    <button
                                        type="button"
                                        role="tab"
                                        aria-selected={t.tab == shown?.tab}
                                        onclick={() => (tab = t.tab)}
                                    >
                                        {t.tab}
                                    </button>
                                ))}
                            </div>
                        ),
                        <nav data-help-nav>
                            {shown?.groups.map((g) => {
                                const k = `${shown.tab}›${g.group}`,
                                    expanded = open.has(k);
                                return (
                                    <section>
                                        <button
                                            type="button"
                                            aria-expanded={expanded}
                                            onclick={() => (expanded ? open.delete(k) : open.add(k))}
                                        >
                                            <span>{g.group}</span>
                                            <i class={expanded ? "vp:i-[solar--alt-arrow-down-linear]" : "vp:i-[solar--alt-arrow-right-linear]"} />
                                        </button>
                                        {expanded && (
                                            <ul>
                                                {g.pages.map((p) => (
                                                    <li>
                                                        <a
                                                            href={helpHref(p)}
                                                            aria-current={p == id ? "page" : undefined}
                                                            onclick={(e: MouseEvent) => (e.preventDefault(), go(helpHref(p)))}
                                                        >
                                                            {index!.pages[p]?.title ?? p}
                                                        </a>
                                                    </li>
                                                ))}
                                            </ul>
                                        )}
                                    </section>
                                );
                            })}
                        </nav>,
                    ]
                )}
            </aside>
        );
    };

    const article = () => {
        if (status == "loading" && !page) return <article data-help-article aria-busy="true" />;
        if (status == "notfound" || status == "error")
            return (
                <article data-help-article>
                    <div data-help-empty>
                        <i class="vp:i-[solar--book-2-linear]" />
                        <p>{index?.missing ? $L.l6557 : status == "error" ? $L.l6561 : $L.l6556}</p>
                        {!index?.missing && (
                            <button type="button" class="vp:btn vp:btn-sm vp:rounded-full" onclick={() => go(helpHref("index"))}>
                                {$L.l6558}
                            </button>
                        )}
                    </div>
                </article>
            );
        const p = page!;
        const nav = flatNav(index!),
            at = nav.findIndex((x) => x.id == p.id),
            place = nav[at],
            prev = at > 0 && nav[at - 1]!.tab == place?.tab ? nav[at - 1] : undefined,
            next = at >= 0 && nav[at + 1]?.tab == place?.tab ? nav[at + 1] : undefined;
        const card = (id: string, label: string) => (
            <a data-page-card href={helpHref(id)} onclick={(e: MouseEvent) => (e.preventDefault(), go(helpHref(id)))}>
                <small>{label}</small>
                <span>{index!.pages[id]?.title ?? id}</span>
            </a>
        );
        return (
            <article data-help-article>
                {place && (
                    <nav data-wiki-crumbs>
                        <span>{place.tab}</span>
                        <i class="vp:i-[solar--alt-arrow-right-linear]" />
                        <span>{place.group}</span>
                    </nav>
                )}
                <header>
                    <h1>{p.title}</h1>
                    {p.description && <p>{p.description}</p>}
                </header>
                <div data-wiki-body>
                    <div class="vp:sh-prose" data-help-content onclick={onContentClick}>
                        {m.trust(p.html)}
                    </div>
                    {p.headings.length > 1 && (
                        <nav data-wiki-toc>
                            <b>{$L.l6552}</b>
                            {p.headings.map((h) => (
                                <a
                                    href={`#${h.id}`}
                                    data-level={`h${h.level}`}
                                    data-active={h.id == activeHeading || undefined}
                                    onclick={(e: MouseEvent) => (e.preventDefault(), scrollToId(h.id))}
                                >
                                    {h.text}
                                </a>
                            ))}
                        </nav>
                    )}
                </div>
                {(prev || next) && (
                    <footer>
                        <div data-prev-next>
                            {prev ? card(prev.id, `← ${$L.l6553}`) : <span />}
                            {next ? card(next.id, `${$L.l6554} →`) : <span />}
                        </div>
                    </footer>
                )}
            </article>
        );
    };

    return {
        oninit: load,
        onupdate: () => {
            if (currentId() != key) load();
        },
        view: () =>
            m(
                PageWrapper,
                { className: "HelpPage" },
                <section data-help>
                    {sidebar()}
                    <div
                        data-help-main
                        oncreate={({ dom }: m.VnodeDOM) => (main = dom as HTMLElement)}
                        onscroll={(e: Event & { redraw?: boolean }) => ((e.redraw = false), onScroll())}
                    >
                        {article()}
                    </div>
                </section>,
            ),
    };
};
