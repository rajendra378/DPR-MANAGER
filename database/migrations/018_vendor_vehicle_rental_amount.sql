-- Apply after migration 017. Adds an optional monthly rent to the vehicle master.
-- Existing vehicles remain valid with a NULL monthly rental amount.
BEGIN;

ALTER TABLE machines
    ADD COLUMN IF NOT EXISTS monthly_rental_amount NUMERIC(14,2) CHECK (monthly_rental_amount >= 0);

COMMIT;
