import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { PageWrapper } from "@elements/PageWrapper";
import { FormInput } from "@elements/FormInput";
import { FormTextarea } from "@elements/FormTextarea";
import { FloatingPopper } from "@elements/FloatingPopper";
import { FormSelect } from "@elements/FormSelect";
import { BoxesSelect } from "@elements/BoxesSelect";
import { EntityAvatar } from "@elements/EntityAvatar";
import { EntityPick } from "@elements/EntityPick";
import { FormSchedule } from "@elements/FormSchedule";

/* 
import { JobRecords } from "@modules/jobs/JobRecords";
import { ProductOntology } from "@modules/products/ProductOntology";
import { ProductRecords } from "@modules/products/ProductRecords";
import { RoleUpsert } from "@modules/roles/RoleUpsert";
import { ThreadDrawer } from "@modules/aichats/ThreadDrawer";
import { ConnectionUpsert } from "@modules/connections/ConnectionUpsert";
import { ProfileAdd } from "@modules/repositories/ProfileAdd";
import { RepositoryRecords } from "@modules/repositories/RepositoryRecords";
import { ProfileResult } from "@modules/repositories/ProfileResult";
import { BIBoardUpsert } from "@modules/bi/BIBoardUpsert";
import { UserUpsert } from "@modules/users/UserUpsert";
import { RoleRecords } from "@modules/roles/RoleRecords";
import { UserRecords } from "@modules/users/UserRecords";
import { ConnectionRecords } from "@modules/connections/ConnectionRecords";
import { ProductUpsert } from "@modules/products/ProductUpsert";
import { RepositoryLineage } from "@modules/repositories/RepositoryLineage";
import { WorkflowRequest } from "@modules/workflows/WorkflowRequest";
import { WorkflowRecords } from "@modules/workflows/WorkflowRecords";
import { QuickSearch } from "@elements/QuickSearch"; */

const compn: m.ClosureComponent = () => {
    let text = "Hi Everyone!";
    return {
        view: () => (
            <div>
                <input
                    type="text"
                    value={text}
                    oninput={(event: Event) => {
                        text = (event.target as HTMLInputElement).value;
                    }}
                />
                <p>{text}</p>
            </div>
        ),
    };
};

const entity = {
        text: "Entity Some Text",
        select: "0",
        box: 1,
        multi: [3],
    },
    entityX = {
        //schedule: { cron: "2 2 2 2 2" },
    };

