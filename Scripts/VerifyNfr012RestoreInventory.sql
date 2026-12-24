-- NFR-012 (2026-12-24): inventory of a database, for comparing a source with its restored copy. READ-ONLY.
-- Runs and results are recorded in Docs/implementation/backup-recovery-nfr012.md, section 12.
-- Run only with the owner's explicit approval, on the isolated project or a local disposable copy; never the shared
-- project. Plan and pass rules: Docs/implementation/backup-recovery-nfr012.md, section 9.
-- Run it on the source and on the copy with the same PostgreSQL major version, then compare the two outputs.
-- Output: kind|object|value. Rows appear only as a count and one digest per table: no names, emails or ids of people.
-- Lines starting with info_ may differ between source and copy and need a written explanation; all others must match.
\set ON_ERROR_STOP 1
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;
SET LOCAL statement_timeout = '50s';
SET LOCAL lock_timeout = '5s';
SET LOCAL TimeZone = 'UTC';
SET LOCAL DateStyle = 'ISO, YMD';
SET LOCAL search_path = pg_catalog;
-- Fail instead of silently counting only the rows a policy allows.
SET LOCAL row_security = off;

WITH rel AS (
    SELECT c.oid, n.nspname, c.relname, c.relkind, c.relrowsecurity, c.relforcerowsecurity,
           format('%I.%I', n.nspname, c.relname) AS obj
    FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname IN ('public', 'auth', 'storage')
), con AS (
    SELECT rel.obj || ' ' || con.conname AS obj, pg_get_constraintdef(con.oid) AS def, con.convalidated::text AS convalidated
    FROM pg_constraint con JOIN rel ON rel.oid = con.conrelid
    WHERE con.contype IN ('p', 'u', 'f', 'c', 'x')
), idx AS (
    SELECT rel.obj || ' ' || ic.relname AS obj, pg_get_indexdef(i.indexrelid) AS def, i.indisvalid::text AS indisvalid
    FROM pg_index i JOIN rel ON rel.oid = i.indrelid JOIN pg_class ic ON ic.oid = i.indexrelid
), fn AS (
    SELECT p.oid, n.nspname, p.prokind, p.proacl, p.proowner,
           format('%I.%I(%s)', n.nspname, p.proname, pg_get_function_identity_arguments(p.oid)) AS obj
    FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
    WHERE n.nspname IN ('public', 'auth', 'storage')
      AND NOT EXISTS (SELECT 1 FROM pg_depend d
                      WHERE d.classid = 'pg_proc'::regclass AND d.objid = p.oid AND d.deptype = 'e')
), line(kind, obj, val) AS (
    SELECT 'table', obj, format('kind=%s rls=%s force=%s', relkind, relrowsecurity, relforcerowsecurity)
    FROM rel WHERE relkind IN ('r', 'p', 'v', 'm')
    UNION ALL
    SELECT 'rows', obj,
           (xpath('/row/v/text()', query_to_xml(format(
               'SELECT count(*) || '' '' || coalesce(md5(string_agg(md5(nfr012_r::text), '''' '
               'ORDER BY md5(nfr012_r::text) COLLATE "C")), ''empty'') AS v FROM %s AS nfr012_r', obj),
               false, true, '')))[1]::text
    FROM rel WHERE relkind = 'r'
    UNION ALL
    SELECT 'column', rel.obj || ' ' || a.attname,
           format('%s notnull=%s default=%s', format_type(a.atttypid, a.atttypmod), a.attnotnull,
                  coalesce(pg_get_expr(d.adbin, d.adrelid), '-'))
    FROM pg_attribute a JOIN rel ON rel.oid = a.attrelid
    LEFT JOIN pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
    WHERE rel.relkind IN ('r', 'p') AND a.attnum > 0 AND NOT a.attisdropped
    -- PostgreSQL may re-render casts and brackets of the same rule after a restore, so the rule without them must
    -- match and the exact text is information.
    UNION ALL
    SELECT 'constraint', obj, convalidated || ' '
           || md5(regexp_replace(def, '::(text|character varying|bpchar)(\[\])?|[()[:space:]]', '', 'g')) FROM con
    UNION ALL
    SELECT 'info_constraint_text', obj, md5(def) FROM con
    UNION ALL
    SELECT 'index', obj, indisvalid || ' '
           || md5(regexp_replace(def, '::(text|character varying|bpchar)(\[\])?|[()[:space:]]', '', 'g')) FROM idx
    UNION ALL
    SELECT 'info_index_text', obj, md5(def) FROM idx
    UNION ALL
    SELECT 'policy', format('%I.%I %s', schemaname, tablename, policyname),
           format('%s %s %s using=%s check=%s', permissive, roles::text, cmd,
                  md5(coalesce(qual, '-')), md5(coalesce(with_check, '-')))
    FROM pg_policies WHERE schemaname IN ('public', 'auth', 'storage')
    UNION ALL
    SELECT 'trigger', rel.obj || ' ' || t.tgname, t.tgenabled::text || ' ' || md5(pg_get_triggerdef(t.oid))
    FROM pg_trigger t JOIN rel ON rel.oid = t.tgrelid WHERE NOT t.tgisinternal
    UNION ALL
    SELECT 'function', obj, CASE WHEN prokind IN ('f', 'p') THEN md5(pg_get_functiondef(oid)) ELSE prokind::text END
    FROM fn
    UNION ALL
    SELECT 'sequence', format('%I.%I', schemaname, sequencename), coalesce(last_value::text, 'unused')
    FROM pg_sequences WHERE schemaname IN ('public', 'auth', 'storage')
    UNION ALL
    -- What the client roles may do with application tables and functions.
    SELECT 'table_grant', rel.obj || ' ' || r.rolname,
           string_agg(p.priv, ',' ORDER BY p.priv COLLATE "C")
    FROM rel CROSS JOIN pg_roles r
    CROSS JOIN unnest(ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE']) AS p(priv)
    WHERE rel.nspname = 'public' AND rel.relkind IN ('r', 'p', 'v')
      AND r.rolname IN ('anon', 'authenticated', 'service_role')
      AND has_table_privilege(r.oid, rel.oid, p.priv)
    GROUP BY rel.obj, r.rolname
    UNION ALL
    SELECT 'function_grant', fn.obj || ' ' || r.rolname, 'EXECUTE'
    FROM fn CROSS JOIN pg_roles r
    WHERE fn.nspname = 'public' AND r.rolname IN ('anon', 'authenticated', 'service_role')
      AND has_function_privilege(r.oid, fn.oid, 'EXECUTE')
    UNION ALL
    SELECT 'info_extension', e.extname::text, n.nspname || ' ' || e.extversion
    FROM pg_extension e JOIN pg_namespace n ON n.oid = e.extnamespace
    UNION ALL
    SELECT 'info_role', rolname::text, format('super=%s inherit=%s login=%s bypassrls=%s member_of=%s',
           rolsuper, rolinherit, rolcanlogin, rolbypassrls,
           coalesce((SELECT string_agg(g.rolname::text, ',' ORDER BY g.rolname::text COLLATE "C")
                     FROM pg_auth_members m JOIN pg_roles g ON g.oid = m.roleid WHERE m.member = r.oid), '-'))
    FROM pg_roles r WHERE rolname NOT LIKE 'pg\_%'
    UNION ALL
    SELECT 'info_server', 'version', current_setting('server_version')
)
SELECT res.txt
FROM (SELECT kind || '|' || obj || '|' || coalesce(val, '-') AS txt FROM line) AS res
ORDER BY res.txt COLLATE "C";

ROLLBACK;
