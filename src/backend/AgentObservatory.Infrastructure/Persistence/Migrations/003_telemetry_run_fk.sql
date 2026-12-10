BEGIN;

-- Include any telemetry received between migrations 002 and 003.
LOCK TABLE telemetry_events IN SHARE ROW EXCLUSIVE MODE;

INSERT INTO projects (id, name, created_at)
SELECT project_id, 'Project ' || project_id::text, min(received_at)
FROM telemetry_events
GROUP BY project_id
ON CONFLICT (id) DO NOTHING;

WITH bounds AS (
    SELECT project_id, run_id, min(occurred_at) AS started_at
    FROM telemetry_events GROUP BY project_id, run_id
), finished AS (
    SELECT DISTINCT ON (project_id, run_id) project_id, run_id,
           occurred_at, payload->>'status' AS status
    FROM telemetry_events
    WHERE payload->>'type' = 'runFinished'
      AND payload->>'status' IN ('succeeded', 'failed', 'cancelled')
    ORDER BY project_id, run_id, occurred_at DESC, event_id DESC
)
INSERT INTO runs (project_id, id, status, started_at, finished_at)
SELECT b.project_id, b.run_id,
       CASE f.status WHEN 'succeeded' THEN 'Succeeded' WHEN 'failed' THEN 'Failed'
           WHEN 'cancelled' THEN 'Cancelled' ELSE 'Running' END,
       b.started_at, f.occurred_at
FROM bounds b
LEFT JOIN finished f ON f.project_id = b.project_id AND f.run_id = b.run_id
ON CONFLICT (project_id, id) DO NOTHING;

ALTER TABLE telemetry_events
    ADD CONSTRAINT fk_telemetry_events_runs
    FOREIGN KEY (project_id, run_id) REFERENCES runs (project_id, id);

COMMIT;
