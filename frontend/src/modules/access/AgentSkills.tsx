import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";

/** An agent's skill profile: shown on its page, and edited both there and while hiring. It grants nothing. */

export type Skills = {
    seniority: string;
    expertise: string[];
    skills: { name: string; level: string }[];
    languages: string[];
    canDesign: string[];
    tools: string[];
    ticketKinds: string[];
    areas: { area: string; part: string }[];
    owns: string;
    alsoResponsibleFor: { title: string; work: string; startsFrom: string }[];
    workingStyle: string;
    limits: { responsibleFor: string; can: string[]; cannot: string[] };
};

export const SENIORITIES = ["Associate", "Mid", "Senior", "Staff", "Principal", "Distinguished"];
export const LEVELS = ["Expert", "Strong", "Working"];

export const api = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http.query<any>({ url, method, ...(body !== undefined ? { body } : {}), background: true } as any) as Promise<T>;

export const emptySkills = (): Skills => ({
    seniority: "Senior",
    expertise: [],
    skills: [],
    languages: [],
    canDesign: [],
    tools: [],
    ticketKinds: [],
    areas: [],
    owns: "",
    alsoResponsibleFor: [],
    workingStyle: "",
    limits: { responsibleFor: "", can: [], cannot: [] },
});

const lines = (text: string) => text.split("\n").map((s) => s.trim()).filter(Boolean);

/** A list edited as one item per line. */
export const listField = (label: string, name: string, items: string[], set: (v: string[]) => void) => (
    <label>
        <span>{label}</span>
        <textarea
            class="vp:textarea vp:textarea-sm"
            name={name}
            rows="3"
            oncreate={({ dom }) => ((dom as HTMLTextAreaElement).value = items.join("\n"))}
            onchange={(e: Event) => set(lines((e.target as HTMLTextAreaElement).value))}
        />
    </label>
);

export const select = (label: string, name: string, current: string, options: { id: string; name: string }[], set: (v: string) => void) => (
    <label>
        <span>{label}</span>
        <select class="vp:select vp:select-sm" name={name} onchange={(e: Event) => set((e.target as HTMLSelectElement).value)}>
            {options.map((o) => (
                <option value={o.id} selected={o.id == current}>
                    {o.name}
                </option>
            ))}
        </select>
    </label>
);

export const skillFields = (s: Skills) => [
    select($L.l9001, "seniority", s.seniority, SENIORITIES.map((x) => ({ id: x, name: x })), (v) => (s.seniority = v)),
    <fieldset data-skill-list>
        <legend>{$L.l9002}</legend>
        {s.skills.map((k, i) => (
            <div class="vp:flex vp:gap-2" data-skill-row>
                <input class="vp:input vp:input-sm vp:flex-1" aria-label={$L.l9002} value={k.name} onchange={(e: Event) => (k.name = (e.target as HTMLInputElement).value)} />
                <select class="vp:select vp:select-sm vp:w-32" aria-label={`${$L.l9003} ${k.name}`} onchange={(e: Event) => (k.level = (e.target as HTMLSelectElement).value)}>
                    {LEVELS.map((l) => (
                        <option value={l} selected={l == k.level}>
                            {l}
                        </option>
                    ))}
                </select>
                <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost" aria-label={`${$L.l9019} ${k.name}`} onclick={() => s.skills.splice(i, 1)}>
                    <i class="vp:i-[hugeicons--cancel-01]" aria-hidden="true" />
                </button>
            </div>
        ))}
        <button type="button" class="vp:btn vp:btn-xs" data-add-skill onclick={() => s.skills.push({ name: "", level: "Working" })}>
            {$L.l9018}
        </button>
    </fieldset>,
    listField($L.l9004, "expertise", s.expertise, (v) => (s.expertise = v)),
    listField($L.l9005, "languages", s.languages, (v) => (s.languages = v)),
    listField($L.l9006, "canDesign", s.canDesign, (v) => (s.canDesign = v)),
    listField($L.l9007, "tools", s.tools, (v) => (s.tools = v)),
    listField($L.l9008, "ticketKinds", s.ticketKinds, (v) => (s.ticketKinds = v)),
    <label>
        <span>{$L.l9009}</span>
        <textarea class="vp:textarea vp:textarea-sm" name="workingStyle" rows="2" value={s.workingStyle} onchange={(e: Event) => (s.workingStyle = (e.target as HTMLTextAreaElement).value)} />
    </label>,
    listField($L.l9010, "cannot", s.limits.cannot, (v) => (s.limits.cannot = v)),
];

