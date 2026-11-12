import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";

/**
 * Industry dropdown that fills in suggested business domains.
 *
 * - Picking a listed industry adds the common (core) domains plus that industry's domains.
 * - "Other" lets the user type any industry; an AI agent on the backend proposes its domains.
 * - Suggestions are only ever added (matched by name), so saved domains are never removed or renamed.
 * - Picking again before saving swaps out only the suggestions this picker added; Undo restores the last state.
 */

type Target = { industry?: string | null; departments?: Array<VPTypeCompanies.Department> };

interface IndustryPicker {
    target: Target;
    disabled?: boolean;
    /** Ids of domains added by suggestions (not yet saved), so the list can mark them "New". */
    added: Set<string>;
}

const OTHER = "__other__",
    NONE = "__none__";

let catalog: VPTypeCompanies.IndustryCatalog | undefined,
    loading: Promise<void> | undefined;

const loadCatalog = () =>
    (loading ??= $U.http
        .query<VPTypeCompanies.IndustryCatalog>({ url: $V.api.endpoints.enums.industries })
        .then((data: any) => {
            catalog = data?.data ?? data;
            m.redraw();
        })
        .catch(() => {
            loading = undefined; // allow a retry on next render
        }));

/** Industry catalog for other forms (e.g. backoffice): starts loading on first call, undefined until ready. */
export const industryCatalog = () => {
    loadCatalog();
    return catalog;
};

const sameName = (a?: string, b?: string) => (a ?? "").trim().toLowerCase() == (b ?? "").trim().toLowerCase();

