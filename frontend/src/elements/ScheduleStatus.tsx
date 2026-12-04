/**
 * Schedule Status: an item's saved schedules read-only, the same way everywhere (connections, dashboards, quality
 * reports, jobs). One schedule reads "Every day at 6:00 AM" / "Paused · Every day at 6:00 AM"; several read
 * "2 schedules · 1 paused" with each listed below. Each has a one-click Pause / Resume that saves only its paused flag
 * (the cron and zone stay as they are).
 */

import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import {
    describeSchedule,
    isPaused,
    primarySchedule,
    readSchedules,
    summarizeSchedules,
    withPaused,
    type ScheduleItem,
    type StoredSchedule,
} from "@core/schedule";

type Scheduled = { schedule?: StoredSchedule | null; schedules?: Array<StoredSchedule & { id?: string }> | null };

interface ScheduleStatus {
    /** the item (or anything with `schedule` / `schedules`); updated in place after a save */
    item?: Scheduled | null;
    /** saves the whole list with one flag flipped; without it the schedules are only shown */
    save?: (schedules: Array<ScheduleItem>) => Promise<unknown>;
    onSaved?: (schedules: Array<ScheduleItem>) => void;
}

export const ScheduleStatus: m.ClosureComponent<ScheduleStatus> = () => {
    let busy = "";
    return {
        view: ({ attrs: { item, save, onSaved } }) => {
            const list = readSchedules(item);
            const toggle = (target: ScheduleItem) => (event: Event) => {
                event.stopPropagation();
                const next = list.map((s) => (s.id == target.id ? (withPaused(s, !isPaused(s)) as ScheduleItem) : s));
                const nowPaused = isPaused(next.find((s) => s.id == target.id));
                busy = target.id;
                save!(next)
                    .then(() => {
                        item!.schedules = next;
                        item!.schedule = primarySchedule(next);
                        $U.toast.open({ type: "success", message: nowPaused ? $L.l5951 : $L.l5952 });
                        onSaved?.(next);
                    })
                    .catch((e: any) => $U.toast.open({ type: "error", message: e?.response?.message ?? $L.l5953 }))
                    .finally(() => ((busy = ""), m.redraw()));
            };
            const line = (s: ScheduleItem, text: string) => (
                <span data-schedule-line data-paused={isPaused(s)}>
                    <span>{text}</span>
                    {save && (
                        <button
                            type="button"
                            class="vp:btn vp:btn-ghost vp:btn-xs"
                            data-schedule-toggle
                            disabled={!!busy}
                            title={isPaused(s) ? $L.l5955 : $L.l5954}
                            onclick={toggle(s)}
                        >
                            <i class={isPaused(s) ? $A.icons.ui.play : $A.icons.ui.pauseCircle} />
                            {isPaused(s) ? $L.l5320 : $L.l5319}
                        </button>
                    )}
                </span>
            );
            if (!list.length) return <span data-schedule-line>{$L.l1680}</span>;
            if (list.length == 1) return line(list[0]!, describeSchedule(list[0]));
            return (
                <span data-schedule-lines>
                    <b>{summarizeSchedules(list)}</b>
                    {list.map((s) => line(s, describeSchedule(s)))}
                </span>
            );
        },
    };
};
