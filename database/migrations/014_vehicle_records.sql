-- Apply after migration 013. Adds flexible maintenance and rental-usage records without changing existing contracts.
BEGIN;

CREATE TABLE IF NOT EXISTS vehicle_records (
    vehicle_record_id BIGSERIAL PRIMARY KEY,
    record_type VARCHAR(20) NOT NULL CHECK (record_type IN ('MAINTENANCE','RENTAL_USAGE')),
    machine_id BIGINT NOT NULL REFERENCES machines(machine_id),
    hire_contract_id BIGINT REFERENCES hire_contracts(contract_id) ON DELETE SET NULL,
    start_date DATE NOT NULL,
    end_date DATE,
    starting_meter NUMERIC(14,3) NOT NULL CHECK (starting_meter >= 0),
    ending_meter NUMERIC(14,3) CHECK (ending_meter >= 0),
    rental_amount NUMERIC(14,2) CHECK (rental_amount >= 0),
    diesel_quantity NUMERIC(14,3) CHECK (diesel_quantity >= 0),
    diesel_rate NUMERIC(14,2) CHECK (diesel_rate >= 0),
    diesel_cost NUMERIC(14,2) CHECK (diesel_cost >= 0),
    maintenance_type VARCHAR(100),
    issue_description VARCHAR(500),
    work_performed VARCHAR(500),
    parts_cost NUMERIC(14,2) CHECK (parts_cost >= 0),
    labour_cost NUMERIC(14,2) CHECK (labour_cost >= 0),
    workshop VARCHAR(200),
    next_service_date DATE,
    notes TEXT,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CHECK (end_date IS NULL OR end_date >= start_date),
    CHECK (ending_meter IS NULL OR ending_meter >= starting_meter)
);
CREATE INDEX IF NOT EXISTS idx_vehicle_records_machine ON vehicle_records(machine_id);
CREATE INDEX IF NOT EXISTS idx_vehicle_records_start_date ON vehicle_records(start_date);
CREATE INDEX IF NOT EXISTS idx_vehicle_records_type ON vehicle_records(record_type);
CREATE INDEX IF NOT EXISTS idx_vehicle_records_active_rental ON vehicle_records(machine_id) WHERE record_type='RENTAL_USAGE' AND end_date IS NULL;

COMMIT;
