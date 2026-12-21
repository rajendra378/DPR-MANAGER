-- Apply after migration 009. Existing DPRs start with no attachments.
BEGIN;
CREATE TABLE daily_report_images (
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
CREATE INDEX idx_daily_report_images_report ON daily_report_images(report_id, created_at);
COMMIT;
