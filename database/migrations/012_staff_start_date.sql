-- Apply after migration 011. Adds an optional starting date to staff records.
BEGIN;

ALTER TABLE persons ADD COLUMN IF NOT EXISTS start_date DATE;

COMMIT;
