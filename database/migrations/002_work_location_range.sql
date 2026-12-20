-- Apply after 001_vehicle_ownership_diesel.sql. Existing work remains at one point.
BEGIN;
ALTER TABLE company_work_entries ADD COLUMN end_location_id BIGINT REFERENCES locations(location_id);
ALTER TABLE company_work_entries ADD CONSTRAINT ck_work_location_endpoints
    CHECK (end_location_id IS NULL OR end_location_id <> location_id);
COMMENT ON COLUMN company_work_entries.location_id IS 'Single work point, or first endpoint when end_location_id is present.';
COMMENT ON COLUMN company_work_entries.end_location_id IS 'Optional second endpoint: the vehicle worked between these locations, in either direction.';
COMMIT;
