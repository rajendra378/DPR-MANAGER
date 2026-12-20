-- Run once against an existing database created with the original schema.
-- Backfill existing vehicles to Own company; review ownership after migration.
BEGIN;
INSERT INTO companies(company_name, company_type)
SELECT 'Own company', 'OWN' WHERE NOT EXISTS (SELECT 1 FROM companies WHERE company_type = 'OWN');
ALTER TABLE machines ADD COLUMN company_id BIGINT REFERENCES companies(company_id);
UPDATE machines SET company_id = (SELECT MIN(company_id) FROM companies WHERE company_type = 'OWN');
ALTER TABLE machines ALTER COLUMN company_id SET NOT NULL;
ALTER TABLE machine_daily_summaries ADD COLUMN company_id BIGINT REFERENCES companies(company_id);
UPDATE machine_daily_summaries d SET company_id = m.company_id FROM machines m WHERE m.machine_id = d.machine_id;
ALTER TABLE machine_daily_summaries ALTER COLUMN company_id SET NOT NULL;
-- Preserve historical issues without known shifts as NULL rather than guessing.
ALTER TABLE diesel_issues ADD COLUMN shift VARCHAR(10) CHECK (shift IN ('MORNING', 'NIGHT'));
UPDATE diesel_issues d SET shift = s.shift FROM machine_shift_summaries s WHERE s.summary_id = d.summary_id;
ALTER TABLE diesel_issues ADD COLUMN company_id BIGINT REFERENCES companies(company_id);
UPDATE diesel_issues d SET company_id = m.company_id FROM machines m WHERE m.machine_id = d.machine_id;
ALTER TABLE diesel_issues ALTER COLUMN company_id SET NOT NULL;
ALTER TABLE machine_shift_summaries ADD CONSTRAINT uq_shift_identity UNIQUE(summary_id, machine_id, report_date, shift);
ALTER TABLE diesel_issues ADD CONSTRAINT fk_diesel_shift FOREIGN KEY(summary_id, machine_id, issue_date, shift)
REFERENCES machine_shift_summaries(summary_id, machine_id, report_date, shift);
CREATE TABLE diesel_daily_totals (
    issue_date DATE PRIMARY KEY,
    total_litres NUMERIC(18,3) NOT NULL DEFAULT 0 CHECK(total_litres >= 0)
);
INSERT INTO diesel_daily_totals SELECT issue_date, SUM(quantity_litres) FROM diesel_issues GROUP BY issue_date;
CREATE FUNCTION update_diesel_daily_total() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP <> 'INSERT' THEN
        UPDATE diesel_daily_totals SET total_litres = total_litres - OLD.quantity_litres WHERE issue_date = OLD.issue_date;
    END IF;
    IF TG_OP <> 'DELETE' THEN
        IF NEW.shift IS NULL THEN RAISE EXCEPTION 'Shift is required for new or changed diesel issues' USING ERRCODE = '23514'; END IF;
        INSERT INTO diesel_daily_totals(issue_date,total_litres) VALUES(NEW.issue_date,NEW.quantity_litres)
        ON CONFLICT(issue_date) DO UPDATE SET total_litres = diesel_daily_totals.total_litres + EXCLUDED.total_litres;
    END IF;
    RETURN NULL;
END $$;
CREATE TRIGGER diesel_total_changed AFTER INSERT OR UPDATE OR DELETE ON diesel_issues
FOR EACH ROW EXECUTE FUNCTION update_diesel_daily_total();
CREATE INDEX idx_diesel_issues_date_shift ON diesel_issues(issue_date, shift);
CREATE INDEX idx_machines_company ON machines(company_id);
COMMIT;
