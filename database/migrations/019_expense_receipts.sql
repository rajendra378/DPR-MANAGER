-- Apply after migration 018. Adds one optional, replaceable receipt per expense.
-- File bytes remain in the database and are only exposed through an authorized API endpoint.
BEGIN;

CREATE TABLE IF NOT EXISTS expense_receipts (
    receipt_id BIGSERIAL PRIMARY KEY,
    expense_id BIGINT NOT NULL UNIQUE REFERENCES expenses(expense_id) ON DELETE CASCADE,
    original_file_name VARCHAR(255) NOT NULL,
    storage_key UUID NOT NULL UNIQUE,
    content_type VARCHAR(100) NOT NULL CHECK (content_type IN ('image/jpeg', 'image/png', 'image/webp', 'image/gif', 'application/pdf')),
    file_size BIGINT NOT NULL CHECK (file_size > 0 AND file_size <= 10000000),
    file_data BYTEA NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_expense_receipts_expense ON expense_receipts(expense_id);

COMMIT;