export const TestPage: m.ClosureComponent = () => {
    $V.api.isProto || m.route.set($V.routes.list.home);
    let text = "some text";
    return {
        oncreate: async () => {
            await $U.dom.nextFrame();
            await new Promise((resolve) => setTimeout(resolve, 500));
            m.redraw();
            //Job Records
            /* $U.http
                .document({ path: $V.api.endpoints.jobs.document })
                .get()
                .then((entity) => $U.dialog.open(JobRecords, { entity: entity as any, tab: "details" })); */
            //Product Records
            /* $U.http
                .document({ path: $V.api.endpoints.products.document })
                .get()
                .then((entity) =>
                    $U.dialog.open(ProductRecords, { entity: entity as any, tab: "details" }),
                ); */
            //Product Permissions
            /* $U.http
                .document({ path: $V.api.endpoints.products.document })
                .get()
                .then((entity) => $U.dialog.open(ProductRecords, { entity: entity as any, tab: "permissions" })); */
            //Role Upsert
            /* $U.http
                .document({ path: $V.api.endpoints.roles.document })
                .get()
                .then((entity) => $U.dialog.open(RoleUpsert, { entity: entity as any })); */
            //User upsert
            /* $U.http
                .document({ path: $V.api.endpoints.users.document })
                .get()
                .then((entity) => $U.dialog.open(UserUpsert, { entity: entity as any })); */
            //Role Records
            /* $U.http
                .document({ path: $V.api.endpoints.roles.document })
                .get()
                .then((entity) =>
                    $U.dialog.open(RoleRecords, { entity: entity as any, tab: "members" }),
                ); */
            //User Records
            /* $U.http
                .document({ path: $V.api.endpoints.users.document })
                .get()
                .then((entity) => $U.dialog.open(UserRecords, { entity: entity as any })); */
            //Connection Records
            /* $U.http
                .document({ path: $V.api.endpoints.connections.document })
                .get()
                .then((entity) =>
                    $U.dialog.open(ConnectionRecords, { entity: entity as any, tab: "repository" }),
                ); */
            //Product Upsert
            /* $U.http
                //.document({ path: $V.api.endpoints.products[360] })
                .document({ path: $V.api.endpoints.products.document })
                .get()
                .then((entity) => $U.dialog.open(ProductUpsert, { entity: entity as any })); */
            //Lineage
            /* $U.http
                .document({ path: $V.api.endpoints.products[360] })
                .get()
                .then((entity) =>
                    $U.dialog.open(RepositoryLineage, {
                        source: { from: "product", entity: entity as any },
                    }),
                ); */
            /* $U.http
                .document({ path: $V.api.endpoints.products.document })
                .get()
                .then((entity) =>
                    $U.dialog.open(RepositoryLineage, {
                        source: { from: "product", entity: entity as any },
                    }),
                ); */
            //Workflow request
            /* $U.http
                .document({ path: $V.api.endpoints.products.document })
                .get()
                .then((entity) => $U.dialog.open(WorkflowRequest, { product: entity as any })); */
            //Workflow details
            /* $U.http
                .document({ path: $V.api.endpoints.workflows.document })
                .get()
                .then((entity) => $U.dialog.open(WorkflowRecords, { entity: entity as any })); */
            //Thread Drawer
            /* $U.http
                .document({ path: $V.api.endpoints.threads.document })
                .get()
                .then((entity) => $U.dialog.open(ThreadDrawer, { entity: entity as any, tab: "details" })); */
            //Quick Search
            /* $U.dialog.open(QuickSearch); */
            //BI Upsert
            /* setTimeout(() => {
                $U.http
                    .document({ path: $V.api.endpoints.bi.document })
                    .get()
                    .then((entity) => $U.dialog.open(BIBoardUpsert, { entity: entity as any }));
            }, 500); */
            //Repository Record
            /* setTimeout(() => {
                $U.http
                    .document({ path: $V.api.endpoints.repository.document })
                    .get()
                    .then((entity) => $U.dialog.open(RepositoryRecords, { entity: entity as any, tab: "quality" }));
            }, 500); */
            //Profile Result
            /* setTimeout(() => {
                $U.http
                    .document({ path: $V.api.endpoints.repository.profile })
                    .get()
                    .then((entity) => $U.dialog.open(ProfileResult, { entity: entity as any }));
            }, 500); */
            //Profile Add
            /* setTimeout(() => {
                $U.http
                    .document({ path: $V.api.endpoints.repository.document })
                    .get()
                    .then((entityx) => $U.dialog.open(ProfileAdd, { entity: entityx as any }));
            }, 500); */
            //Product Ontology
            /* setTimeout(() => {
                $U.http
                    .document({ path: $V.api.endpoints.products.ontology })
                    .get()
                    .then((entityx) => $U.dialog.open(ProductOntology, { product: entityx as any }));
            }, 500); */
        },
        view: () =>
            m(
                PageWrapper,
                { className: "TestPage" },
                <section>
                    <b>Test Page</b>
                    <p>
                        No one shall be subjected to arbitrary arrest, detention or exile. Everyone is entitled in full
                        equality to a fair and public hearing by an independent and impartial tribunal, in the
                        determination of his rights and obligations and of any criminal charge against him. No one shall
                        be subjected to arbitrary interference with his privacy, family, home or correspondence, nor to
                        attacks upon his honour and reputation. Everyone has the right to the protection of the law
                        against such interference or attacks.
                    </p>
                    <b>Pickers</b>
                    <div class="vp:grid vp:max-w-96 vp:gap-4 vp:p-12">
                        {/** Schedule */}
                        {m(FormSchedule, {
                            target: entity,
                            field: "schedule",
                            title: $L.l333,
                            required: true,
                        })}
                        {/** ScheduleX */}
                        {m(FormSchedule, {
                            target: entityX,
                            field: "schedule",
                            title: "Schedule X",
                            required: true,
                        })}
                        {/** Platform */}
                        {m(EntityPick, {
                            target: entity,
                            field: "platform",
                            path: $V.api.endpoints.enums.platforms,
                            from: "platform",
                            title: $L.l083,
                            required: true,
                        })}
                        {/** Connection */}
                        {m(EntityPick, {
                            target: entity,
                            field: "connection",
                            path: $V.api.endpoints.connections.collection,
                            from: "connection",
                            title: $L.l038,
                            required: true,
                        })}
                        {/** Department */}
                        {m(EntityPick, {
                            target: entity,
                            field: "department",
                            path: $V.api.endpoints.companies.document,
                            from: "department",
                            title: $L.l094,
                            required: true,
                            attached: "departments",
                        })}
                        {/** Form Select */}
                        {m(FormSelect, {
                            title: "Hey There",
                            required: true,
                            target: entity,
                            field: "select",
                            options: [
                                { id: 1, name: "One" },
                                { id: 2, name: "Two" },
                                { id: 3, name: "Three" },
                                { id: 4, name: "Four" },
                            ],
                            name: (item) => item.id + item.name,
                        })}
                    </div>
                    <b>Components</b>
                    <div class="vp:p-12">
                        <span class="vp:flex vp:gap-2">
                            {m(EntityAvatar)}
                            {m(EntityAvatar, {
                                symbol: "vp:i-[mdi--factory]",
                                color: "oklch(78% 0.154 211.53)",
                            })}
                            {m(EntityAvatar, {
                                symbol: "vp:i-[mdi--sale]",
                                color: "oklch(70% 0.165 254.624)",
                            })}
                            {m(EntityAvatar, {
                                symbol: "vp:i-[mdi--cash-multiple]",
                                color: "oklch(70% 0.183 293.541)",
                            })}
                            {m(EntityAvatar, {
                                symbol: "vp:i-[mdi--bullhorn]",
                                color: "oklch(74% 0.238 322.16)",
                            })}
                            {m(EntityAvatar, {
                                symbol: "vp:i-[mdi--cart-plus]",
                                color: "oklch(47% 0.114 61.907)",
                            })}
                            {m(EntityAvatar, {
                                symbol: "vp:i-[mdi--headset]",
                                color: "oklch(76% 0.177 163.223)",
                            })}
                            {m(EntityAvatar, {
                                symbol: "vp:i-[mdi--account-group]",
                                color: "oklch(84% 0.238 128.85)",
                            })}
                            {m(EntityAvatar, {
                                symbol: "vp:i-[mdi--briefcase-account-outline]",
                                color: "oklch(82% 0.189 84.429)",
                            })}
                        </span>
                    </div>
                    <b>Theme</b>
                    <div class="vp:p-12">
                        <button class="vp:btn" onclick={() => $U.theme.swap()}>
                            Swap
                        </button>
                        <button class="vp:btn" onclick={() => $U.theme.set(false)}>
                            System
                        </button>
                        <button class="vp:btn" onclick={() => $U.theme.set("light")}>
                            Light
                        </button>
                        <button class="vp:btn" onclick={() => $U.theme.set("dark")}>
                            Dark
                        </button>
                        <button class="vp:btn vp:btn-xs">Extra Small</button>
                    </div>
                    <b>Floatings</b>
                    <div class="vp:flex vp:gap-2 vp:p-12">
                        <p>
                            <input
                                type="text"
                                class="vp:input"
                                value={text}
                                oninput={(event: Event) => {
                                    /*@ts-ignore*/
                                    //$V.inp = event.target.value;
                                    text = event.target.value;
                                }}
                            />
                            <textarea
                                class="vp:textarea"
                                oninput={(event: Event) => {
                                    /*@ts-ignore*/
                                    $V.inp = event.target.value;
                                }}
                            />
                        </p>

                        {m(FloatingPopper, {
                            anchor: <button class="vp:btn vp:btn-sm">Greet</button>,
                            items: [
                                $V.storage.theme_dark
                                    ? null
                                    : {
                                          id: "1",
                                          opened: true,
                                          arrow: true,
                                          //trigger: "hover",
                                          placement: "left-start",
                                          mode: "toggle",
                                          content: true ? (
                                              m(compn)
                                          ) : (
                                              <ul
                                                  class="vp:p-4"
                                                  oncreate={() => console.log("right toggle float created")}
                                              >
                                                  <li>
                                                      <b>{text}</b>
                                                  </li>
                                                  <b>{$V.storage.theme_dark ? "dark" : "light"}</b>
                                                  <p>Hi there Hi there Hi there</p>
                                                  <p>Hi there Hi there Hi there</p>
                                                  <p>Hi there Hi there Hi there</p>
                                                  <p>Hi there Hi there Hi there</p>
                                                  <p>Hi there Hi there Hi there</p>
                                                  <p>Hi there Hi there Hi there</p>
                                                  <p>Hi there Hi there Hi there</p>
                                                  <p>Hi there Hi there Hi there</p>
                                                  <p>Hi there Hi there Hi there</p>
                                                  <p>Hi there Hi there Hi there</p>
                                                  <p>Hi there Hi there Hi there</p>
                                                  <p>Hi there Hi there Hi there</p>
                                                  <p>Hi there Hi there Hi there</p>
                                                  <p>Hi there Hi there Hi there</p>
                                                  <p>Hi there Hi there Hi there</p>
                                              </ul>
                                          ),
                                      },
                                {
                                    id: "2",
                                    placement: "top-end",
                                    margin: 0.1,
                                    trigger: "hover",
                                    content: <p>Top Left start content</p>,
                                },
                                {
                                    id: "3",
                                    placement: "right-start",
                                    arrow: $V.storage.theme_dark,
                                    //arrow: true,
                                    mode: "toggle",
                                    opened: true,
                                    content: (
                                        <div class="vp:p-4" oncreate={() => console.log("left toggle float created")}>
                                            <b>3</b>
                                            <p>
                                                <b>{text}</b>
                                            </p>
                                            <p>color: {$V.storage.theme_dark ? "dark" : "light"}</p>
                                            <p>system: {$V.storage.theme_system ? "yes" : "no"}</p>
                                            <p>Hi there Hi there Hi there</p>
                                            <p>Hi there Hi there Hi there</p>
                                            <p>Hi there Hi there Hi there</p>
                                            <p>Hi there Hi there Hi there</p>
                                            <p>Hi there Hi there Hi there</p>
                                            <p>Hi there Hi there Hi there</p>
                                            <p>Hi there Hi there Hi there</p>
                                            <p>Hi there Hi there Hi there</p>
                                            <p>Hi there Hi there Hi there</p>
                                            <p>Hi there Hi there Hi there</p>
                                            <p>Hi there Hi there Hi there</p>
                                            <p>Hi there Hi there Hi there</p>
                                            <p>Hi there Hi there Hi there</p>
                                            <p>Hi there Hi there Hi there</p>
                                            <p>Hi there Hi there Hi there</p>
                                            <input
                                                type="text"
                                                class="vp:input"
                                                value={text}
                                                oninput={(event: Event) => {
                                                    /*@ts-ignore*/
                                                    //$V.inp = event.target.value;
                                                    text = event.target.value;
                                                }}
                                            />
                                        </div>
                                    ),
                                },
                                {
                                    id: "4",
                                    placement: "right",
                                    trigger: "hover",
                                    margin: 0.1,
                                    content: <p>Right</p>,
                                },
                                {
                                    id: "5",
                                    //mode: "toggle",
                                    //trigger: "hover",
                                    //opened: true,
                                    placement: "top-start",
                                    content: (
                                        <p>
                                            No one shall be subjected to arbitrary arrest, detention or exile.{" "}
                                            <b>{text}</b>
                                        </p>
                                    ),
                                },
                            ],
                        })}

                        {m(FloatingPopper, {
                            anchor: <button class="vp:btn vp:btn-sm">Anchor1</button>,
                            content: <b>Content1</b>,
                        })}
                        {m(FloatingPopper, {
                            anchor: <button class="vp:btn vp:btn-sm">Anchor2</button>,
                            content: <b>Content2</b>,
                        })}
                    </div>
                    <b>Form Controls</b>
                    <div class="vp:m-12 vp:grid vp:gap-6">
                        {m(BoxesSelect, {
                            className: "vp:max-w-72",
                            target: entity,
                            field: "box",
                            options: [{ value: 1 }, { value: 2, tone: "warning" }],
                        })}
                        {m(BoxesSelect, {
                            className: "vp:max-w-72",
                            mark: true,
                            target: entity,
                            tone: "error",
                            field: "box",
                            options: [{ value: 1 }, { value: 2, tone: "secondary" }],
                        })}
                        {m(BoxesSelect, {
                            className: "vp:max-w-72",
                            mark: true,
                            target: entity,
                            tone: "info",
                            field: "box",
                            options: [{ value: 1 }, { value: 2 }],
                        })}
                        {m(BoxesSelect, {
                            className: "vp:max-w-72",
                            mark: true,
                            target: entity,
                            field: "box",
                            options: [
                                {
                                    value: 1,
                                    content: (
                                        <span data-info-lined>
                                            Name
                                            <small>First & Last</small>
                                        </span>
                                    ),
                                },
                                {
                                    value: 2,
                                    tone: "success",
                                    content: (
                                        <span data-info-lined>
                                            Gender
                                            <small>Male & Female</small>
                                        </span>
                                    ),
                                },
                            ],
                        })}
                        {m(BoxesSelect, {
                            mode: "multi",
                            className: "vp:max-w-72",
                            mark: true,
                            //tone: "success",
                            target: entity,
                            field: "multi",
                            options: [{ value: 1 }, { value: 2 }, { value: 3 }, { value: 4 }],
                        })}
                        {m(BoxesSelect, {
                            mode: "multi",
                            className: "vp:max-w-72",
                            mark: true,
                            target: entity,
                            field: "multi",
                            options: [
                                { value: 1, tone: "accent" },
                                { value: 2, tone: "success" },
                                { value: 3, tone: "info" },
                                { value: 4, tone: "primary" },
                            ],
                        })}
                        {m(BoxesSelect, {
                            mode: "multi",
                            className: "vp:w-84 vp:*:flex-1/3!",
                            mark: true,
                            target: entity,
                            field: "multi",
                            options: [
                                { value: 1, tone: "warning" },
                                { value: 2, tone: "error" },
                                { value: 3, tone: "secondary" },
                                { value: 4 },
                            ],
                        })}
                        {m(FormSelect, {
                            title: "Hey There",
                            required: true,
                            target: entity,
                            field: "select",
                            options: [
                                { id: 1, name: "One" },
                                { id: 2, name: "Two" },
                                { id: 3, name: "Three" },
                                { id: 4, name: "Four" },
                            ],
                            description: entity.select,
                            name: (item) => item.id + item.name,
                        })}
                        {m(FormInput, {
                            title: "Password",
                            placeholder: "Enter your password here...",
                            required: true,
                            //target:entity,
                            //field: "",
                            type: "password",
                            description:
                                "No one shall be subjected to arbitrary interference with his privacy, family, home or correspondence, nor to attacks upon his honour and reputation.",
                        })}
                        {m(FormInput, {
                            title: "Free Text",
                            required: true,
                        })}
                        {m(FormTextarea, {
                            title: "Hey There",
                            required: true,
                        })}
                        {m(FormInput, {
                            title: "Free Text",
                            required: true,
                            type: "datetime-local",
                        })}
                        <div class="vp:join vp:w-full">
                            {m(FormInput, {
                                required: true,
                            })}
                            {m(FormInput, {
                                required: true,
                            })}
                        </div>
                        Shallow
                        <div class="vp:join">
                            <input type="text" class="vp:input vp:join-item" />
                            <input type="text" class="vp:input vp:join-item" />
                        </div>
                        Hybrid Horizontal (default)
                        <div class="vp:join">
                            <div>
                                {m(FormInput, {
                                    placeholder: "Nested pass..",
                                    required: true,
                                    type: "password",
                                })}
                            </div>
                            <input type="text" class="vp:input vp:join-item" />
                            <button class="vp:btn vp:join-item">Run</button>
                            {m(FormInput, {
                                placeholder: "Nested pass..",
                            })}

                            <div>
                                <button class="vp:btn vp:join-item">Do</button>
                            </div>
                            <button class="vp:btn vp:join-item">Hi</button>
                            <div>
                                <select class="vp:select vp:join-item">
                                    <option disabled selected>
                                        Choose
                                    </option>
                                    <option>Sci-fi</option>
                                    <option>Drama</option>
                                    <option>Action</option>
                                </select>
                            </div>
                            <div>
                                <div>
                                    <button class="vp:btn vp:join-item">Action</button>
                                </div>
                            </div>
                            {m(FormInput, {
                                placeholder: "Enter your password here...",
                                required: true,
                                type: "password",
                            })}
                            <div>
                                {m(FormInput, {
                                    placeholder: "Nested pass..",
                                    required: true,
                                    type: "password",
                                })}
                            </div>
                            <div>
                                <div>
                                    <input class="vp:input vp:join-item" placeholder="Search" />
                                </div>
                            </div>
                            <select class="vp:select vp:join-item">
                                <option disabled selected>
                                    Filter
                                </option>
                                <option>Sci-fi</option>
                                <option>Drama</option>
                                <option>Action</option>
                            </select>
                            <div class="vp:indicator">
                                <span class="vp:indicator-item vp:badge vp:badge-secondary">new</span>
                                <button class="vp:btn vp:join-item">Search</button>
                            </div>
                        </div>
                        Hybrid Vertical
                        <div class="vp:join vp:max-w-64 vp:join-vertical">
                            <div>
                                {m(FormInput, {
                                    placeholder: "Nested pass..",
                                    required: true,
                                    type: "password",
                                })}
                            </div>
                            <input type="text" class="vp:input vp:join-item" />
                            <select class="vp:select vp:join-item">
                                <option disabled selected>
                                    Choose
                                </option>
                                <option>Sci-fi</option>
                                <option>Drama</option>
                                <option>Action</option>
                            </select>
                            <input type="text" class="vp:input vp:join-item" />
                            <button class="vp:btn vp:join-item">Do</button>

                            <div>
                                <div>
                                    <button class="vp:btn vp:join-item vp:w-full">Action</button>
                                </div>
                            </div>
                            {m(FormInput, {
                                placeholder: "Enter your password here...",
                                required: true,
                                type: "password",
                            })}
                            <div>
                                {m(FormInput, {
                                    placeholder: "Nested pass..",
                                    required: true,
                                    type: "password",
                                })}
                            </div>
                            <div>
                                <div>
                                    <input class="vp:input vp:join-item" placeholder="Search" />
                                </div>
                            </div>
                            <select class="vp:select vp:join-item">
                                <option disabled selected>
                                    Filter
                                </option>
                                <option>Sci-fi</option>
                                <option>Drama</option>
                                <option>Action</option>
                            </select>
                            <div class="vp:indicator vp:w-full">
                                <span class="vp:indicator-item vp:badge vp:badge-secondary">new</span>
                                <button class="vp:btn vp:join-item vp:w-full">Search</button>
                            </div>
                        </div>
                        Combo 1
                        <div class="vp:join">
                            <div>
                                {m(FormInput, {
                                    placeholder: "Nested pass..",
                                    required: true,
                                    type: "password",
                                    title: "Combo 1",
                                })}
                            </div>
                            {m(FormInput, {
                                placeholder: "Enter your password here...",
                                required: true,
                                type: "password",
                                title: "Combo 2",
                            })}
                        </div>
                        Deep 1
                        <div class="vp:join">
                            <div>
                                <div>
                                    <input type="text" class="vp:input vp:join-item" />
                                </div>
                            </div>
                            <div>
                                <input type="text" class="vp:input vp:join-item" />
                            </div>
                        </div>
                        Deep 2
                        <div class="vp:join">
                            <div>
                                <label class="vp:input vp:join-item">
                                    <input type="text" />
                                </label>
                            </div>
                            <div>
                                <label class="vp:input vp:join-item">
                                    <input type="text" />
                                </label>
                            </div>
                        </div>
                    </div>
                </section>,
            ),
    };
};
