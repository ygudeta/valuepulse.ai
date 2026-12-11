declare global {
    namespace VPTypeJobs {
        /**
         * Cron Format
         *
         * Parts delimited by "space"
         * commas (,) for lists,
         * dashes (-) for ranges,
         * slashes (/) for steps.
         *
         * MIN: minute (0-59)
         * HOUR: hour (0-23)
         * DOM: day of the month (1-31)
         * MON: month (1-12 or JAN-DEC)
         * DOW: day of the week (0-7, where both 0 and 7 mean Sunday, or SUN-SAT)
         *
         * Examples:
         * "* * * * *":     Every minute
         * "0 * * * *":     Every hour at minute 0
         * "0 2 * * *":     Every day at 2:00 AM
         * "0 12 * * 1":    Every Monday at 12:00 PM
         * "0 0 1 1 *":     January 1st every year at midnight
         * *\/5 * * * *":   Runs every 5 minutes
         *
         * Specification nicknames:
         * (@yearly, @annually, @monthly, @weekly, @daily, @hourly)
         *
         * Humanizer:   https://github.com/bradymholt/cronstrue
         * DOTNET:      https://github.com/bradymholt/cron-expression-descriptor
         * Parser:      https://github.com/harrisiirak/cron-parser
         */
        type CronFormat = string;

        type Schedule = {
            /** which of an item's schedules ("main" for the first) */
            id?: string;
            cron: VPTypeJobs.CronFormat;
            timezone?: string;
            /**
             * Mode
             * Use specification nicknames for "simple" mode
             */
            mode: "simple" | "advanced" | "syntax";
            /** Paused: the schedule is kept but nothing runs on its own until it is resumed */
            paused?: boolean;
        };

        type Operation = VPTypeEntities.Basic & {
            //"completed"=="succeeded", "started"=="running"
            status: "queued" | "started" | "running" | "stopped" | "failed" | "completed" | "succeeded";
            created: VPTypeApp.DateTime;
            started?: VPTypeApp.DateTime;
            finished?: VPTypeApp.DateTime;
            duration?: number; //In milliseconds
        };

        type TaskCommon = VPTypeJobs.Operation & {
            job: string; //Job ID
            run: string; //Run ID
            dependencies?: Array<string>; //List of other Task IDs
            trigger?: "success" | "failure" | "completion" | "async"; //Default is "success"
            logs?: Array<{
                time: VPTypeApp.DateTime;
                message: string;
                event?: string;
            }>;
            /** Data object this step works on; absent for run-level steps (e.g. reading the catalog). */
            target?: { catalog?: string | null; schema?: string | null; table: string; label: string } | null;
            /** Pipeline step identity, used to lay tasks out as a table × step grid. */
            step?: { key: string; label: string; short?: string; order: number } | null;
            /** Plain-language failure reason (failed tasks only). */
            reason?: string | null;
        };

        type TaskConnection = VPTypeJobs.TaskCommon & {
            type: "table" | "column" | "kpi" | "profile" | "semantic";
            flag: "connection";
        };

        type TaskRepository = VPTypeJobs.TaskCommon & {
            type: "initial" | "kpi" | "quality";
            flag: "repository";
        };

        type TaskBIBoard = VPTypeJobs.TaskCommon & {
            type: "refresh";
            flag: "biboard";
        };

        type TaskCompound =
            VPTypeJobs.TaskConnection | VPTypeJobs.TaskRepository | VPTypeJobs.TaskProduct | VPTypeJobs.TaskBIBoard;

        type TaskProduct = VPTypeJobs.TaskCommon & {
            type: "relationship" | "ontology";
            flag: "product";
        };

        type RunLight = VPTypeJobs.Operation & {
            launch: "auto" | "manual";
            owner: VPTypeUsers.UserLight;
            /** Additonal fields for UI states */
            [key: string]: any;
        };

        type RunFull = VPTypeJobs.RunLight & {
            tasks: Array<
                VPTypeJobs.TaskConnection | VPTypeJobs.TaskRepository | VPTypeJobs.TaskProduct | VPTypeJobs.TaskBIBoard
            >;
        };

        type JobLight = VPTypeEntities.Basic & {
            created: VPTypeApp.DateTime;
            schedule: VPTypeJobs.Schedule;
            /** every schedule, each with its own paused flag */
            schedules?: Array<VPTypeJobs.Schedule> | null;
            owner: VPTypeUsers.UserLight;
            source: VPTypeApp.ExtendWithin<
                VPTypeEntities.Source,
                "from",
                "connection" | "repository" | "product" | "biboard"
            >;
            limits?: {
                retry?: number;
                duration?: number; //In milliseconds
            };
            counts?: {
                runs?: number;
                tasks?: number;
            };
            runs: Array<VPTypeJobs.RunLight>;
        };

        type JobFull = {
            runs: Array<VPTypeJobs.RunFull>;
        } & VPTypeJobs.JobLight;
    }
}
export {};
