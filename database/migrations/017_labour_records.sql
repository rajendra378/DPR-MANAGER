-- Apply after migration 016. Adds isolated labour attendance and cost records.
BEGIN;

CREATE TABLE IF NOT EXISTS labour_records (
    labour_record_id BIGSERIAL PRIMARY KEY,
    project_id BIGINT NOT NULL REFERENCES projects(project_id),
    person_id BIGINT REFERENCES persons(person_id),
    labour_date DATE NOT NULL,
    labour_category VARCHAR(100),
    attendance_status VARCHAR(20) NOT NULL CHECK (attendance_status IN ('PRESENT','HALF_DAY','ABSENT')),
    quantity NUMERIC(14,3) NOT NULL CHECK (quantity >= 0),
    unit VARCHAR(10) NOT NULL CHECK (unit IN ('DAY','HOUR')),
    rate NUMERIC(14,2) NOT NULL CHECK (rate >= 0),
    total_amount NUMERIC(14,2) NOT NULL CHECK (total_amount >= 0),
    payment_status VARCHAR(20) NOT NULL CHECK (payment_status IN ('UNPAID','PARTIALLY_PAID','PAID')),
    notes TEXT,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CHECK (person_id IS NOT NULL OR NULLIF(BTRIM(labour_category), '') IS NOT NULL),
    CHECK ((attendance_status = 'ABSENT' AND quantity = 0) OR (attendance_status <> 'ABSENT' AND quantity > 0)),
    CHECK (total_amount = ROUND(quantity * rate, 2))
);
CREATE INDEX IF NOT EXISTS idx_labour_records_project ON labour_records(project_id);
CREATE INDEX IF NOT EXISTS idx_labour_records_person ON labour_records(person_id);
CREATE INDEX IF NOT EXISTS idx_labour_records_date ON labour_records(labour_date);
CREATE INDEX IF NOT EXISTS idx_labour_records_payment_status ON labour_records(payment_status);

COMMIT;
