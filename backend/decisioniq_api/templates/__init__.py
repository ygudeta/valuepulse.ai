"""Registered DecisionIQ templates: id -> (spec, run)."""
from templates import aircraft_recovery, crew_recovery, shift_scheduling, supply_network

REGISTRY = {m.SPEC.id: (m.SPEC, m.run) for m in (aircraft_recovery, crew_recovery, supply_network, shift_scheduling)}
