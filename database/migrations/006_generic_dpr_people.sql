-- Apply after migration 005. Existing engineer/supervisor values remain available as legacy data.
BEGIN;
ALTER TABLE machine_shift_summaries ADD COLUMN person_id BIGINT REFERENCES persons(person_id);
CREATE INDEX idx_machine_shift_person ON machine_shift_summaries(person_id);
COMMIT;
