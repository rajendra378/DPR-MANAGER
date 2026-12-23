-- Apply after migration 010. Adds free-form staff roles and optional staff identity/bank documents.
BEGIN;

ALTER TABLE persons DROP CONSTRAINT IF EXISTS persons_role_check;
ALTER TABLE persons ALTER COLUMN role TYPE VARCHAR(100);
ALTER TABLE persons ADD COLUMN IF NOT EXISTS aadhaar_number VARCHAR(50);
ALTER TABLE persons ADD COLUMN IF NOT EXISTS bank_account_number VARCHAR(50);
ALTER TABLE persons ADD COLUMN IF NOT EXISTS bank_ifsc_code VARCHAR(20);
ALTER TABLE persons ADD COLUMN IF NOT EXISTS pan_card_number VARCHAR(50);

CREATE TABLE IF NOT EXISTS person_documents (
    document_id BIGSERIAL PRIMARY KEY,
    person_id BIGINT NOT NULL REFERENCES persons(person_id) ON DELETE CASCADE,
    document_type VARCHAR(20) NOT NULL CHECK (document_type IN ('AADHAAR', 'BANK', 'PAN')),
    file_name VARCHAR(255) NOT NULL,
    content_type VARCHAR(100) NOT NULL,
    file_size BIGINT NOT NULL CHECK (file_size > 0 AND file_size <= 10000000),
    image_data BYTEA NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    UNIQUE (person_id, document_type)
);
CREATE INDEX IF NOT EXISTS idx_person_documents_person ON person_documents(person_id, document_type);

COMMIT;
