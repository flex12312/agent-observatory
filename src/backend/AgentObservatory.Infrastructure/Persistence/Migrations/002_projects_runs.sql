BEGIN;

CREATE TABLE projects (
    id uuid NOT NULL,
    name varchar(200) NOT NULL,
    created_at timestamptz NOT NULL,
    CONSTRAINT pk_projects PRIMARY KEY (id)
);

CREATE TABLE runs (
    project_id uuid NOT NULL,
    id uuid NOT NULL,
    status varchar(16) NOT NULL,
    started_at timestamptz NOT NULL,
    finished_at timestamptz,
    CONSTRAINT pk_runs PRIMARY KEY (project_id, id),
    CONSTRAINT fk_runs_projects FOREIGN KEY (project_id) REFERENCES projects(id),
    CONSTRAINT ck_runs_status CHECK (status IN ('Running', 'Succeeded', 'Failed', 'Cancelled')),
    CONSTRAINT ck_runs_finished_at CHECK (
        (status = 'Running' AND finished_at IS NULL) OR
        (status <> 'Running' AND finished_at IS NOT NULL AND finished_at >= started_at)
    )
);

CREATE INDEX ix_runs_project_started ON runs (project_id, started_at, id);

INSERT INTO projects (id, name, created_at)
SELECT project_id, 'Project ' || project_id::text, min(received_at)
FROM telemetry_events
GROUP BY project_id;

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
LEFT JOIN finished f ON f.project_id = b.project_id AND f.run_id = b.run_id;

COMMIT;