export const IndustryPicker: m.ClosureComponent<IndustryPicker> = () => {
    let message: { text: string; tone: "success" | "info" | "error" } | undefined,
        undo: { industry?: string | null; departments: Array<VPTypeCompanies.Department>; added: string[] } | undefined,
        /** Dropdown value; undefined = follow the saved industry. */
        choice: string | undefined,
        custom = "",
        generating = false;

    /** Replace unsaved suggestions with `domains` (plus core), recording an undo point. */
    const apply = (
        attrs: IndustryPicker,
        industry: string | null,
        label: string,
        domains: Array<VPTypeCompanies.DomainSeed>,
        byAi = false,
    ) => {
        const { target, added } = attrs;
        if (!catalog) return;
        target.departments ??= [];
        undo = {
            industry: target.industry ?? null,
            departments: target.departments.map((d) => ({ ...d })),
            added: [...added],
        };

        // Drop unsaved suggestions from a previous pick; keep everything the user already had or typed.
        target.departments = target.departments.filter((d) => !added.has(d.id));
        added.clear();

        let count = 0;
        for (const s of [...catalog.core, ...domains]) {
            // Skip what the company already covers: same name, or a domain already using this acronym
            // (e.g. existing "Management" MGT covers suggested "Executive Management" MGT).
            if (target.departments.some((d) => sameName(d.name, s.name) || (!!d.short && sameName(d.short, s.short))))
                continue;
            const id = $U.random.id();
            target.departments.push({ id, name: s.name, short: s.short, symbol: s.symbol, color: s.color } as never);
            added.add(id);
            count++;
        }

        target.industry = industry;
        message = count
            ? {
                  tone: "success",
                  text: (byAi ? $L.l788 : $L.l778).replace("%count%", String(count)).replace("%industry%", label),
              }
            : { tone: "info", text: $L.l779.replace("%industry%", label) };
    };

    const generate = (attrs: IndustryPicker) => {
        const industry = custom.trim();
        if (!industry || generating) return;
        generating = true;
        message = undefined;
        $U.http
            .query<any>({
                url: $V.api.endpoints.enums.industriesSuggest,
                method: "POST",
                body: { industry },
                background: true, // errors are shown inline below, not as a toast
            })
            .then((res: any) => {
                const data = res?.data ?? res;
                // The backend maps a typed name that matches a listed industry to that industry's key.
                apply(attrs, data.key ?? data.industry ?? industry, data.industry ?? industry, data.domains ?? [], !!data.generated);
                if (data.key) choice = data.key;
            })
            .catch((e: any) => {
                message = { tone: "error", text: e?.response?.message || e?.message || $L.l786 };
            })
            .finally(() => {
                generating = false;
                m.redraw();
            });
    };

    return {
        oninit: () => {
            loadCatalog();
        },
        view: ({ attrs }) => {
            const { target, disabled } = attrs;
            if (!catalog) return <div class="IndustryPicker vp:skeleton vp:h-12 vp:rounded-field" />;

            const saved = target.industry ?? null,
                savedIsListed = !saved || catalog.industries.some((i) => i.key == saved),
                value = choice ?? (saved == null ? "" : savedIsListed ? saved : OTHER);
            if (value == OTHER && !custom && saved && !savedIsListed) custom = saved;

            return (
                <div class="IndustryPicker">
                    <p data-hint>{$L.l776}</p>
                    <label class="vp:floating-label">
                        <span>{$L.l775}</span>
                        <select
                            class="vp:select vp:w-full"
                            aria-label={$L.l775}
                            disabled={disabled || generating}
                            value={value}
                            onchange={(e: Event) => {
                                const v = (e.target as HTMLSelectElement).value;
                                choice = v;
                                if (v == OTHER) {
                                    message = undefined;
                                    return; // wait for the user to type and generate
                                }
                                if (v == NONE) return apply(attrs, null, $L.l782, []);
                                const pack = catalog!.industries.find((i) => i.key == v);
                                if (pack) apply(attrs, pack.key, pack.label, pack.domains);
                            }}
                        >
                            {value == "" && (
                                <option value="" disabled>
                                    {$L.l783}
                                </option>
                            )}
                            {catalog.industries.map((i) => (
                                <option value={i.key}>
                                    {i.label} · {catalog!.core.length + i.domains.length} {$L.l073.toLowerCase()}
                                </option>
                            ))}
                            <option value={NONE}>{$L.l789}</option>
                            <option value={OTHER}>{$L.l784}</option>
                        </select>
                    </label>

                    {value == OTHER && (
                        <form
                            data-custom
                            onsubmit={(e: Event) => {
                                e.preventDefault();
                                generate(attrs);
                            }}
                        >
                            <input
                                class="vp:input vp:flex-1"
                                type="text"
                                maxlength={80}
                                placeholder={$L.l785}
                                aria-label={$L.l785}
                                value={custom}
                                disabled={disabled || generating}
                                oninput={(e: InputEvent) => (custom = (e.target as HTMLInputElement).value)}
                            />
                            <button
                                type="submit"
                                class="vp:btn vp:btn-primary"
                                disabled={disabled || generating || !custom.trim()}
                            >
                                <i class={generating ? $A.icons.ui.spinnerRing : $A.icons.ui.sparkleFill} />
                                {$L.l786}
                            </button>
                        </form>
                    )}

                    {generating && (
                        <div role="status" data-message data-tone="info">
                            <i class={$A.icons.ui.spinnerRing} />
                            <span>{$L.l787.replace("%industry%", custom.trim())}</span>
                        </div>
                    )}

                    {!generating && message && (
                        <div role="status" data-message data-tone={message.tone}>
                            <i
                                class={
                                    message.tone == "success"
                                        ? "vp:i-[hugeicons--checkmark-circle-02]"
                                        : message.tone == "error"
                                          ? "vp:i-[hugeicons--alert-circle]"
                                          : $A.icons.ui.info
                                }
                            />
                            <span>{message.text}</span>
                            {undo && message.tone != "error" && (
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-ghost vp:btn-xs"
                                    disabled={disabled}
                                    onclick={() => {
                                        if (!undo) return;
                                        target.industry = undo.industry;
                                        target.departments = undo.departments;
                                        attrs.added.clear();
                                        undo.added.forEach((id) => attrs.added.add(id));
                                        undo = undefined;
                                        message = undefined;
                                        choice = undefined;
                                    }}
                                >
                                    {$L.l780}
                                </button>
                            )}
                        </div>
                    )}
                </div>
            );
        },
    };
};
