-- RoadWorks Fleet & DPR Management System
-- Initial schema for an EMPTY database, based on the approved diagram.
-- This is not an upgrade script: IF NOT EXISTS does not migrate existing tables.
-- Approval locking, audit writes and payment calculations require backend services.
-- Calculated fields are stored by backend services after validation.

BEGIN;

CREATE TABLE IF NOT EXISTS persons (
    person_id BIGSERIAL PRIMARY KEY,
    person_name VARCHAR(200) NOT NULL,
    role VARCHAR(100) NOT NULL,
    aadhaar_number VARCHAR(50),
    bank_account_number VARCHAR(50),
    bank_ifsc_code VARCHAR(20),
    pan_card_number VARCHAR(50),
    start_date DATE,
    phone VARCHAR(40),
    active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS person_documents (
    document_id BIGSERIAL PRIMARY KEY,
    person_id BIGINT NOT NULL REFERENCES persons(person_id) ON DELETE CASCADE,
    document_type VARCHAR(20) NOT NULL CHECK (document_type IN ('AADHAAR', 'BANK', 'PAN')),
    file_name VARCHAR(255) NOT NULL,
    content_type VARCHAR(100) NOT NULL,
    file_size BIGINT NOT NULL CHECK (file_size > 0 AND file_size <= 10000000),
    image_data BYTEA NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    UNIQUE (person_id, document_type)
);
CREATE INDEX IF NOT EXISTS idx_person_documents_person ON person_documents(person_id, document_type);

CREATE TABLE IF NOT EXISTS users (
    user_id BIGSERIAL PRIMARY KEY,
    person_id BIGINT REFERENCES persons(person_id),
    username VARCHAR(100) NOT NULL UNIQUE,
    email VARCHAR(254),
    password_hash TEXT NOT NULL,
    role VARCHAR(30) NOT NULL CHECK (role IN ('ADMIN', 'MANAGER', 'RECORDER', 'VIEWER', 'ENGINEER', 'SUPERVISOR', 'OPERATOR')),
    active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_users_email_lower ON users(LOWER(email)) WHERE email IS NOT NULL;

CREATE TABLE IF NOT EXISTS user_sessions (
    session_id UUID PRIMARY KEY,
    user_id BIGINT NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    token_hash BYTEA NOT NULL UNIQUE,
    expires_at TIMESTAMPTZ NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    last_seen_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    revoked_at TIMESTAMPTZ
);
CREATE INDEX IF NOT EXISTS idx_user_sessions_user ON user_sessions(user_id, expires_at);
CREATE INDEX IF NOT EXISTS idx_user_sessions_expiry ON user_sessions(expires_at) WHERE revoked_at IS NULL;

CREATE TABLE IF NOT EXISTS security_audit_log (
    security_audit_id BIGSERIAL PRIMARY KEY,
    actor_user_id BIGINT REFERENCES users(user_id) ON DELETE SET NULL,
    target_user_id BIGINT REFERENCES users(user_id) ON DELETE SET NULL,
    action VARCHAR(80) NOT NULL CHECK (action IN (
        'LOGIN_SUCCESS','LOGIN_FAILURE','LOGOUT','SESSION_EXPIRED',
        'FIRST_ADMIN_CREATED','ADDITIONAL_ADMIN_CREATED','USER_CREATED',
        'ROLE_CHANGED','USER_ACTIVATED','USER_DEACTIVATED','PASSWORD_RESET',
        'SENSITIVE_STAFF_DOCUMENT_ACCESS'
    )),
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS idx_security_audit_actor ON security_audit_log(actor_user_id, created_at);
CREATE INDEX IF NOT EXISTS idx_security_audit_target ON security_audit_log(target_user_id, created_at);

CREATE TABLE IF NOT EXISTS companies (
    company_id BIGSERIAL PRIMARY KEY,
    company_name VARCHAR(200) NOT NULL,
    company_type VARCHAR(20) NOT NULL CHECK (company_type IN ('OWN', 'EXTERNAL', 'VENDOR')),
    start_date DATE,
    contact_details TEXT,
    active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS vendors (
    vendor_id BIGSERIAL PRIMARY KEY,
    vendor_name VARCHAR(200) NOT NULL,
    contact_person VARCHAR(200),
    phone VARCHAR(40),
    address TEXT,
    bank_details TEXT,
    active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS machines (
    machine_id BIGSERIAL PRIMARY KEY,
    company_id BIGINT NOT NULL REFERENCES companies(company_id),
    machine_name_or_number VARCHAR(200) NOT NULL,
    machine_type VARCHAR(100),
    measurement_type VARCHAR(10) NOT NULL CHECK (measurement_type IN ('HOURS', 'KM')),
    start_date DATE,
    monthly_rental_amount NUMERIC(14,2) CHECK (monthly_rental_amount >= 0),
    vendor_id BIGINT REFERENCES vendors(vendor_id),
    active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS projects (
    project_id BIGSERIAL PRIMARY KEY,
    project_name VARCHAR(200) NOT NULL,
    client_name VARCHAR(200),
    start_date DATE,
    end_date DATE,
    active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CHECK (end_date IS NULL OR start_date IS NULL OR end_date >= start_date)
);

CREATE TABLE IF NOT EXISTS locations (
    location_id BIGSERIAL PRIMARY KEY,
    project_id BIGINT NOT NULL REFERENCES projects(project_id),
    location_name VARCHAR(200) NOT NULL,
    chainage_or_reference VARCHAR(200),
    side VARCHAR(20),
    active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS hire_contracts (
    contract_id BIGSERIAL PRIMARY KEY,
    machine_id BIGINT NOT NULL REFERENCES machines(machine_id),
    vendor_id BIGINT NOT NULL REFERENCES vendors(vendor_id),
    monthly_rent NUMERIC(14, 2) NOT NULL DEFAULT 0 CHECK (monthly_rent >= 0),
    billing_basis VARCHAR(20) NOT NULL CHECK (billing_basis IN ('MONTHLY', 'DAILY', 'HOURLY', 'KM')),
    divisor_rule VARCHAR(20) CHECK (divisor_rule IN ('CALENDAR_DAYS', 'FIXED_30')),
    hourly_rate NUMERIC(14, 4) CHECK (hourly_rate >= 0),
    km_rate NUMERIC(14, 4) CHECK (km_rate >= 0),
    repair_payment_rule TEXT,
    holiday_payment_rule TEXT,
    no_work_payment_rule TEXT,
    start_date DATE NOT NULL,
    end_date DATE,
    active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CHECK (end_date IS NULL OR end_date >= start_date)
);

CREATE TABLE IF NOT EXISTS daily_reports (
    report_id BIGSERIAL PRIMARY KEY,
    report_date DATE NOT NULL,
    project_id BIGINT NOT NULL REFERENCES projects(project_id),
    prepared_by BIGINT NOT NULL REFERENCES users(user_id),
    status VARCHAR(20) NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'SUBMITTED', 'APPROVED')),
    remarks TEXT,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    UNIQUE (project_id, report_date),
    UNIQUE (report_id, report_date)
);

CREATE TABLE IF NOT EXISTS daily_report_images (
    image_id BIGSERIAL PRIMARY KEY,
    report_id BIGINT NOT NULL REFERENCES daily_reports(report_id) ON DELETE CASCADE,
    report_date DATE NOT NULL,
    file_name VARCHAR(255) NOT NULL,
    content_type VARCHAR(100) NOT NULL,
    file_size BIGINT NOT NULL CHECK(file_size > 0 AND file_size <= 10000000),
    image_data BYTEA NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    FOREIGN KEY (report_id, report_date) REFERENCES daily_reports(report_id, report_date)
);
CREATE INDEX IF NOT EXISTS idx_daily_report_images_report ON daily_report_images(report_id, created_at);

CREATE TABLE IF NOT EXISTS machine_daily_summaries (
    daily_summary_id BIGSERIAL PRIMARY KEY,
    company_id BIGINT NOT NULL REFERENCES companies(company_id),
    report_id BIGINT NOT NULL REFERENCES daily_reports(report_id) ON DELETE CASCADE,
    machine_id BIGINT NOT NULL REFERENCES machines(machine_id),
    derived_total_working_day NUMERIC(3, 1) DEFAULT 0 CHECK (derived_total_working_day IN (0.0, 0.5, 1.0, 1.5, 2.0)),
    report_date DATE NOT NULL,
    FOREIGN KEY (report_id, report_date) REFERENCES daily_reports(report_id, report_date),
    UNIQUE (report_id, machine_id),
    UNIQUE (daily_summary_id, machine_id, report_date)
);

CREATE TABLE IF NOT EXISTS machine_shift_summaries (
    summary_id BIGSERIAL PRIMARY KEY,
    daily_summary_id BIGINT NOT NULL REFERENCES machine_daily_summaries(daily_summary_id) ON DELETE CASCADE,
    machine_id BIGINT NOT NULL,
    report_date DATE NOT NULL,
    shift VARCHAR(10) NOT NULL CHECK (shift IN ('MORNING', 'NIGHT', 'DAILY')),
    working_day NUMERIC(2, 1) CHECK (working_day IN (0.0, 0.5, 1.0) OR (shift='DAILY' AND working_day IN (1.5,2.0))),
    total_trips INTEGER DEFAULT 0 CHECK (total_trips >= 0),
    issue BOOLEAN NOT NULL DEFAULT FALSE,
    issue_description TEXT,
    other_remarks TEXT,
    person_id BIGINT REFERENCES persons(person_id),
    engineer_id BIGINT REFERENCES persons(person_id),
    supervisor_id BIGINT REFERENCES persons(person_id),
    UNIQUE (daily_summary_id, shift),
    UNIQUE (report_date, machine_id, shift),
    UNIQUE (summary_id, machine_id, report_date),
    UNIQUE (summary_id, machine_id, report_date, shift),
    FOREIGN KEY (daily_summary_id, machine_id, report_date)
        REFERENCES machine_daily_summaries(daily_summary_id, machine_id, report_date),
    CHECK (issue = TRUE OR issue_description IS NULL)
);

CREATE TABLE IF NOT EXISTS company_work_entries (
    entry_id BIGSERIAL PRIMARY KEY,
    summary_id BIGINT NOT NULL REFERENCES machine_shift_summaries(summary_id) ON DELETE CASCADE,
    company_id BIGINT REFERENCES companies(company_id),
    location_id BIGINT REFERENCES locations(location_id),
    end_location_id BIGINT REFERENCES locations(location_id),
    CONSTRAINT ck_work_location_endpoints CHECK (end_location_id IS NULL OR end_location_id <> location_id),
    work_status VARCHAR(20) NOT NULL DEFAULT 'WORKING' CHECK(work_status IN ('WORKING','BREAKDOWN','NO_WORK')),
    CONSTRAINT ck_reading_pair CHECK ((starting_reading IS NULL) = (closing_reading IS NULL)),
    CONSTRAINT ck_work_readings CHECK ((work_status='WORKING' AND starting_reading IS NOT NULL AND closing_reading IS NOT NULL) OR (work_status <> 'WORKING' AND (starting_reading IS NULL OR starting_reading=closing_reading))),
    work_description TEXT,
    starting_reading NUMERIC(14, 3) CHECK (starting_reading >= 0),
    closing_reading NUMERIC(14, 3) CHECK (closing_reading >= starting_reading),
    derived_hours_or_km NUMERIC(14, 3) GENERATED ALWAYS AS (closing_reading - starting_reading) STORED
);

CREATE TABLE work_entry_locations (
    work_location_id BIGSERIAL PRIMARY KEY,
    entry_id BIGINT NOT NULL REFERENCES company_work_entries(entry_id) ON DELETE CASCADE,
    location_id BIGINT REFERENCES locations(location_id),
    end_location_id BIGINT REFERENCES locations(location_id),
    location_text VARCHAR(200),
    end_location_text VARCHAR(200),
    side VARCHAR(10) CHECK(side IN ('LHS','RHS','BOTH')),
    shift VARCHAR(10) CHECK(shift IN ('MORNING','NIGHT')),
    CHECK((location_id IS NOT NULL OR NULLIF(BTRIM(location_text), '') IS NOT NULL)),
    CHECK(end_location_id IS NULL OR end_location_id <> location_id),
    CHECK(end_location_text IS NULL OR NULLIF(BTRIM(end_location_text), '') IS NOT NULL)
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
CREATE TABLE IF NOT EXISTS diesel_inventory (
    inventory_id BIGSERIAL PRIMARY KEY,
    transaction_date DATE NOT NULL,
    transaction_type VARCHAR(20) NOT NULL CHECK (transaction_type IN ('RESTOCK', 'ADJUSTMENT')),
    quantity_litres NUMERIC(14, 3) NOT NULL CHECK (quantity_litres <> 0),
    CHECK (transaction_type <> 'RESTOCK' OR quantity_litres > 0),
    supplier VARCHAR(200),
    invoice_number VARCHAR(100),
    reference_number VARCHAR(100),
    remarks TEXT,
    created_by BIGINT NOT NULL REFERENCES users(user_id),
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS diesel_issues (
    issue_id BIGSERIAL PRIMARY KEY,
    company_id BIGINT NOT NULL REFERENCES companies(company_id),
    shift VARCHAR(10) CHECK (shift IN ('MORNING', 'NIGHT')),
    source VARCHAR(20) NOT NULL DEFAULT 'MANUAL' CHECK (source IN ('MANUAL', 'DPR')),
    dpr_report_id BIGINT REFERENCES daily_reports(report_id) ON DELETE CASCADE,
    issue_date DATE NOT NULL,
    machine_id BIGINT NOT NULL REFERENCES machines(machine_id),
    summary_id BIGINT REFERENCES machine_shift_summaries(summary_id),
    FOREIGN KEY (summary_id, machine_id, issue_date)
        REFERENCES machine_shift_summaries(summary_id, machine_id, report_date),
    FOREIGN KEY (summary_id, machine_id, issue_date, shift)
        REFERENCES machine_shift_summaries(summary_id, machine_id, report_date, shift),
    quantity_litres NUMERIC(14, 3) NOT NULL CHECK (quantity_litres > 0),
    issued_by BIGINT NOT NULL REFERENCES users(user_id),
    remarks TEXT,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS vehicle_daily_diesel (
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

ALTER TABLE diesel_issues ADD CONSTRAINT ck_diesel_issue_source
    CHECK ((source = 'DPR' AND dpr_report_id IS NOT NULL) OR (source = 'MANUAL' AND dpr_report_id IS NULL));
CREATE UNIQUE INDEX IF NOT EXISTS uq_diesel_issue_dpr_vehicle_shift
    ON diesel_issues(dpr_report_id, machine_id, shift) WHERE dpr_report_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS idx_vehicle_daily_diesel_date ON vehicle_daily_diesel(report_date);

CREATE TABLE IF NOT EXISTS vendor_payments (
    payment_id BIGSERIAL PRIMARY KEY,
    contract_id BIGINT NOT NULL REFERENCES hire_contracts(contract_id),
    billing_month DATE NOT NULL CHECK (EXTRACT(DAY FROM billing_month) = 1),
    derived_working_days NUMERIC(10, 1) NOT NULL DEFAULT 0 CHECK (derived_working_days >= 0),
    derived_hours NUMERIC(14, 3) NOT NULL DEFAULT 0 CHECK (derived_hours >= 0),
    derived_km NUMERIC(14, 3) NOT NULL DEFAULT 0 CHECK (derived_km >= 0),
    derived_daily_rent NUMERIC(14, 2) NOT NULL DEFAULT 0 CHECK (derived_daily_rent >= 0),
    derived_amount NUMERIC(14, 2) NOT NULL DEFAULT 0 CHECK (derived_amount >= 0),
    status VARCHAR(20) NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'CHECKED', 'APPROVED', 'PAID')),
    checked_by BIGINT REFERENCES users(user_id),
    approved_by BIGINT REFERENCES users(user_id),
    paid_at TIMESTAMPTZ,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    UNIQUE (contract_id, billing_month)
);

CREATE TABLE IF NOT EXISTS reimbursement_parties (
    party_id BIGSERIAL PRIMARY KEY,
    person_id BIGINT REFERENCES persons(person_id) ON DELETE SET NULL,
    display_name VARCHAR(200) NOT NULL,
    party_type VARCHAR(20) NOT NULL CHECK (party_type IN ('EMPLOYEE','VENDOR_PAYEE','DYNAMIC_NAME')),
    normalized_name VARCHAR(200) NOT NULL UNIQUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS idx_reimbursement_parties_person ON reimbursement_parties(person_id);
CREATE INDEX IF NOT EXISTS idx_reimbursement_parties_type ON reimbursement_parties(party_type);

CREATE TABLE IF NOT EXISTS expenses (
    expense_id BIGSERIAL PRIMARY KEY,
    project_id BIGINT REFERENCES projects(project_id) ON DELETE SET NULL,
    paid_by_person_id BIGINT REFERENCES persons(person_id) ON DELETE SET NULL,
    ledger_party_id BIGINT REFERENCES reimbursement_parties(party_id) ON DELETE SET NULL,
    expense_date DATE NOT NULL,
    category VARCHAR(100) NOT NULL,
    description VARCHAR(500) NOT NULL,
    amount NUMERIC(14,2) NOT NULL CHECK (amount > 0),
    vendor_or_payee VARCHAR(200),
    payment_method VARCHAR(50),
    receipt_reference VARCHAR(100),
    notes TEXT,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS idx_expenses_date ON expenses(expense_date);
CREATE INDEX IF NOT EXISTS idx_expenses_project ON expenses(project_id);
CREATE INDEX IF NOT EXISTS idx_expenses_category ON expenses(category);
CREATE INDEX IF NOT EXISTS idx_expenses_paid_by_person ON expenses(paid_by_person_id);
CREATE INDEX IF NOT EXISTS idx_expenses_ledger_party ON expenses(ledger_party_id);

CREATE TABLE IF NOT EXISTS expense_receipts (
    receipt_id BIGSERIAL PRIMARY KEY,
    expense_id BIGINT NOT NULL UNIQUE REFERENCES expenses(expense_id) ON DELETE CASCADE,
    original_file_name VARCHAR(255) NOT NULL,
    storage_key UUID NOT NULL UNIQUE,
    content_type VARCHAR(100) NOT NULL CHECK (content_type IN ('image/jpeg', 'image/png', 'image/webp', 'image/gif', 'application/pdf')),
    file_size BIGINT NOT NULL CHECK (file_size > 0 AND file_size <= 10000000),
    file_data BYTEA NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS idx_expense_receipts_expense ON expense_receipts(expense_id);

CREATE TABLE IF NOT EXISTS reimbursement_transfers (
    transfer_id BIGSERIAL PRIMARY KEY,
    person_id BIGINT REFERENCES persons(person_id) ON DELETE RESTRICT,
    party_id BIGINT REFERENCES reimbursement_parties(party_id) ON DELETE RESTRICT,
    project_id BIGINT REFERENCES projects(project_id) ON DELETE SET NULL,
    transfer_date DATE NOT NULL,
    amount NUMERIC(14,2) NOT NULL CHECK (amount > 0),
    payment_mode VARCHAR(30) NOT NULL CHECK (payment_mode IN ('BANK_TRANSFER','NEFT','RTGS','UPI','CASH','CHECK','IMPS','OTHER')),
    transaction_number VARCHAR(200),
    transaction_details VARCHAR(500),
    notes TEXT,
    created_by BIGINT NOT NULL REFERENCES users(user_id) ON DELETE RESTRICT,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CHECK (person_id IS NOT NULL OR party_id IS NOT NULL)
);
CREATE INDEX IF NOT EXISTS idx_reimbursement_transfers_person ON reimbursement_transfers(person_id);
CREATE INDEX IF NOT EXISTS idx_reimbursement_transfers_project ON reimbursement_transfers(project_id);
CREATE INDEX IF NOT EXISTS idx_reimbursement_transfers_date ON reimbursement_transfers(transfer_date);
CREATE INDEX IF NOT EXISTS idx_reimbursement_transfers_party ON reimbursement_transfers(party_id);

CREATE TABLE IF NOT EXISTS reimbursement_attachments (
    attachment_id BIGSERIAL PRIMARY KEY,
    expense_id BIGINT REFERENCES expenses(expense_id) ON DELETE CASCADE,
    transfer_id BIGINT REFERENCES reimbursement_transfers(transfer_id) ON DELETE CASCADE,
    original_file_name VARCHAR(255) NOT NULL,
    storage_key UUID NOT NULL UNIQUE,
    content_type VARCHAR(100) NOT NULL CHECK (content_type IN (
        'image/jpeg', 'image/png', 'image/webp', 'application/pdf',
        'application/msword',
        'application/vnd.openxmlformats-officedocument.wordprocessingml.document'
    )),
    file_size BIGINT NOT NULL CHECK (file_size > 0 AND file_size <= 10000000),
    file_data BYTEA NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CHECK ((expense_id IS NOT NULL AND transfer_id IS NULL) OR (expense_id IS NULL AND transfer_id IS NOT NULL))
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_reimbursement_attachments_expense ON reimbursement_attachments(expense_id) WHERE expense_id IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS uq_reimbursement_attachments_transfer ON reimbursement_attachments(transfer_id) WHERE transfer_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS idx_reimbursement_attachments_expense ON reimbursement_attachments(expense_id);
CREATE INDEX IF NOT EXISTS idx_reimbursement_attachments_transfer ON reimbursement_attachments(transfer_id);

CREATE TABLE IF NOT EXISTS vehicle_records (
    vehicle_record_id BIGSERIAL PRIMARY KEY,
    record_type VARCHAR(20) NOT NULL CHECK (record_type IN ('MAINTENANCE','RENTAL_USAGE')),
    machine_id BIGINT NOT NULL REFERENCES machines(machine_id),
    hire_contract_id BIGINT REFERENCES hire_contracts(contract_id) ON DELETE SET NULL,
    start_date DATE NOT NULL,
    end_date DATE,
    starting_meter NUMERIC(14,3) CHECK (starting_meter >= 0),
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

CREATE TABLE IF NOT EXISTS labour_records (
    labour_record_id BIGSERIAL PRIMARY KEY,
    project_id BIGINT NOT NULL REFERENCES projects(project_id),
    person_id BIGINT REFERENCES persons(person_id),
    labour_date DATE NOT NULL,
    labour_category VARCHAR(100),
    attendance_status VARCHAR(20) NOT NULL CHECK (attendance_status IN ('PRESENT','HALF_DAY','ABSENT')),
    quantity NUMERIC(14,3) NOT NULL CHECK (quantity >= 0),
    unit VARCHAR(10) NOT NULL CHECK (unit IN ('DAY','HOUR')),
    rate NUMERIC(14,2) NOT NULL CHECK (rate >= 0),
    total_amount NUMERIC(14,2) NOT NULL CHECK (total_amount >= 0),
    payment_status VARCHAR(20) NOT NULL CHECK (payment_status IN ('UNPAID','PARTIALLY_PAID','PAID')),
    notes TEXT,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CHECK (person_id IS NOT NULL OR NULLIF(BTRIM(labour_category), '') IS NOT NULL),
    CHECK ((attendance_status = 'ABSENT' AND quantity = 0) OR (attendance_status <> 'ABSENT' AND quantity > 0)),
    CHECK (total_amount = ROUND(quantity * rate, 2))
);
CREATE INDEX IF NOT EXISTS idx_labour_records_project ON labour_records(project_id);
CREATE INDEX IF NOT EXISTS idx_labour_records_person ON labour_records(person_id);
CREATE INDEX IF NOT EXISTS idx_labour_records_date ON labour_records(labour_date);
CREATE INDEX IF NOT EXISTS idx_labour_records_payment_status ON labour_records(payment_status);

CREATE TABLE IF NOT EXISTS corrections (
    correction_id BIGSERIAL PRIMARY KEY,
    table_name VARCHAR(100) NOT NULL,
    record_id BIGINT NOT NULL,
    reason TEXT NOT NULL,
    old_values JSONB NOT NULL,
    new_values JSONB NOT NULL,
    requested_by BIGINT NOT NULL REFERENCES users(user_id),
    approved_by BIGINT REFERENCES users(user_id),
    status VARCHAR(20) NOT NULL DEFAULT 'PENDING' CHECK (status IN ('PENDING', 'APPROVED', 'REJECTED')),
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS audit_log (
    audit_id BIGSERIAL PRIMARY KEY,
    table_name VARCHAR(100) NOT NULL,
    record_id BIGINT NOT NULL,
    action VARCHAR(20) NOT NULL CHECK (action IN ('CREATE', 'UPDATE', 'CORRECTION')),
    old_values JSONB,
    new_values JSONB,
    changed_by BIGINT NOT NULL REFERENCES users(user_id),
    changed_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_locations_project ON locations(project_id);
CREATE INDEX IF NOT EXISTS idx_daily_reports_date ON daily_reports(report_date);
CREATE INDEX IF NOT EXISTS idx_machine_summaries_machine ON machine_daily_summaries(machine_id);
CREATE INDEX IF NOT EXISTS idx_work_entries_company ON company_work_entries(company_id);
CREATE INDEX IF NOT EXISTS idx_diesel_inventory_date ON diesel_inventory(transaction_date);
CREATE INDEX IF NOT EXISTS idx_diesel_issues_machine_date ON diesel_issues(machine_id, issue_date);
CREATE INDEX IF NOT EXISTS idx_vendor_payments_month ON vendor_payments(billing_month);
CREATE INDEX IF NOT EXISTS idx_audit_log_record ON audit_log(table_name, record_id);

CREATE OR REPLACE VIEW diesel_balance AS
SELECT COALESCE((SELECT SUM(quantity_litres) FROM diesel_inventory), 0)
       - COALESCE((SELECT SUM(quantity_litres) FROM diesel_issues), 0) AS current_stock_litres;

CREATE TABLE diesel_daily_totals (
    issue_date DATE PRIMARY KEY,
    total_litres NUMERIC(18,3) NOT NULL DEFAULT 0 CHECK(total_litres >= 0)
);

CREATE FUNCTION update_diesel_daily_total() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP <> 'INSERT' THEN
        UPDATE diesel_daily_totals SET total_litres = total_litres - OLD.quantity_litres WHERE issue_date = OLD.issue_date;
    END IF;
    IF TG_OP <> 'DELETE' THEN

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

