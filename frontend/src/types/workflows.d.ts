declare global {
    namespace VPTypeWorkflows {
        type WorkflowStatus = "pending" | "approved" | "expired" | "rejected" | "escalated";

        type WorkflowLight = {
            id?: string;
            status: VPTypeWorkflows.WorkflowStatus;
            owner: VPTypeUsers.UserLight;
            created: VPTypeApp.DateTime;
            product: VPTypeProducts.CompoundLight;
            /** Reason for the request */
            initiative: string;
            /** Purpose of the request */
            justification: string;
            permissions?: Array<{
                key: string;
                label: string;
            }>;
        };

        type WorkflowFull = VPTypeWorkflows.WorkflowLight & {
            /** ROI and Cost-Efficiency Metrics */
            roi: {
                time: {
                    unit: VPTypeEnums.TimeInterval;
                    value: number;
                };
                money: {
                    unit: VPTypeEnums.Currency;
                    value: number;
                };
            };
            /** Time savings (labour hours) */
            saving: {
                time: {
                    unit: VPTypeEnums.TimeDuration;
                    value: number;
                };
                frequency: VPTypeEnums.TimeInterval;
                people: number;
            };
            /** Case studies or benchmarks(outcome) */
            efficacy: string;
            /** Escalated hours beyond SLA */
            escalated: number;
            /** Approval record, if any */
            approval?: VPTypeEntities.Operation & {
                /** Product access deadline */
                expiry?: VPTypeApp.DateTime;
            };
            /** Rejection record, if any */
            rejection?: VPTypeEntities.Operation;
        };
    }
}
export {};
