-- 001_schema.sql: Core schema for DecoyGuard (PostgreSQL 18)

CREATE TABLE IF NOT EXISTS schema_migrations (
    version     TEXT PRIMARY KEY,
    applied_at  TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS app_users (
    id            UUID PRIMARY KEY,
    username      TEXT NOT NULL UNIQUE,
    password_hash TEXT NOT NULL,
    role          TEXT NOT NULL CHECK (role IN ('Employee', 'Auditor', 'Operator')),
    is_active     BOOLEAN NOT NULL DEFAULT TRUE,
    created_at    TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS user_sessions (
    id          UUID PRIMARY KEY,
    user_id     UUID NOT NULL REFERENCES app_users(id) ON DELETE CASCADE,
    token_hash  TEXT NOT NULL UNIQUE,
    expires_at  TIMESTAMPTZ NOT NULL,
    revoked_at  TIMESTAMPTZ NULL,
    created_at  TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS documents (
    id             UUID PRIMARY KEY,
    title          TEXT NOT NULL,
    body           TEXT NOT NULL,
    classification TEXT NOT NULL CHECK (classification IN ('Public', 'Internal', 'Confidential', 'Honeytoken')),
    is_honeytoken  BOOLEAN NOT NULL DEFAULT FALSE,
    created_at     TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS file_monitors (
    id         UUID PRIMARY KEY,
    name       TEXT NOT NULL,
    root_path  TEXT NOT NULL UNIQUE,
    is_active  BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS file_decoys (
    id             UUID PRIMARY KEY,
    monitor_id     UUID NOT NULL REFERENCES file_monitors(id) ON DELETE CASCADE,
    relative_path  TEXT NOT NULL,
    initial_sha256 TEXT NOT NULL,
    is_active      BOOLEAN NOT NULL DEFAULT TRUE,
    created_at     TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_file_decoys_monitor_path UNIQUE (monitor_id, relative_path)
);

CREATE TABLE IF NOT EXISTS audit_events (
    id              UUID PRIMARY KEY,
    source_event_id TEXT NOT NULL,
    source          TEXT NOT NULL CHECK (source IN ('Honeytoken', 'FileDecoy', 'Auth', 'System')),
    event_type      TEXT NOT NULL,
    outcome         TEXT NOT NULL CHECK (outcome IN ('Allowed', 'Denied', 'Alert', 'Error', 'Info')),
    actor_id        TEXT NOT NULL,
    target_id       UUID NULL,
    observed_at     TIMESTAMPTZ NOT NULL,
    received_at     TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    details         JSONB NOT NULL DEFAULT '{}'::jsonb,
    CONSTRAINT uq_audit_events_source_event UNIQUE (source, source_event_id)
);

CREATE TABLE IF NOT EXISTS alerts (
    id              UUID PRIMARY KEY,
    audit_event_id  UUID NOT NULL UNIQUE REFERENCES audit_events(id) ON DELETE RESTRICT,
    severity        TEXT NOT NULL CHECK (severity IN ('Low', 'Medium', 'High', 'Critical')),
    status          TEXT NOT NULL CHECK (status IN ('New', 'Acknowledged')) DEFAULT 'New',
    created_at      TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    acknowledged_at TIMESTAMPTZ NULL,
    acknowledged_by UUID NULL REFERENCES app_users(id)
);

