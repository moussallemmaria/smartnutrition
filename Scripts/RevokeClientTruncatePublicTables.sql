-- NFR-004 (2026-12-23, owner-approved for the isolated project): remove TRUNCATE from the client roles.
-- TRUNCATE is not subject to row-level security, so a session acting as anon or authenticated could empty
-- a whole table. The application never truncates; the trusted backend role has no TRUNCATE.
-- The ONLY changes are the two statements marked APPROVED below. Everything else in this file is a
-- read-only before/after comparison: if any other privilege, policy, default privilege or object differs,
-- the transaction raises and nothing is committed.
\set ON_ERROR_STOP 1
BEGIN;
SET LOCAL statement_timeout = '120s';

CREATE TEMP TABLE nfr004_snap (stage text, item text, digest text, n bigint) ON COMMIT DROP;

CREATE TEMP VIEW nfr004_now AS
WITH rels AS (
    SELECT c.oid, c.relname, c.relkind, c.relowner, c.relrowsecurity, c.relforcerowsecurity
      FROM pg_class c JOIN pg_namespace ns ON ns.oid = c.relnamespace
     WHERE ns.nspname = 'public' AND c.relkind IN ('r', 'p', 'v', 'm', 'f')
),
roles AS (
    SELECT rolname FROM pg_roles
     WHERE rolname IN ('anon', 'authenticated', 'service_role', 'smartnutrition_trusted', 'smartnutrition_api', 'postgres')
),
privs AS (
    SELECT r.relname, ro.rolname, p.priv, has_table_privilege(ro.rolname, r.oid, p.priv) AS granted
      FROM rels r CROSS JOIN roles ro
      CROSS JOIN unnest(ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER']) AS p(priv)
)
SELECT 'privileges_other_than_client_truncate' AS item,
       md5(string_agg(relname || ':' || rolname || ':' || priv || ':' || granted, ',' ORDER BY relname, rolname, priv)) AS digest,
       count(*) AS n
  FROM privs WHERE NOT (priv = 'TRUNCATE' AND rolname IN ('anon', 'authenticated'))
UNION ALL
SELECT 'client_truncate_grants', NULL, count(*) FILTER (WHERE granted)
  FROM privs WHERE priv = 'TRUNCATE' AND rolname IN ('anon', 'authenticated')
UNION ALL
SELECT 'service_role_privileges',
       md5(string_agg(relname || ':' || priv || ':' || granted, ',' ORDER BY relname, priv)), count(*) FILTER (WHERE granted)
  FROM privs WHERE rolname = 'service_role'
UNION ALL
SELECT 'client_select_insert_update_delete',
       md5(string_agg(relname || ':' || rolname || ':' || priv || ':' || granted, ',' ORDER BY relname, rolname, priv)), count(*) FILTER (WHERE granted)
  FROM privs WHERE rolname IN ('anon', 'authenticated') AND priv IN ('SELECT', 'INSERT', 'UPDATE', 'DELETE')
UNION ALL
SELECT 'policies',
       md5(coalesce(string_agg(tablename || ':' || policyname || ':' || cmd || ':' || roles::text || ':' || coalesce(qual, '') || ':' || coalesce(with_check, ''),
                               ',' ORDER BY tablename, policyname), '')), count(*)
  FROM pg_policies WHERE schemaname = 'public'
UNION ALL
SELECT 'relations',
       md5(string_agg(relname || ':' || relkind::text || ':' || relowner::text || ':' || relrowsecurity || ':' || relforcerowsecurity, ',' ORDER BY relname)), count(*)
  FROM rels
UNION ALL
SELECT 'functions',
       md5(coalesce(string_agg(p.proname || '(' || pg_get_function_identity_arguments(p.oid) || '):' || md5(p.prosrc) || ':' || coalesce(p.proacl::text, ''),
                               ',' ORDER BY p.proname, pg_get_function_identity_arguments(p.oid)), '')), count(*)
  FROM pg_proc p JOIN pg_namespace ns ON ns.oid = p.pronamespace WHERE ns.nspname = 'public'
UNION ALL
SELECT 'triggers',
       md5(coalesce(string_agg(c.relname || ':' || t.tgname || ':' || t.tgenabled::text, ',' ORDER BY c.relname, t.tgname), '')), count(*)
  FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid JOIN pg_namespace ns ON ns.oid = c.relnamespace
 WHERE ns.nspname = 'public' AND NOT t.tgisinternal
UNION ALL
SELECT 'default_privileges_other_than_client_truncate',
       md5(coalesce(string_agg(pg_get_userbyid(d.defaclrole) || ':' || coalesce(ns.nspname, '*') || ':' || d.defaclobjtype::text || ':' ||
                               CASE WHEN a.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee) END || ':' || a.privilege_type,
                               ',' ORDER BY d.defaclrole, ns.nspname, d.defaclobjtype, a.grantee, a.privilege_type), '')), count(*)
  FROM pg_default_acl d LEFT JOIN pg_namespace ns ON ns.oid = d.defaclnamespace
  CROSS JOIN LATERAL aclexplode(d.defaclacl) a
 WHERE NOT (pg_get_userbyid(d.defaclrole) = 'postgres' AND ns.nspname = 'public' AND d.defaclobjtype = 'r'
            AND a.privilege_type = 'TRUNCATE' AND a.grantee IN (SELECT oid FROM pg_roles WHERE rolname IN ('anon', 'authenticated')))
