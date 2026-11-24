import m from "mithril";
import { $L } from "@core/locales";
import { DialogControls } from "@elements/DialogControls";

export const ErrorPanel: m.ClosureComponent<VPTypeApp.ToastAttributes> = ({ attrs }) => {
    const { data } = attrs,
        dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    //dialog._screen.size = "small";
    dialog._screen.controls = true;
    return {
        view: ({ attrs }) => (
            <article class="vp:overflow-hidden">
                <header>
                    <h3 class="vp:text-xl vp:text-error">{$L.l256}</h3>
                    {m(DialogControls, { dialog: attrs, join: true })}
                </header>
                <section class="vp:overflow-auto vp:py-4">
                    <table class="vp:table-pin-cols vp:table vp:table-sm vp:[&_tr>*]:px-5">
                        <tbody>
                            <tr>
                                <th>{$L.l107}</th>
                                <td>{String(data?.time)}</td>
                            </tr>
                            <tr>
                                <th>{$L.l109}</th>
                                <td>
                                    <b>{data?.method || "GET"}</b>
                                </td>
                            </tr>
                            <tr>
                                <th>{$L.l693}</th>
                                <td>
                                    <b>{data?.code}</b>
                                </td>
                            </tr>
                            <tr>
                                <th>{$L.l108}</th>
                                <td class="vp:text-info">{data?.path}</td>
                            </tr>
                            <tr>
                                <th>{$L.l136}</th>
                                <td>
                                    <pre class="vp:text-success">{data?.params}</pre>
                                </td>
                            </tr>
                            <tr>
                                <th>{$L.l111}</th>
                                <td>
                                    <pre class="vp:text-error">{data?.response}</pre>
                                </td>
                            </tr>
                            <tr>
                                <th>{$L.l110}</th>
                                <td>
                                    <pre class="vp:text-warning">{data?.request}</pre>
                                </td>
                            </tr>
                        </tbody>
                    </table>
                </section>
            </article>
        ),
    };
};
