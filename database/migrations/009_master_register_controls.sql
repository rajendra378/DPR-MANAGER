-- Apply after migration 008. Locations gain safe deactivation for Setup management.
BEGIN;
ALTER TABLE locations ADD COLUMN active BOOLEAN NOT NULL DEFAULT TRUE;
CREATE INDEX idx_locations_active ON locations(active);
COMMIT;
