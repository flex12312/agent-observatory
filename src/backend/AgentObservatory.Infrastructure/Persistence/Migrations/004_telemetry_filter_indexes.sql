BEGIN;

-- Equality filters followed by the same keyset order used by history queries.
CREATE INDEX ix_telemetry_events_run_type
    ON telemetry_events (project_id, run_id, (payload->>'type'), occurred_at, event_id);

CREATE INDEX ix_telemetry_events_run_status
    ON telemetry_events (project_id, run_id, (payload->>'status'), occurred_at, event_id);

COMMIT;
