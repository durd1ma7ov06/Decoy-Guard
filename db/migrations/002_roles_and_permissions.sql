-- 002_roles_and_permissions.sql: Least-privilege runtime role setup
-- Note: Initialize-Database.ps1 sets the runtime password from .env outside Git.

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'app_runtime') THEN
        CREATE ROLE app_runtime NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT;
    END IF;
END
$$;

REVOKE ALL ON ALL TABLES IN SCHEMA public FROM PUBLIC;

GRANT USAGE ON SCHEMA public TO app_runtime;

-- Read-only catalog and migration metadata
GRANT SELECT ON TABLE schema_migrations TO app_runtime;
GRANT SELECT ON TABLE app_users TO app_runtime;
GRANT SELECT ON TABLE documents TO app_runtime;

-- Session and file decoy state management
GRANT SELECT, INSERT, UPDATE ON TABLE user_sessions TO app_runtime;
GRANT SELECT, INSERT, UPDATE ON TABLE file_monitors TO app_runtime;
GRANT SELECT, INSERT, UPDATE ON TABLE file_decoys TO app_runtime;

-- Append-only audit log: runtime may SELECT and INSERT, never UPDATE or DELETE
GRANT SELECT, INSERT ON TABLE audit_events TO app_runtime;

-- Alerts: runtime may create and acknowledge alerts, never DELETE
GRANT SELECT, INSERT, UPDATE ON TABLE alerts TO app_runtime;

