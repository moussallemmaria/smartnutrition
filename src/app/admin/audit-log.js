import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Text, View } from 'react-native';
import { listAdminAuditLog } from '../../api/adminAuditLog';
import { Chips, catalogStyles as styles } from '../../components/AdminCatalogScreen';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox } from '../../components/ui';
import {
  AUDIT_LIMITS,
  AUDIT_MESSAGES,
  TYPE_FILTERS,
  auditPageLabel,
  entryRows,
  hasFilters,
  validateAuditFilters,
} from '../../lib/adminAuditLogUi';
import { clearSession, loadSession } from '../../session';
import { colors } from '../../theme';

const EMPTY_FORM = { action: '', resourceType: null, resourceId: '', actor: null, from: '', to: '' };
const EMPTY_FILTERS = { action: null, resourceType: null, resourceId: null, actor: null, from: null, to: null };

// FR-077 Part 13: read-only System Administrator audit log. Newest first, paged; filters for action, item type,
// item id, administrator and a UTC date range. No entry can be edited or deleted, and recorded values are not shown.
export default function AdminAuditLogScreen() {
  const [form, setForm] = useState(EMPTY_FORM);
  const [errors, setErrors] = useState({});
  const [query, setQuery] = useState({ filters: EMPTY_FILTERS, page: 1 });
  const [data, setData] = useState({ loading: true, value: null, error: null });
  const generation = useRef(0);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    const run = ++generation.current;
    setData((current) => ({ ...current, loading: true, error: null }));
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    const result = await listAdminAuditLog(session.accessToken, query.filters, query.page);
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (result.errors) setErrors(result.errors);
    setData({ loading: false, value: result.ok ? result.value : null, error: result.ok ? null : result });
  }, [query, expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const apply = (next) => {
    const checked = validateAuditFilters(next);
    if (!checked.ok) {
      setErrors(checked.errors);
      return;
    }
    setErrors({});
    setQuery({ filters: checked.filters, page: 1 });
  };
  const set = (key) => (value) => {
    setForm((current) => ({ ...current, [key]: value }));
    setErrors((current) => ({ ...current, [key]: undefined }));
  };
  const narrow = (change) => {
    const next = { ...form, ...change };
    setForm(next);
    apply(next);
  };
  const clear = () => {
    setForm(EMPTY_FORM);
    setErrors({});
    setQuery({ filters: EMPTY_FILTERS, page: 1 });
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const list = data.value;
  const forbidden = data.error?.forbidden;
  const filtered = hasFilters(query.filters);

  return (
    <ScreenShell title="Audit log" onBack={back}>
      <Text style={styles.lead}>Every administrative change, newest first. {AUDIT_MESSAGES.readOnly}</Text>
      {forbidden ? <MessageBox kind="warning" title={AUDIT_MESSAGES.forbidden} /> : (
        <View style={styles.card}>
          <Text style={styles.name}>Filters</Text>
          <Chips label="Item type filter" options={TYPE_FILTERS} selected={form.resourceType} onSelect={(resourceType) => narrow({ resourceType })} disabled={data.loading} />
          <Field label="Action (exact, optional)" hint="For example catalog.food.retire" value={form.action} onChangeText={set('action')} autoCapitalize="none" autoCorrect={false} maxLength={AUDIT_LIMITS.actionMax} error={errors.action} />
          <Field label="Item id (exact, optional)" value={form.resourceId} onChangeText={set('resourceId')} autoCapitalize="none" autoCorrect={false} maxLength={AUDIT_LIMITS.resourceIdMax} error={errors.resourceId} />
          <Field label="From (UTC, optional)" hint="YYYY-MM-DD" value={form.from} onChangeText={set('from')} autoCorrect={false} maxLength={10} error={errors.from} />
          <Field label="To (UTC, inclusive, optional)" hint="YYYY-MM-DD" value={form.to} onChangeText={set('to')} autoCorrect={false} maxLength={10} error={errors.to} />
          {form.actor ? (
            <View style={styles.line}>
              <Text style={styles.lineLabel}>Administrator</Text>
              <Text style={styles.lineValue}>{form.actor.name}</Text>
            </View>
          ) : null}
          {errors.actor || errors.page ? <Text style={styles.warning}>{errors.actor || errors.page}</Text> : null}
          <View style={styles.actions}>
            <GhostButton title="Apply filters" onPress={() => apply(form)} disabled={data.loading} />
            {form.actor ? <GhostButton title="Any administrator" onPress={() => narrow({ actor: null })} disabled={data.loading} /> : null}
            {filtered ? <GhostButton title="Clear filters" onPress={clear} disabled={data.loading} /> : null}
          </View>
        </View>
      )}

      {data.loading && !list ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading the audit log" /> : null}
      {data.error && !forbidden ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={data.error.title || AUDIT_MESSAGES.listFailed} />
          {data.error.invalid ? null : <GhostButton title="Try again" onPress={load} />}
        </>
      ) : null}
      {list ? <Text style={styles.subhead}>{auditPageLabel(list)}</Text> : null}
      {list && list.items.length === 0 ? <Text style={styles.empty}>{filtered ? AUDIT_MESSAGES.noMatches : AUDIT_MESSAGES.empty}</Text> : null}

      {list?.items.map((entry) => (
        <View key={entry.auditEntryId} style={styles.card}>
          <Text style={styles.name}>{entry.action}</Text>
          {entryRows(entry).map(([label, value]) => (
            <View key={label} style={styles.line} accessible accessibilityLabel={`${label}: ${value}`}>
              <Text style={styles.lineLabel}>{label}</Text>
              <Text style={styles.lineValue}>{value}</Text>
            </View>
          ))}
          <View style={styles.actions}>
            <GhostButton title="Same action" onPress={() => narrow({ action: entry.action })} disabled={data.loading} />
            <GhostButton title="This administrator" onPress={() => narrow({ actor: { userId: entry.actorUserId, name: entry.actorName } })} disabled={data.loading} />
            {entry.resourceId ? (
              <GhostButton title="This item's history" onPress={() => narrow({ resourceType: entry.resourceType, resourceId: entry.resourceId })} disabled={data.loading} />
            ) : null}
          </View>
        </View>
      ))}

      {list && (list.hasPrevious || list.hasNext) ? (
        <View style={styles.pager}>
          <GhostButton title="Previous page" onPress={() => setQuery((current) => ({ ...current, page: list.page - 1 }))} disabled={!list.hasPrevious || data.loading} />
          <GhostButton title="Next page" onPress={() => setQuery((current) => ({ ...current, page: list.page + 1 }))} disabled={!list.hasNext || data.loading} />
        </View>
      ) : null}
    </ScreenShell>
  );
}
