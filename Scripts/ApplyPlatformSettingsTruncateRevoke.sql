-- FR-077 System Administration, Part 10: authenticated no longer holds TRUNCATE on PlatformSettings.
-- Docs/implementation/system-administration-fr077.md (to be written after verification).
--
-- Run on the isolated project oyfkgluxjnflnppkijyb only (never the shared or production project), as the table owner
-- (postgres), with psql -v ON_ERROR_STOP=1. One transaction. Re-running it changes nothing and passes its checks.
-- Requires Scripts/ApplyAiSettingsWriteProtection.sql (unchanged by this script).
--
-- Why: GRANT ALL ON public."PlatformSettings" TO authenticated includes TRUNCATE, and TRUNCATE ignores row-level
-- security, so any signed-in session holding the role could empty the table. Clients never need it.
-- What it does: REVOKE TRUNCATE ON public."PlatformSettings" FROM authenticated. Nothing else:
--   authenticated keeps SELECT, INSERT, UPDATE, DELETE, REFERENCES, TRIGGER and MAINTAIN (row-level security still
--   decides which rows); smartnutrition_trusted, the owner, service_role and every other grantee keep exactly their
--   privileges; no other table, policy, trigger or row changes.
-- Rollback: Scripts/RollbackPlatformSettingsTruncateRevoke.sql (grants TRUNCATE back, from the owner, as before).

BEGIN;

SET LOCAL lock_timeout = '10s';

DO $preconditions$
DECLARE
    problems text := '';
BEGIN
    IF to_regclass('public."PlatformSettings"') IS NULL THEN
        RAISE EXCEPTION 'fr077 10 truncate: preconditions not met (table PlatformSettings); nothing changed';
    END IF;
    IF (SELECT pg_get_userbyid(relowner) FROM pg_class WHERE oid = 'public."PlatformSettings"'::regclass) <> current_user THEN
        problems := problems || 'run as the table owner; ';
    END IF;
    IF (SELECT string_agg(polname, ',' ORDER BY polname) FROM pg_policy WHERE polrelid = 'public."PlatformSettings"'::regclass)
       IS DISTINCT FROM 'settings_admin,settings_ai_keys_no_client_delete,settings_ai_keys_no_client_insert,settings_ai_keys_no_client_update' THEN
        problems := problems || 'policies (Scripts/ApplyAiSettingsWriteProtection.sql first); ';
    END IF;
    -- authenticated's TRUNCATE, when present, is the owner's grant without grant option (nothing depends on it).
    IF EXISTS (SELECT 1 FROM pg_class AS c, aclexplode(c.relacl) AS a
               WHERE c.oid = 'public."PlatformSettings"'::regclass AND a.grantee = 'authenticated'::regrole
                 AND a.privilege_type = 'TRUNCATE' AND (a.grantor <> c.relowner OR a.is_grantable)) THEN
        problems := problems || 'authenticated holds TRUNCATE from another grantor or with grant option; ';
    END IF;
    IF problems <> '' THEN
        RAISE EXCEPTION 'fr077 10 truncate: preconditions not met (%); nothing changed', problems;
    END IF;
END
$preconditions$;

CREATE TEMP TABLE fr077_10t_before ON COMMIT DROP AS
SELECT a.grantor, a.grantee, a.privilege_type, a.is_grantable
FROM pg_class AS c, aclexplode(c.relacl) AS a
WHERE c.oid = 'public."PlatformSettings"'::regclass;
CREATE TEMP TABLE fr077_10t_other ON COMMIT DROP AS
SELECT md5(coalesce(string_agg(c.oid::regclass::text || '=' || coalesce(c.relacl::text, ''), ',' ORDER BY c.oid::regclass::text), '')) AS other_acl,
       (SELECT md5(coalesce(string_agg(to_jsonb(s)::text, ',' ORDER BY s."SettingKey"), '')) FROM public."PlatformSettings" AS s) AS settings_hash
FROM pg_class AS c
WHERE c.relnamespace = 'public'::regnamespace AND c.oid <> 'public."PlatformSettings"'::regclass;

REVOKE TRUNCATE ON TABLE public."PlatformSettings" FROM authenticated;

DO $verify$
DECLARE
    problems text := '';
    difference bigint;
BEGIN
    -- Exactly one privilege may differ: the owner's TRUNCATE grant to authenticated.
    SELECT count(*) INTO difference FROM (
        (SELECT * FROM fr077_10t_before
         EXCEPT SELECT a.grantor, a.grantee, a.privilege_type, a.is_grantable
                FROM pg_class AS c, aclexplode(c.relacl) AS a WHERE c.oid = 'public."PlatformSettings"'::regclass)
        UNION ALL
        (SELECT a.grantor, a.grantee, a.privilege_type, a.is_grantable
         FROM pg_class AS c, aclexplode(c.relacl) AS a WHERE c.oid = 'public."PlatformSettings"'::regclass
         EXCEPT SELECT * FROM fr077_10t_before)
    ) AS changed
    WHERE NOT (changed.grantee = 'authenticated'::regrole AND changed.privilege_type = 'TRUNCATE');
    IF difference <> 0 THEN
        problems := problems || 'a privilege other than authenticated TRUNCATE changed; ';
    END IF;
    IF has_table_privilege('authenticated', 'public."PlatformSettings"', 'TRUNCATE') THEN
        problems := problems || 'authenticated can still TRUNCATE (through another grant); ';
    END IF;
    IF NOT (has_table_privilege('authenticated', 'public."PlatformSettings"', 'SELECT')
            AND has_table_privilege('authenticated', 'public."PlatformSettings"', 'INSERT')
            AND has_table_privilege('authenticated', 'public."PlatformSettings"', 'UPDATE')
            AND has_table_privilege('authenticated', 'public."PlatformSettings"', 'DELETE')) THEN
        problems := problems || 'authenticated lost SELECT, INSERT, UPDATE or DELETE; ';
    END IF;
    IF (SELECT md5(coalesce(string_agg(c.oid::regclass::text || '=' || coalesce(c.relacl::text, ''), ',' ORDER BY c.oid::regclass::text), ''))
        FROM pg_class AS c WHERE c.relnamespace = 'public'::regnamespace AND c.oid <> 'public."PlatformSettings"'::regclass)
       <> (SELECT other_acl FROM fr077_10t_other) THEN
        problems := problems || 'privileges of another relation changed; ';
    END IF;
    IF (SELECT md5(coalesce(string_agg(to_jsonb(s)::text, ',' ORDER BY s."SettingKey"), '')) FROM public."PlatformSettings" AS s)
       <> (SELECT settings_hash FROM fr077_10t_other) THEN
        problems := problems || 'PlatformSettings rows changed; ';
    END IF;
    IF problems <> '' THEN
        RAISE EXCEPTION 'fr077 10 truncate: verification failed (%); nothing changed', problems;
    END IF;
    RAISE NOTICE 'fr077: TRUNCATE on PlatformSettings revoked from authenticated; verified';
END
$verify$;

COMMIT;
