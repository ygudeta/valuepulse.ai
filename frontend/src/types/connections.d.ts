declare global {
    namespace VPTypeConnections {
        type ConnectionLight = VPTypeEntities.Basic & {
            status: VPTypeEntities.Status;
            platform: VPTypeEnums.PlatformProfile;
            auth: {
                method: string;
                label: string;
            };
            [key: string]: any;
        };

        type ConnectionFull = VPTypeConnections.ConnectionLight & {
            created: VPTypeApp.DateTime;
            owner: VPTypeUsers.UserLight;
            schedule?: VPTypeJobs.Schedule;
            /** every refresh schedule, each with its own paused flag */
            schedules?: Array<VPTypeJobs.Schedule> | null;
            resource: {
                /** Keyed parameters with corresponding values */
                [parameter: string]: string | number;
            };
            auth: {
                method: string;
                label: string;
                /** Keyed parameters with corresponding values */
                credentials: {
                    [parameter: string]: string;
                };
            };
        };
    }
}
export {};
