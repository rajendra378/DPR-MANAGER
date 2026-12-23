-- Apply after migration 014. Makes legacy meter data nullable for the final conditional record model.
BEGIN;

ALTER TABLE vehicle_records ALTER COLUMN starting_meter DROP NOT NULL;

COMMIT;
