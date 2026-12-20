-- Apply after migrations 001, 002 and 003.
-- Existing diesel issues remain manual; existing DPRs receive no guessed vehicle fuel.
BEGIN;
ALTER TABLE diesel_issues ADD COLUMN source VARCHAR(20) NOT NULL DEFAULT 'MANUAL';
ALTER TABLE diesel_issues ADD COLUMN dpr_report_id BIGINT REFERENCES daily_reports(report_id) ON DELETE CASCADE;
ALTER TABLE diesel_issues ADD CONSTRAINT ck_diesel_issue_source
    CHECK ((source = 'DPR' AND dpr_report_id IS NOT NULL) OR (source = 'MANUAL' AND dpr_report_id IS NULL));
CREATE UNIQUE INDEX uq_diesel_issue_dpr_vehicle_shift
    ON diesel_issues(dpr_report_id, machine_id, shift) WHERE dpr_report_id IS NOT NULL;
CREATE TABLE vehicle_daily_diesel (
    report_id BIGINT NOT NULL REFERENCES daily_reports(report_id) ON DELETE CASCADE,
    machine_id BIGINT NOT NULL REFERENCES machines(machine_id),
    report_date DATE NOT NULL,
    morning_litres NUMERIC(14, 3) CHECK (morning_litres >= 0),
    night_litres NUMERIC(14, 3) CHECK (night_litres >= 0),
    total_litres NUMERIC(14, 3) GENERATED ALWAYS AS (COALESCE(morning_litres, 0) + COALESCE(night_litres, 0)) STORED,
    PRIMARY KEY (report_id, machine_id),
    FOREIGN KEY (report_id, report_date) REFERENCES daily_reports(report_id, report_date),
    CHECK (morning_litres IS NOT NULL OR night_litres IS NOT NULL)
);
CREATE INDEX idx_vehicle_daily_diesel_date ON vehicle_daily_diesel(report_date);
COMMIT;
