-- Apply once after migrations 001 and 002. Existing work entries/readings remain intact.
BEGIN;
ALTER TABLE machine_shift_summaries DROP CONSTRAINT machine_shift_summaries_shift_check;
ALTER TABLE machine_shift_summaries ADD CHECK (shift IN ('MORNING','NIGHT','DAILY'));
ALTER TABLE machine_shift_summaries ALTER COLUMN working_day DROP NOT NULL;
ALTER TABLE machine_shift_summaries DROP CONSTRAINT machine_shift_summaries_working_day_check;
ALTER TABLE machine_shift_summaries ADD CHECK (working_day IN (0,0.5,1) OR (shift='DAILY' AND working_day IN (1.5,2)));
ALTER TABLE machine_shift_summaries ALTER COLUMN total_trips DROP NOT NULL;
ALTER TABLE machine_daily_summaries ALTER COLUMN derived_total_working_day DROP NOT NULL;
ALTER TABLE company_work_entries ALTER COLUMN company_id DROP NOT NULL;
ALTER TABLE company_work_entries ALTER COLUMN location_id DROP NOT NULL;
ALTER TABLE company_work_entries ALTER COLUMN work_description DROP NOT NULL;
ALTER TABLE company_work_entries ALTER COLUMN starting_reading DROP NOT NULL;
ALTER TABLE company_work_entries ALTER COLUMN closing_reading DROP NOT NULL;
ALTER TABLE company_work_entries ADD COLUMN work_status VARCHAR(20) NOT NULL DEFAULT 'WORKING'
    CHECK(work_status IN ('WORKING','BREAKDOWN','NO_WORK'));
ALTER TABLE company_work_entries ADD CONSTRAINT ck_reading_pair CHECK ((starting_reading IS NULL) = (closing_reading IS NULL));
ALTER TABLE company_work_entries ADD CONSTRAINT ck_work_readings CHECK (
    (work_status='WORKING' AND starting_reading IS NOT NULL AND closing_reading IS NOT NULL)
    OR (work_status <> 'WORKING' AND (starting_reading IS NULL OR starting_reading=closing_reading)));
CREATE TABLE work_entry_locations (
    work_location_id BIGSERIAL PRIMARY KEY,
    entry_id BIGINT NOT NULL REFERENCES company_work_entries(entry_id) ON DELETE CASCADE,
    location_id BIGINT NOT NULL REFERENCES locations(location_id),
    end_location_id BIGINT REFERENCES locations(location_id),
    side VARCHAR(10) CHECK(side IN ('LHS','RHS','BOTH')),
    shift VARCHAR(10) CHECK(shift IN ('MORNING','NIGHT')),
    CHECK(end_location_id IS NULL OR end_location_id <> location_id)
);
CREATE INDEX idx_work_entry_locations_entry ON work_entry_locations(entry_id);
INSERT INTO work_entry_locations(entry_id,location_id,end_location_id,side)
SELECT e.entry_id,e.location_id,e.end_location_id,CASE WHEN l.side IN ('LHS','RHS','BOTH') THEN l.side END
FROM company_work_entries e JOIN locations l USING(location_id);
CREATE TABLE work_entry_allocations (
    allocation_id BIGSERIAL PRIMARY KEY,
    entry_id BIGINT NOT NULL REFERENCES company_work_entries(entry_id) ON DELETE CASCADE,
    company_id BIGINT NOT NULL REFERENCES companies(company_id),
    quantity NUMERIC(14,3) NOT NULL CHECK(quantity>=0),
    trips INTEGER CHECK(trips>=0),
    shift VARCHAR(10) CHECK(shift IN ('MORNING','NIGHT')),
    remarks TEXT
);
CREATE INDEX idx_work_entry_allocations_entry ON work_entry_allocations(entry_id);
-- NULL means the source did not identify a diesel shift, not another shift.
ALTER TABLE diesel_issues ALTER COLUMN shift DROP NOT NULL;
CREATE OR REPLACE FUNCTION update_diesel_daily_total() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP <> 'INSERT' THEN
        UPDATE diesel_daily_totals SET total_litres=total_litres-OLD.quantity_litres WHERE issue_date=OLD.issue_date;
    END IF;
    IF TG_OP <> 'DELETE' THEN
        INSERT INTO diesel_daily_totals(issue_date,total_litres) VALUES(NEW.issue_date,NEW.quantity_litres)
        ON CONFLICT(issue_date) DO UPDATE SET total_litres=diesel_daily_totals.total_litres+EXCLUDED.total_litres;
    END IF;
    RETURN NULL;
END $$;
COMMIT;
