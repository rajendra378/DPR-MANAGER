-- Apply after migration 004. Existing location IDs remain valid; new DPR entries may use free-text locations.
BEGIN;
ALTER TABLE work_entry_locations ADD COLUMN location_text VARCHAR(200);
ALTER TABLE work_entry_locations ADD COLUMN end_location_text VARCHAR(200);
ALTER TABLE work_entry_locations ALTER COLUMN location_id DROP NOT NULL;
ALTER TABLE work_entry_locations ADD CONSTRAINT ck_work_location_text_required
    CHECK (location_id IS NOT NULL OR NULLIF(BTRIM(location_text), '') IS NOT NULL);
ALTER TABLE work_entry_locations ADD CONSTRAINT ck_work_end_location_text_valid
    CHECK (end_location_text IS NULL OR NULLIF(BTRIM(end_location_text), '') IS NOT NULL);
COMMENT ON COLUMN work_entry_locations.location_text IS 'Dynamic location entered on the DPR when no master location is registered.';
COMMENT ON COLUMN work_entry_locations.end_location_text IS 'Optional dynamic second endpoint for section work.';
COMMIT;
