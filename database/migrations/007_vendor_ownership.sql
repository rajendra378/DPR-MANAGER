-- Apply after migration 006. Vendors are companies with VENDOR ownership; the old vendors table remains for legacy contracts.
BEGIN;
ALTER TABLE companies DROP CONSTRAINT companies_company_type_check;
ALTER TABLE companies ADD CONSTRAINT companies_company_type_check CHECK (company_type IN ('OWN','EXTERNAL','VENDOR'));
COMMIT;
