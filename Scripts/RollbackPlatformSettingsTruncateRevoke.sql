-- FR-077 Part 10 rollback: restores TRUNCATE on public."PlatformSettings" for authenticated, exactly as before
-- Scripts/ApplyPlatformSettingsTruncateRevoke.sql: granted by the table owner, without grant option. Run as the table
-- owner (postgres) with psql -v ON_ERROR_STOP=1. One transaction. Running it when TRUNCATE is already held changes
-- nothing. No other privilege, policy, trigger or row changes. While the AI settings write protection is installed,
-- its trigger still refuses TRUNCATE whenever an AI settings key exists.

BEGIN;

SET LOCAL lock_timeout = '10s';

DO $preconditions$
BEGIN
    IF to_regclass('public."PlatformSettings"') IS NULL THEN
        RAISE EXCEPTION 'fr077 10 truncate rollback: preconditions not met (table PlatformSettings); nothing changed';
    END IF;
    IF (SELECT pg_get_userbyid(relowner) FROM pg_class WHERE oid = 'public."PlatformSettings"'::regclass) <> current_user THEN
        RAISE EXCEPTION 'fr077 10 truncate rollback: preconditions not met (run as the table owner); nothing changed';
    END IF;
END
$preconditions$;

CREATE TEMP TABLE fr077_10t_rollback_before ON COMMIT DROP AS
SELECT a.grantor, a.grantee, a.privilege_type, a.is_grantable
FROM pg_class AS c, aclexplode(c.relacl) AS a
WHERE c.oid = 'public."PlatformSettings"'::regclass;

GRANT TRUNCATE ON TABLE public."PlatformSettings" TO authenticated;

DO $verify$
DECLARE
    difference bigint;
BEGIN
    SELECT count(*) INTO difference FROM (
        (SELECT * FROM fr077_10t_rollback_before
         EXCEPT SELECT a.grantor, a.grantee, a.privilege_type, a.is_grantable
                FROM pg_class AS c, aclexplode(c.relacl) AS a WHERE c.oid = 'public."PlatformSettings"'::regclass)
        UNION ALL
        (SELECT a.grantor, a.grantee, a.privilege_type, a.is_grantable
         FROM pg_class AS c, aclexplode(c.relacl) AS a WHERE c.oid = 'public."PlatformSettings"'::regclass
         EXCEPT SELECT * FROM fr077_10t_rollback_before)
    ) AS changed
    WHERE NOT (changed.grantee = 'authenticated'::regrole AND changed.privilege_type = 'TRUNCATE');
    IF difference <> 0
       OR NOT EXISTS (SELECT 1 FROM pg_class AS c, aclexplode(c.relacl) AS a
                      WHERE c.oid = 'public."PlatformSettings"'::regclass AND a.grantee = 'authenticated'::regrole
                        AND a.privilege_type = 'TRUNCATE' AND a.grantor = c.relowner AND NOT a.is_grantable) THEN
        RAISE EXCEPTION 'fr077 10 truncate rollback: verification failed (privileges); nothing changed';
    END IF;
    RAISE NOTICE 'fr077: TRUNCATE on PlatformSettings granted to authenticated again (owner grant); verified';
END
$verify$;

COMMIT;
