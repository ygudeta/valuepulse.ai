import m from "mithril";
import { $L } from "@core/locales";
import { api, emptySkills, listField, select, skillFields, skillView, type Skills } from "@modules/access/AgentSkills";

/** The role catalog and the five-step flow that hires an agent from it. */

export type CatalogRole = {
    key: string;
    title: string;
    department: string;
    team: string;
    dailyBudgetUsd: number;
    builtIn: boolean;
    skills: Skills;
    charter: string;
    triggers: string[];
};
type Team = { team: string; exists: boolean; permissions: string[] };
type Option = { id: string; name: string };
export type Limits = { agentLimit?: number | null; agentsCounted: number; monthlySpendUsd?: number | null; spentMonthUsd: number };
export type HireAttrs = {
    people: Option[];
    managers: Option[];
    departments: Option[];
    limits?: Limits;
    mode: "catalog" | "hire";
    onhired: (r: { agent: { id: string; clientId: string }; secret: string }, picture: File | null) => void;
    onhire: () => void;
    oncancel: () => void;
};

const usd = (n: number) => `$${n.toFixed(2)}`;
const value = (e: Event) => (e.target as HTMLInputElement).value;

/** Draws the middle square of the chosen picture, so no address made from the file ever reaches the page. */
const preview = async (canvas: HTMLCanvasElement, file: File) => {
    try {
        const image = await createImageBitmap(file);
        const side = Math.min(image.width, image.height);
        canvas.getContext("2d")?.drawImage(image, (image.width - side) / 2, (image.height - side) / 2, side, side, 0, 0, canvas.width, canvas.height);
    } catch {
        canvas.hidden = true; // not a picture the browser can read; saving it reports why
    }
};

