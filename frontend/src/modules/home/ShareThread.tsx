import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { DialogControls } from "@elements/DialogControls";


type Person = { id: number; name: string; email?: string };

interface ShareThread extends VPTypeApp.DialogAttributes {
    id: string;
    name?: string;
    /** called after saving (the sidebar shows the shared mark) */
    onShared?: (shared: boolean) => void;
}

export const threadLink = (id: string) => `${location.origin}/?thread=${encodeURIComponent(id)}`;

/**
 * Share a PulseIQ chat (view only): with people in the company, and/or with anyone in the company who has the link.
 * People who open it see the whole conversation; if they ask further, they continue in their own copy.
 */
export const ShareThread: m.ClosureComponent<ShareThread> = ({ attrs }) => {
    let link = false,
        people: Array<Person> = [],
        q = "",
        found: Array<Person> = [],
        timer = 0,
        loading = true,
        saving = false;
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        base = `${$V.api.endpoints.threads.collection}/${encodeURIComponent(attrs.id)}/share`,
        search = () => {
            clearTimeout(timer);
            timer = window.setTimeout(async () => {
                if (!q.trim()) return ((found = []), m.redraw());
                const res: any = await $U.http
                    .query({ url: `/workiq/people?q=${encodeURIComponent(q.trim())}`, background: true } as any)
                    .catch(() => []);
                found = ((Array.isArray(res) ? res : res?.data) ?? []).filter((p: Person) => !people.some((x) => x.id == p.id));
                m.redraw();
            }, 200);
        },
        save = async (copy = false) => {
            saving = true;
            try {
                await $U.http.query({ url: base, method: "PUT", body: { link, people: people.map((p) => p.id) } } as any);
                attrs.onShared?.(link || people.length > 0);
                if (copy) await navigator.clipboard?.writeText(threadLink(attrs.id)).catch(() => {});
                $U.toast.open({
                    type: "success",
                    message: copy ? $L.l2830 : $L.l2831,
                });
                $U.dialog.close(attrs);
            } finally {
                saving = false;
                m.redraw();
            }
        };
    dialog._screen.size = "small";
    $U.http
        .query({ url: base, background: true } as any)
        .then((res: any) => {
            link = !!res?.link;
            people = res?.people ?? [];
        })
        .finally(() => ((loading = false), m.redraw()));

    return {
        view: () => (
            <article class="ShareThread">
                <header>
                    <div>
                        <h3>{$L.l2832}</h3>
                        <small>{attrs.name}</small>
                    </div>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <section>
                    <p data-share-note>{$L.l2833}</p>
                    <label data-share-link>
                        <input type="checkbox" class="vp:toggle vp:toggle-primary vp:toggle-sm" checked={link} disabled={loading} onchange={(e: Event) => (link = (e.target as HTMLInputElement).checked)} />
                        <span>
                            <b>{$L.l2834}</b>
                            <small>{link ? $L.l2835 : $L.l2836}</small>
                        </span>
                    </label>
                    <div data-share-people>
                        <b>{$L.l1020}</b>
                        <input
                            class="vp:input vp:input-sm vp:w-full"
                            placeholder={$L.l2042}
                            value={q}
                            oninput={(e: InputEvent) => ((q = (e.target as HTMLInputElement).value), search())}
                        />
                        {!!found.length && (
                            <ul data-share-found>
                                {found.map((p) => (
                                    <li>
                                        <button type="button" onclick={() => ((people = [...people, p]), (found = []), (q = ""))}>
                                            <span>{p.name}</span>
                                            <small>{p.email}</small>
                                        </button>
                                    </li>
                                ))}
                            </ul>
                        )}
                        <ul data-share-list>
                            {people.map((p) => (
                                <li>
                                    <span>
                                        <span>{p.name}</span>
                                        <small>{p.email}</small>
                                    </span>
                                    <small>{$L.l2837}</small>
                                    <button type="button" title={$L.l2838} onclick={() => (people = people.filter((x) => x.id != p.id))}>
                                        ✕
                                    </button>
                                </li>
                            ))}
                            {!people.length && !loading && <li data-share-empty>{$L.l2839}</li>}
                        </ul>
                    </div>
                </section>
                <footer>
                    <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" disabled={saving || loading || (!link && !people.length)} onclick={() => save(true)}>
                        {$L.l2840}
                    </button>
                    <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" disabled={saving || loading} onclick={() => save()}>
                        {$L.l2841}
                    </button>
                </footer>
            </article>
        ),
    };
};
