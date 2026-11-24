/** Minimal dialog shell for record/detail components under test. */
export function mockDialog(overrides: Partial<VPTypeApp.DialogAttributes> = {}): VPTypeApp.DialogAttributes {
    return {
        _screen: { size: "medium", controls: true },
        _index: 1,
        _status: { busy: false },
        ...overrides,
    } as VPTypeApp.DialogAttributes;
}
