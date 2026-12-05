-- 003_indexes.sql: Performance indexes for paging, filtering, and lookups

CREATE INDEX IF NOT EXISTS idx_audit_events_received_at
    ON audit_events (received_at DESC);

CREATE INDEX IF NOT EXISTS idx_audit_events_source_received_at
    ON audit_events (source, received_at DESC);

CREATE INDEX IF NOT EXISTS idx_audit_events_actor_id
    ON audit_events (actor_id);

CREATE INDEX IF NOT EXISTS idx_alerts_status_created_at
    ON alerts (status, created_at DESC);

CREATE INDEX IF NOT EXISTS idx_user_sessions_token_hash
    ON user_sessions (token_hash);

CREATE INDEX IF NOT EXISTS idx_file_decoys_monitor_path
    ON file_decoys (monitor_id, relative_path);