UNION ALL
SELECT 'default_client_truncate_postgres_public', NULL, count(*)
  FROM pg_default_acl d JOIN pg_namespace ns ON ns.oid = d.defaclnamespace
  CROSS JOIN LATERAL aclexplode(d.defaclacl) a
 WHERE pg_get_userbyid(d.defaclrole) = 'postgres' AND ns.nspname = 'public' AND d.defaclobjtype = 'r'
   AND a.privilege_type = 'TRUNCATE' AND a.grantee IN (SELECT oid FROM pg_roles WHERE rolname IN ('anon', 'authenticated'));

INSERT INTO nfr004_snap SELECT 'before', item, digest, n FROM nfr004_now;

-- APPROVED statement 1
REVOKE TRUNCATE ON ALL TABLES IN SCHEMA public FROM anon, authenticated;
-- APPROVED statement 2
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public REVOKE TRUNCATE ON TABLES FROM anon, authenticated;

INSERT INTO nfr004_snap SELECT 'after', item, digest, n FROM nfr004_now;

SELECT b.item, b.n AS before_n, a.n AS after_n,
       CASE WHEN b.digest IS NULL THEN '-' WHEN b.digest = a.digest THEN 'unchanged' ELSE 'CHANGED' END AS digest
  FROM nfr004_snap b JOIN nfr004_snap a ON a.item = b.item AND a.stage = 'after'
 WHERE b.stage = 'before' ORDER BY b.item;

DO $verify$
DECLARE bad text;
BEGIN
    SELECT string_agg(b.item, ', ') INTO bad
      FROM nfr004_snap b JOIN nfr004_snap a ON a.item = b.item AND a.stage = 'after'
     WHERE b.stage = 'before' AND b.digest IS NOT NULL AND b.digest IS DISTINCT FROM a.digest;
    IF bad IS NOT NULL THEN
        RAISE EXCEPTION 'nfr004_unexpected_change: %', bad;
    END IF;
    IF (SELECT n FROM nfr004_snap WHERE stage = 'after' AND item = 'client_truncate_grants') <> 0 THEN
        RAISE EXCEPTION 'nfr004_client_truncate_still_granted';
    END IF;
    IF (SELECT n FROM nfr004_snap WHERE stage = 'after' AND item = 'default_client_truncate_postgres_public') <> 0 THEN
        RAISE EXCEPTION 'nfr004_default_client_truncate_still_granted';
    END IF;
END $verify$;

COMMIT;
