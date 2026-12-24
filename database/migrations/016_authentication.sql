-- Apply after migration 015. Adds secure authenticated sessions and security audit events.
-- Legacy recording identities with password_hash='!LOGIN_DISABLED' are preserved and remain non-login identities.
BEGIN;

ALTER TABLE users ADD COLUMN IF NOT EXISTS email VARCHAR(254);
ALTER TABLE users DROP CONSTRAINT IF EXISTS users_role_check;
ALTER TABLE users ADD CONSTRAINT users_role_check CHECK (role IN ('ADMIN','MANAGER','RECORDER','VIEWER','ENGINEER','SUPERVISOR','OPERATOR'));
CREATE UNIQUE INDEX IF NOT EXISTS ux_users_email_lower ON users(LOWER(email)) WHERE email IS NOT NULL;

CREATE TABLE IF NOT EXISTS user_sessions (
    session_id UUID PRIMARY KEY,
    user_id BIGINT NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    token_hash BYTEA NOT NULL UNIQUE,
    expires_at TIMESTAMPTZ NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    last_seen_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    revoked_at TIMESTAMPTZ
);
CREATE INDEX IF NOT EXISTS idx_user_sessions_user ON user_sessions(user_id, expires_at);
CREATE INDEX IF NOT EXISTS idx_user_sessions_expiry ON user_sessions(expires_at) WHERE revoked_at IS NULL;

CREATE TABLE IF NOT EXISTS security_audit_log (
    security_audit_id BIGSERIAL PRIMARY KEY,
    actor_user_id BIGINT REFERENCES users(user_id) ON DELETE SET NULL,
    target_user_id BIGINT REFERENCES users(user_id) ON DELETE SET NULL,
    action VARCHAR(80) NOT NULL CHECK (action IN (
        'LOGIN_SUCCESS','LOGIN_FAILURE','LOGOUT','SESSION_EXPIRED',
        'FIRST_ADMIN_CREATED','ADDITIONAL_ADMIN_CREATED','USER_CREATED',
        'ROLE_CHANGED','USER_ACTIVATED','USER_DEACTIVATED','PASSWORD_RESET',
        'SENSITIVE_STAFF_DOCUMENT_ACCESS'
    )),
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS idx_security_audit_actor ON security_audit_log(actor_user_id, created_at);
CREATE INDEX IF NOT EXISTS idx_security_audit_target ON security_audit_log(target_user_id, created_at);

COMMIT;
