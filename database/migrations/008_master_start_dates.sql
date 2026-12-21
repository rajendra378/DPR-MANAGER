-- Apply after migration 007. Existing master records keep a NULL start date until reviewed.
BEGIN;
ALTER TABLE companies ADD COLUMN start_date DATE;
ALTER TABLE machines ADD COLUMN start_date DATE;
COMMIT;
