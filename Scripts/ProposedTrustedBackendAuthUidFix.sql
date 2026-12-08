-- Proposed isolated-only fix for FR-063 deposit settlement.
-- DO NOT apply until explicitly approved.
--
-- Problem observed on isolated project oyfkgluxjnflnppkijyb:
--   smartnutrition_trusted has no USAGE on schema auth.
--   public.is_trusted_backend() evaluates auth.uid() IS NULL and therefore raises
--   "permission denied for schema auth", so protect_payment_write() rejects every
--   Succeeded AppointmentDeposit insert from TrustedConnection.
--
-- This script redefines is_trusted_backend() to use JWT GUC settings (the same
-- sources auth.uid() reads) instead of calling auth.uid(). That removes the
-- auth-schema dependency for the trusted login while keeping the rule:
--   session_user must be smartnutrition_trusted AND no JWT sub claim is present.
--
-- Scope: isolated Supabase project only. Never run against shared/production.

BEGIN;

CREATE OR REPLACE FUNCTION public.is_trusted_backend()
RETURNS boolean
LANGUAGE sql
STABLE
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT session_user = 'smartnutrition_trusted'
       AND NULLIF(current_setting('request.jwt.claim.sub', true), '') IS NULL
       AND COALESCE(
             NULLIF(current_setting('request.jwt.claims', true), '')::jsonb ->> 'sub',
             ''
           ) = '';
$$;

REVOKE ALL ON FUNCTION public.is_trusted_backend() FROM PUBLIC, anon, authenticated;
GRANT EXECUTE ON FUNCTION public.is_trusted_backend() TO smartnutrition_trusted;

-- Optional alternative if the function above cannot be replaced and auth.uid()
-- must keep working for the trusted login (leave commented unless chosen instead):
-- GRANT USAGE ON SCHEMA auth TO smartnutrition_trusted;
-- GRANT EXECUTE ON FUNCTION auth.uid() TO smartnutrition_trusted;

COMMIT;