export const AgentHire: m.ClosureComponent<HireAttrs> = () => {
    let roles: CatalogRole[] = [],
        teams: Team[] = [],
        canEdit = false,
        error = "",
        busy = false,
        step = 0,
        role: CatalogRole | null = null,
        editing: CatalogRole | null = null,
        isNew = false,
        picture: File | null = null,
        form = { name: "", title: "", team: "", skills: emptySkills(), charter: "", model: "", triggers: [] as string[], responsible: "", supervisor: "", manager: "", department: "", budget: "" };

    const load = async () => {
        try {
            const r = await api<{ roles: CatalogRole[]; teams: Team[]; canEdit: boolean }>("/access/agent-roles-catalog");
            roles = r.roles;
            teams = r.teams;
            canEdit = r.canEdit;
        } catch (e: any) {
            error = e?.response?.message || $L.l104;
        }
        m.redraw();
    };
    load();

    const pick = (r: CatalogRole, departments: Option[]) => {
        role = r;
        form = {
            ...form,
            title: r.title,
            team: r.team,
            skills: structuredClone(r.skills),
            charter: r.charter,
            triggers: [...r.triggers],
            budget: String(r.dailyBudgetUsd),
            department: departments.find((d) => d.name.toLowerCase() == r.department.toLowerCase())?.id ?? "",
        };
        step = 1;
    };
    const problem = () =>
        step == 1 && !form.name.trim()
            ? $L.l6840
            : step == 1 && !form.title.trim()
              ? $L.l6841
              : step == 2 && !form.responsible
                ? $L.l6843
                : step == 3 && form.budget.trim() && !(Number(form.budget) >= 0)
                  ? $L.l6885
                  : "";

    const hire = async (attrs: HireAttrs) => {
        busy = true;
        error = "";
        try {
            const r = await api<{ agent: { id: string; clientId: string }; secret: string }>("/access/agents", "POST", {
                name: form.name.trim(),
                title: form.title.trim(),
                roleId: 0,
                team: form.team,
                catalogKey: role!.key,
                responsibleUserId: Number(form.responsible),
                supervisorUserId: Number(form.supervisor || 0), // 0 means none
                managerId: Number(form.manager || 0),
                departmentId: form.department,
                dailyBudgetUsd: form.budget.trim() ? Number(form.budget) : -1,
                skills: form.skills,
                charter: form.charter,
                model: form.model,
                triggers: form.triggers,
            });
            attrs.onhired(r, picture);
        } catch (e: any) {
            error = e?.response?.message || $L.l104;
        }
        busy = false;
        m.redraw();
    };

    const saveRole = async (e: Event) => {
        e.preventDefault();
        error = "";
        try {
            await api(`/access/agent-roles-catalog${isNew ? "" : `/${editing!.key}`}`, isNew ? "POST" : "PUT", editing);
            editing = null;
            await load();
        } catch (x: any) {
            error = x?.response?.message || $L.l104;
            m.redraw();
        }
    };
    const removeRole = async (r: CatalogRole) => {
        if (!confirm($L.l9048.replace("%name%", r.title))) return;
        await api(`/access/agent-roles-catalog/${r.key}`, "DELETE");
        await load();
    };

    const text = (label: string, name: string, current: string, set: (v: string) => void, type = "text") => (
        <label>
            <span>{label}</span>
            <input class="vp:input vp:input-sm" type={type} name={name} value={current} oninput={(e: Event) => set(value(e))} />
        </label>
    );

    const catalog = (attrs: HireAttrs, choosing: boolean) => (
        <div data-role-catalog>
            {[...new Set(roles.map((r) => r.department))].map((department) => (
                <section key={department} data-catalog-department={department}>
                    <h4>{department}</h4>
                    <ul class="vp:grid vp:gap-2 vp:md:grid-cols-2">
                        {roles
                            .filter((r) => r.department == department)
                            .map((r) => (
                                <li key={r.key} data-catalog-role={r.key} class="vp:rounded-box vp:border vp:border-base-300 vp:p-3">
                                    <b>{r.title}</b>{" "}
                                    <small>
                                        {r.skills.seniority} · {usd(r.dailyBudgetUsd)} {$L.l9040}
                                        {r.builtIn ? "" : ` · ${$L.l9041}`}
                                    </small>
                                    <details>
                                        <summary>{$L.l9002}</summary>
                                        <ul>
                                            {r.skills.skills.map((k) => (
                                                <li>
                                                    {k.name} · {k.level}
                                                </li>
                                            ))}
                                        </ul>
                                    </details>
                                    {choosing ? (
                                        <button type="button" class="vp:btn vp:btn-xs vp:btn-primary" data-pick-role onclick={() => pick(r, attrs.departments)}>
                                            {$L.l9042}
                                        </button>
                                    ) : (
                                        canEdit && [
                                            <button type="button" class="vp:btn vp:btn-xs" data-copy-role onclick={() => ((editing = { ...structuredClone(r), title: `${r.title} ${$L.l9043}` }), (isNew = true))}>
                                                {$L.l9044}
                                            </button>,
                                            !r.builtIn && [
                                                <button type="button" class="vp:btn vp:btn-xs" data-edit-role onclick={() => ((editing = structuredClone(r)), (isNew = false))}>
                                                    {$L.l6850}
                                                </button>,
                                                <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost" data-remove-role onclick={() => removeRole(r)}>
                                                    {$L.l9019}
                                                </button>,
                                            ],
                                        ]
                                    )}
                                </li>
                            ))}
                    </ul>
                </section>
            ))}
        </div>
    );

    const roleForm = () => (
        <form data-integration-form data-role-form novalidate onsubmit={saveRole}>
            {text($L.l6804, "title", editing!.title, (v) => (editing!.title = v))}
            {text($L.l6864, "department", editing!.department, (v) => (editing!.department = v))}
            {text($L.l6805, "team", editing!.team, (v) => (editing!.team = v))}
            {text($L.l6865, "budget", String(editing!.dailyBudgetUsd), (v) => (editing!.dailyBudgetUsd = Number(v)), "number")}
            {skillFields(editing!.skills)}
            <footer>
                <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => (editing = null)}>
                    {$L.l080}
                </button>
                <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary">
                    {$L.l6847}
                </button>
            </footer>
        </form>
    );

    const stepBody = (attrs: HireAttrs): m.Children => {
        const team = teams.find((t) => t.team == form.team);
        const remaining = attrs.limits?.monthlySpendUsd == null ? null : attrs.limits.monthlySpendUsd - attrs.limits.spentMonthUsd;
        const worst = form.budget.trim() ? [usd(Number(form.budget) * 31), remaining == null ? $L.l9051 : $L.l9052.replace("%amount%", usd(remaining))].join(" · ") : $L.l6868;
        const access = [
            <p data-permissions>
                <b>{$L.l9045}</b> (Agent · {form.team}){team?.exists ? "" : ` · ${$L.l9046}`}
                <ul>
                    {team?.permissions.map((p) => (
                        <li>{p}</li>
                    ))}
                </ul>
            </p>,
            <p data-cannot>
                <b>{$L.l9010}</b>
                <ul>
                    {form.skills.limits.cannot.map((p) => (
                        <li>{p}</li>
                    ))}
                </ul>
            </p>,
        ];
        if (step == 0) return catalog(attrs, true);
        if (step == 1)
            return [
                text($L.l5524, "name", form.name, (v) => (form.name = v)),
                text($L.l6804, "title", form.title, (v) => (form.title = v)),
                <label>
                    <span>{$L.l6809}</span>
                    <input
                        type="file"
                        class="vp:file-input vp:file-input-sm"
                        name="picture"
                        accept="image/png,image/jpeg"
                        onchange={(e: Event) => {
                            picture = (e.target as HTMLInputElement).files?.[0] ?? null;
                        }}
                    />
                </label>,
                skillFields(form.skills),
                <label>
                    <span>{$L.l9047}</span>
                    <textarea class="vp:textarea vp:textarea-sm" name="charter" rows="5" value={form.charter} onchange={(e: Event) => (form.charter = value(e))} />
                </label>,
            ];
        const none = { id: "", name: $L.l6821 };
        if (step == 2)
            return [
                select($L.l6806, "responsible", form.responsible, [none, ...attrs.people], (v) => (form.responsible = v)),
                select($L.l9075, "supervisor", form.supervisor, [{ id: "", name: $L.l9076 }, ...attrs.people], (v) => (form.supervisor = v)),
                <small>{$L.l9077}</small>,
                select($L.l6862, "manager", form.manager, [{ id: "", name: $L.l6863 }, ...attrs.managers], (v) => (form.manager = v)),
                select($L.l6864, "department", form.department, [{ id: "", name: $L.l6883 }, ...attrs.departments], (v) => (form.department = v)),
                select($L.l6805, "team", form.team, teams.map((t) => ({ id: t.team, name: t.team })), (v) => (form.team = v)),
            ];
        if (step == 3)
            return [
                access,
                listField($L.l9007, "tools", form.skills.tools, (v) => (form.skills.tools = v)),
                text($L.l9049, "model", form.model, (v) => (form.model = v)),
                text($L.l6865, "budget", form.budget, (v) => (form.budget = v), "number"),
                <p data-worst-case>
                    {$L.l9050}: {worst}
                </p>,
                listField($L.l9053, "triggers", form.triggers, (v) => (form.triggers = v)),
                <small>{$L.l9054}</small>,
            ];
        const name = (list: Option[], id: string, fallback: string) => list.find((x) => x.id == id)?.name ?? fallback;
        const facts: [string, string][] = [
            [$L.l5524, form.name],
            [$L.l6804, form.title],
            [$L.l6806, name(attrs.people, form.responsible, "")],
            [$L.l9075, name(attrs.people, form.supervisor, $L.l9076)],
            [$L.l6862, name(attrs.managers, form.manager, $L.l6863)],
            [$L.l6864, name(attrs.departments, form.department, $L.l6883)],
            [$L.l6824, `Agent · ${form.team}`],
            [$L.l9049, form.model.trim() || $L.l9074],
            [$L.l6865, form.budget.trim() ? usd(Number(form.budget)) : $L.l6868],
            [$L.l9050, worst],
            [$L.l9053, form.triggers.join("; ")],
        ];
        return (
            <div data-hire-review>
                {picture && (
                    <canvas
                        data-hire-picture
                        role="img"
                        aria-label={$L.l6809}
                        width="96"
                        height="96"
                        class="vp:h-12 vp:w-12 vp:rounded-full"
                        oncreate={({ dom }: m.VnodeDOM) => preview(dom as HTMLCanvasElement, picture!)}
                    />
                )}
                <dl data-agent-profile>
                    {facts.map(([k, v]) => [<dt>{k}</dt>, <dd>{v}</dd>])}
                </dl>
                {access}
                {skillView(form.skills)}
            </div>
        );
    };

    const steps = () => [$L.l9055, $L.l9002, $L.l9056, $L.l9057, $L.l9058];

    return {
        view: ({ attrs }) => (
            <div data-hire={attrs.mode}>
                <h3>{attrs.mode == "catalog" ? $L.l9059 : $L.l9060}</h3>
                {attrs.mode == "hire" && (
                    <ol class="vp:steps vp:w-full">
                        {steps().map((label, i) => (
                            <li class={i <= step ? "vp:step vp:step-primary" : "vp:step"} aria-current={i == step ? "step" : undefined}>
                                {label}
                            </li>
                        ))}
                    </ol>
                )}
                {editing ? (
                    roleForm()
                ) : attrs.mode == "catalog" ? (
                    catalog(attrs, false)
                ) : (
                    <div data-integration-form data-hire-step={step}>
                        {/* one keyed child per step, so no field keeps the text of the step before */}
                        {[<div key={step} class="vp:contents">{stepBody(attrs)}</div>]}
                    </div>
                )}
                {error && (
                    <p data-error role="alert">
                        {error}
                    </p>
                )}
                {!editing && (
                    <footer class="vp:flex vp:gap-2">
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={attrs.oncancel}>
                            {$L.l080}
                        </button>
                        {attrs.mode == "hire" && step > 0 && (
                            <button type="button" class="vp:btn vp:btn-sm" data-hire-back onclick={() => ((error = ""), step--)}>
                                {$L.l9061}
                            </button>
                        )}
                        {attrs.mode == "hire" && step > 0 && step < 4 && (
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-hire-next onclick={() => !(error = problem()) && step++}>
                                {$L.l9062}
                            </button>
                        )}
                        {attrs.mode == "hire" && step == 4 && (
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-hire-submit disabled={busy} onclick={() => hire(attrs)}>
                                {$L.l9063}
                            </button>
                        )}
                    </footer>
                )}
            </div>
        ),
    };
};
