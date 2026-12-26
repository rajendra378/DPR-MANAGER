-- Apply after migration 020. Adds reusable generic party identities for expense linking.
BEGIN;

CREATE TABLE IF NOT EXISTS reimbursement_parties (
    party_id BIGSERIAL PRIMARY KEY,
    person_id BIGINT REFERENCES persons(person_id) ON DELETE SET NULL,
    display_name VARCHAR(200) NOT NULL,
    party_type VARCHAR(20) NOT NULL CHECK (party_type IN ('EMPLOYEE','VENDOR_PAYEE','DYNAMIC_NAME')),
    normalized_name VARCHAR(200) NOT NULL UNIQUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS idx_reimbursement_parties_person ON reimbursement_parties(person_id);
CREATE INDEX IF NOT EXISTS idx_reimbursement_parties_type ON reimbursement_parties(party_type);

ALTER TABLE expenses
    ADD COLUMN IF NOT EXISTS ledger_party_id BIGINT REFERENCES reimbursement_parties(party_id) ON DELETE SET NULL;
CREATE INDEX IF NOT EXISTS idx_expenses_ledger_party ON expenses(ledger_party_id);

INSERT INTO reimbursement_parties(person_id,display_name,party_type,normalized_name)
SELECT DISTINCT ON (lower(regexp_replace(btrim(person_name), '\s+', ' ', 'g')))
       person_id,btrim(person_name),'EMPLOYEE',lower(regexp_replace(btrim(person_name), '\s+', ' ', 'g'))
FROM persons
WHERE btrim(person_name) <> ''
ORDER BY lower(regexp_replace(btrim(person_name), '\s+', ' ', 'g')),person_id
ON CONFLICT(normalized_name) DO UPDATE SET person_id=EXCLUDED.person_id,display_name=EXCLUDED.display_name,party_type='EMPLOYEE',updated_at=NOW();

INSERT INTO reimbursement_parties(display_name,party_type,normalized_name)
SELECT DISTINCT ON (lower(regexp_replace(btrim(e.vendor_or_payee), '\s+', ' ', 'g')))
       btrim(e.vendor_or_payee),'VENDOR_PAYEE',lower(regexp_replace(btrim(e.vendor_or_payee), '\s+', ' ', 'g'))
FROM expenses e
WHERE e.vendor_or_payee IS NOT NULL AND btrim(e.vendor_or_payee) <> ''
ORDER BY lower(regexp_replace(btrim(e.vendor_or_payee), '\s+', ' ', 'g')),e.expense_id
ON CONFLICT(normalized_name) DO NOTHING;

UPDATE expenses e
SET ledger_party_id=p.party_id
FROM reimbursement_parties p
WHERE e.ledger_party_id IS NULL
  AND ((e.paid_by_person_id IS NOT NULL AND p.person_id=e.paid_by_person_id)
    OR (e.paid_by_person_id IS NULL AND e.vendor_or_payee IS NOT NULL
        AND p.normalized_name=lower(regexp_replace(btrim(e.vendor_or_payee), '\s+', ' ', 'g'))));

COMMIT;
