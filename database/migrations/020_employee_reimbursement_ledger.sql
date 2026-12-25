-- Apply after migration 019. Adds employee links, reimbursement transfers and protected attachments.
BEGIN;

ALTER TABLE expenses
    ADD COLUMN IF NOT EXISTS paid_by_person_id BIGINT REFERENCES persons(person_id) ON DELETE SET NULL;

CREATE INDEX IF NOT EXISTS idx_expenses_paid_by_person ON expenses(paid_by_person_id);

CREATE TABLE IF NOT EXISTS reimbursement_transfers (
    transfer_id BIGSERIAL PRIMARY KEY,
    person_id BIGINT NOT NULL REFERENCES persons(person_id) ON DELETE RESTRICT,
    project_id BIGINT REFERENCES projects(project_id) ON DELETE SET NULL,
    transfer_date DATE NOT NULL,
    amount NUMERIC(14,2) NOT NULL CHECK (amount > 0),
    payment_mode VARCHAR(30) NOT NULL CHECK (payment_mode IN ('BANK_TRANSFER','NEFT','RTGS','UPI','CASH','OTHER')),
    transaction_details VARCHAR(500),
    notes TEXT,
    created_by BIGINT NOT NULL REFERENCES users(user_id) ON DELETE RESTRICT,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_reimbursement_transfers_person ON reimbursement_transfers(person_id);
CREATE INDEX IF NOT EXISTS idx_reimbursement_transfers_project ON reimbursement_transfers(project_id);
CREATE INDEX IF NOT EXISTS idx_reimbursement_transfers_date ON reimbursement_transfers(transfer_date);

CREATE TABLE IF NOT EXISTS reimbursement_attachments (
    attachment_id BIGSERIAL PRIMARY KEY,
    expense_id BIGINT REFERENCES expenses(expense_id) ON DELETE CASCADE,
    transfer_id BIGINT REFERENCES reimbursement_transfers(transfer_id) ON DELETE CASCADE,
    original_file_name VARCHAR(255) NOT NULL,
    storage_key UUID NOT NULL UNIQUE,
    content_type VARCHAR(100) NOT NULL CHECK (content_type IN (
        'image/jpeg', 'image/png', 'image/webp', 'application/pdf',
        'application/msword',
        'application/vnd.openxmlformats-officedocument.wordprocessingml.document'
    )),
    file_size BIGINT NOT NULL CHECK (file_size > 0 AND file_size <= 10000000),
    file_data BYTEA NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CHECK ((expense_id IS NOT NULL AND transfer_id IS NULL) OR (expense_id IS NULL AND transfer_id IS NOT NULL))
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_reimbursement_attachments_expense
    ON reimbursement_attachments(expense_id) WHERE expense_id IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS uq_reimbursement_attachments_transfer
    ON reimbursement_attachments(transfer_id) WHERE transfer_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS idx_reimbursement_attachments_expense ON reimbursement_attachments(expense_id);
CREATE INDEX IF NOT EXISTS idx_reimbursement_attachments_transfer ON reimbursement_attachments(transfer_id);

COMMIT;