const row = (label: string, items: m.Children[], key: string) =>
    items.filter(Boolean).length ? [<dt>{label}</dt>, <dd data-skill={key}>{items.map((x) => <div>{x}</div>)}</dd>] : null;

export const skillView = (s: Skills) => (
    <dl data-skills-view>
        {row($L.l9001, [s.seniority], "seniority")}
        {row($L.l9004, s.expertise, "expertise")}
        {row($L.l9002, s.skills.map((k) => `${k.name} · ${k.level}`), "skills")}
        {row($L.l9005, s.languages, "languages")}
        {row($L.l9006, s.canDesign, "canDesign")}
        {row($L.l9007, s.tools, "tools")}
        {row($L.l9008, s.ticketKinds, "ticketKinds")}
        {row($L.l9012, s.areas.map((a) => `${a.area} · ${a.part}`), "areas")}
        {row($L.l9013, [s.owns], "owns")}
        {row($L.l9014, s.alsoResponsibleFor.map((a) => `${a.title}: ${a.work} (${a.startsFrom})`), "also")}
        {row($L.l9009, [s.workingStyle], "workingStyle")}
        {row($L.l9015, [s.limits.responsibleFor], "responsibleFor")}
        {row($L.l9016, s.limits.can, "can")}
        {row($L.l9010, s.limits.cannot, "cannot")}
    </dl>
);

export type About = { charter?: string | null; platformWork?: string | null; trendTopics: string[]; trendSources: string[]; triggers: string[] };

/** What the agent is for in words: its charter, its platform work, what it follows and what starts its work. */
const aboutView = (a: About) => (
    <dl data-agent-about>
        {row($L.l9047, [a.charter && <p class="vp:whitespace-pre-wrap">{a.charter}</p>], "charter")}
        {row($L.l9071, [a.platformWork && <p class="vp:whitespace-pre-wrap">{a.platformWork}</p>], "platformWork")}
        {row($L.l9072, a.trendTopics, "trendTopics")}
        {row($L.l9073, a.trendSources, "trendSources")}
        {row($L.l9053, a.triggers, "triggers")}
    </dl>
);

/** The Profile part of an agent's page. */
export const AgentProfileTab: m.ClosureComponent<{ agentId: string; canEdit: boolean; source?: Record<string, string> | null; about?: About | null }> = ({ attrs }) => {
    let skills: Skills | null = null,
        draft: Skills | null = null,
        error = "";
    const load = async () => {
        try {
            const r = await api<Skills>(`/access/agents/${attrs.agentId}/skills`);
            skills = Array.isArray(r?.skills) && r.limits ? r : null;
        } catch (e: any) {
            error = e?.response?.message || $L.l104;
        }
        m.redraw();
    };
    load();
    const save = async (e: Event) => {
        e.preventDefault();
        error = "";
        try {
            skills = await api<Skills>(`/access/agents/${attrs.agentId}/skills`, "PUT", draft);
            draft = null;
        } catch (x: any) {
            error = x?.response?.message || $L.l104;
        }
        m.redraw();
    };
    return {
        view: ({ attrs: { canEdit, source, about } }) => (
            <div data-skill-profile>
                <h4>{$L.l9000}</h4>
                <p data-explain>{$L.l9011}</p>
                {error && (
                    <p data-error role="alert">
                        {error}
                    </p>
                )}
                {draft ? (
                    <form data-integration-form data-skills-form novalidate onsubmit={save}>
                        {skillFields(draft)}
                        <footer>
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => (draft = null)}>
                                {$L.l080}
                            </button>
                            <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary">
                                {$L.l6847}
                            </button>
                        </footer>
                    </form>
                ) : (
                    skills && [
                        skillView(skills),
                        canEdit && (
                            <button type="button" class="vp:btn vp:btn-sm" data-edit-skills onclick={() => (draft = structuredClone(skills))}>
                                {$L.l9017}
                            </button>
                        ),
                    ]
                )}
                {about && aboutView(about)}
                {source && Object.keys(source).length ? (
                    <details data-agent-source>
                        <summary>{$L.l9020}</summary>
                        {Object.entries(source).map(([name, text]) => [<b>{name}</b>, <pre class="vp:whitespace-pre-wrap">{text}</pre>])}
                    </details>
                ) : null}
            </div>
        ),
    };
};
