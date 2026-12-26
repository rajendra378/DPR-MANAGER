-- Apply after migration 021. Allows transfer records for generic parties without calculating settlement yet.
BEGIN;

ALTER TABLE reimbursement_transfers
    ALTER COLUMN person_id DROP NOT NULL,
    ADD COLUMN IF NOT EXISTS party_id BIGINT REFERENCES reimbursement_parties(party_id) ON DELETE RESTRICT,
    ADD COLUMN IF NOT EXISTS transaction_number VARCHAR(200);

UPDATE reimbursement_transfers t
SET party_id=p.party_id
FROM reimbursement_parties p
WHERE t.party_id IS NULL AND t.person_id IS NOT NULL AND p.person_id=t.person_id;

ALTER TABLE reimbursement_transfers
    DROP CONSTRAINT IF EXISTS reimbursement_transfers_payment_mode_check;
ALTER TABLE reimbursement_transfers
    ADD CONSTRAINT reimbursement_transfers_payment_mode_check CHECK (payment_mode IN ('BANK_TRANSFER','NEFT','RTGS','UPI','CASH','CHECK','IMPS','OTHER'));
ALTER TABLE reimbursement_transfers
    DROP CONSTRAINT IF EXISTS reimbursement_transfers_party_required;
ALTER TABLE reimbursement_transfers
    ADD CONSTRAINT reimbursement_transfers_party_required CHECK (person_id IS NOT NULL OR party_id IS NOT NULL);

CREATE INDEX IF NOT EXISTS idx_reimbursement_transfers_party ON reimbursement_transfers(party_id);

COMMIT;
