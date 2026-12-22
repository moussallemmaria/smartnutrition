import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import { ActivityIndicator, Alert, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import { assignClinicManager, createAdminClinic, listAdminClinics, listAdminUsers } from '../../api/admin';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  CLINIC_LIMITS,
  CLINIC_MESSAGES,
  clinicPageLabel,
  clinicRows,
  clinicTone,
  createClinicSubmitter,
  emptyClinicMessage,
} from '../../lib/adminClinicsUi';
import {
  ASSIGN_MESSAGES,
  actionLabel,
  assignmentAction,
  createAssignmentRunner,
  currentManagerLabel,
  eligibleManagers,
  emptyManagersMessage,
} from '../../lib/adminClinicManagerUi';
import { LIMITS, validateSearch } from '../../lib/adminUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

/** Asks before an assignment; resolves true only when confirmed (as on the Users screen). */
function confirmAction({ title, body, confirm }) {
  if (Platform.OS === 'web') {
    return Promise.resolve(typeof window !== 'undefined' && window.confirm(body));
  }
  return new Promise((resolve) => {
    Alert.alert(title, body, [
      { text: 'Go back', style: 'cancel', onPress: () => resolve(false) },
      { text: confirm, onPress: () => resolve(true) },
    ], { cancelable: true, onDismiss: () => resolve(false) });
  });
}

// FR-077 Part 8D1/8D2: the System Administrator clinic directory (search by name, paged), a Create clinic form (name
// and optional address only), and Assign manager / Change manager, choosing from existing Active ClinicAdmin accounts
// after a confirmation. A clinic without a ClinicAdmin manager is shown as Unassigned. The server accepts only the
// stored Admin role, rechecks the chosen account, never changes a role and audits every change.
export default function AdminClinicsScreen() {
  const [draft, setDraft] = useState('');
  const [query, setQuery] = useState({ search: '', page: 1 });
  const [searchError, setSearchError] = useState(null);
  const [data, setData] = useState({ loading: true, value: null, error: null });
  const [form, setForm] = useState({ open: false, name: '', address: '', errors: {} });
  const [message, setMessage] = useState(null);
  const [busy, setBusy] = useState(false);
  const [picker, setPicker] = useState(null);
  const [assigning, setAssigning] = useState(false);
  const generation = useRef(0);
  const loadRef = useRef(null);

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
    const result = await listAdminClinics(session.accessToken, { ...query, pageSize: LIMITS.pageSize });
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await expired();
      return;
    }
    setData({ loading: false, value: result.ok ? result.value : null, error: result.ok ? null : result });
  }, [query, expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );
  useEffect(() => {
    loadRef.current = load;
  }, [load]);

  const submitter = useRef(null);
  if (!submitter.current) {
    submitter.current = createClinicSubmitter({
      submit: async (body) => {
        const session = await loadSession();
        if (!session) return { status: 401, body: null, networkError: null };
        return createAdminClinic(session.accessToken, body);
      },
      refresh: () => loadRef.current?.(),
      onBusyChange: setBusy,
    });
  }

  const assigner = useRef(null);
  if (!assigner.current) {
    assigner.current = createAssignmentRunner({
      confirm: confirmAction,
      submit: async (clinicId, managerUserId) => {
        const session = await loadSession();
        if (!session) return { status: 401, body: null, networkError: null };
        return assignClinicManager(session.accessToken, clinicId, managerUserId);
      },
      refresh: () => loadRef.current?.(),
      onBusyChange: setAssigning,
    });
  }

  const assign = async (clinic, manager) => {
    setMessage(null);
    const result = await assigner.current.run(clinic, manager);
    if (result.status === 'invalid') {
      setMessage({ kind: 'warning', title: result.title });
      return;
    }
    if (result.status !== 'done') return;
    const { outcome } = result;
    if (outcome.unauthorized) {
      await expired();
      return;
    }
    setMessage({ kind: outcome.kind, title: outcome.title });
    if (outcome.ok || outcome.refresh) setPicker(null);
  };

  const create = async () => {
    setMessage(null);
    const result = await submitter.current.run({ name: form.name, address: form.address });
    if (result.status === 'invalid') {
      setForm((current) => ({ ...current, errors: result.errors }));
      return;
    }
    if (result.status !== 'done') return;
    const { outcome } = result;
    if (outcome.unauthorized) {
      await expired();
      return;
    }
    setMessage({ kind: outcome.kind, title: outcome.title });
    setForm((current) => (outcome.ok
      ? { open: false, name: '', address: '', errors: {} }
      : { ...current, errors: outcome.errors || {} }));
  };

  const search = () => {
    const checked = validateSearch(draft);
    if (!checked.ok) {
      setSearchError(checked.error);
      return;
    }
    setSearchError(null);
    setQuery({ search: checked.value, page: 1 });
  };

  const edit = (key) => (value) => setForm((current) => ({ ...current, [key]: value, errors: { ...current.errors, [key]: undefined } }));
  const goToPage = (page) => setQuery((current) => ({ ...current, page }));
  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const list = data.value;
  const forbidden = data.error?.forbidden;

  return (
    <ScreenShell title="Clinics" onBack={back}>
      <Text style={styles.lead}>Every clinic on the platform. A clinic without a clinic administrator is shown as Unassigned.</Text>
      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}

      {form.open ? (
        <View style={styles.card}>
          <Text style={styles.name}>New clinic</Text>
          <Field label="Clinic name" value={form.name} onChangeText={edit('name')} maxLength={CLINIC_LIMITS.nameMax} error={form.errors.name} />
          <Field label="Address (optional)" value={form.address} onChangeText={edit('address')} maxLength={CLINIC_LIMITS.addressMax} error={form.errors.address} />
          <Text style={styles.note}>Billing starts the month after creation. A clinic administrator is assigned separately.</Text>
          <PrimaryButton title="Create clinic" onPress={create} loading={busy} disabled={busy} showArrow={false} />
          <GhostButton title="Cancel" onPress={() => setForm({ open: false, name: '', address: '', errors: {} })} disabled={busy} />
        </View>
      ) : (
        !forbidden ? <GhostButton title="Create clinic" onPress={() => { setMessage(null); setForm((current) => ({ ...current, open: true })); }} /> : null
      )}

      <Field
        label="Search by clinic name"
        value={draft}
        onChangeText={(value) => { setDraft(value); setSearchError(null); }}
        onSubmitEditing={search}
        returnKeyType="search"
        autoCorrect={false}
        maxLength={LIMITS.searchMax}
        error={searchError}
      />
      <GhostButton title="Search" onPress={search} disabled={data.loading} />

      {forbidden ? <MessageBox kind="warning" title={CLINIC_MESSAGES.forbidden} /> : null}
      {data.loading && !list ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading clinics" /> : null}
      {data.error && !forbidden ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={data.error.title || CLINIC_MESSAGES.listFailed} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}
      {list ? <Text style={styles.subhead}>{clinicPageLabel(list)}</Text> : null}
      {list && list.items.length === 0 ? <Text style={styles.empty}>{emptyClinicMessage(query)}</Text> : null}

      {list?.items.map((clinic) => (
        <View key={clinic.clinicId} style={styles.card}>
          <View style={styles.nameRow}>
            <Text style={styles.name}>{clinic.name}</Text>
            <Text style={[styles.tag, styles[`tag_${clinicTone(clinic)}`]]}>{clinic.managerStatus}</Text>
          </View>
          {clinicRows(clinic).map(([label, value]) => (
            <View key={label} style={styles.line} accessible accessibilityLabel={`${label}: ${value}`}>
              <Text style={styles.lineLabel}>{label}</Text>
              <Text style={styles.lineValue}>{value}</Text>
            </View>
          ))}
          {picker === clinic.clinicId ? (
            <ManagerPicker
              clinic={clinic}
              busy={assigning}
              onAssign={(manager) => assign(clinic, manager)}
              onCancel={() => setPicker(null)}
              onExpired={expired}
            />
          ) : assignmentAction(clinic) ? (
            <GhostButton
              title={actionLabel(assignmentAction(clinic))}
              onPress={() => { setMessage(null); setPicker(clinic.clinicId); }}
              disabled={assigning || data.loading}
            />
          ) : null}
        </View>
      ))}

      {list && (list.hasPrevious || list.hasNext) ? (
        <View style={styles.pager}>
          <GhostButton title="Previous page" onPress={() => goToPage(list.page - 1)} disabled={!list.hasPrevious || data.loading} />
          <GhostButton title="Next page" onPress={() => goToPage(list.page + 1)} disabled={!list.hasNext || data.loading} />
        </View>
      ) : null}
    </ScreenShell>
  );
}

// Chooses one existing, Active ClinicAdmin (from GET /api/admin/users) and shows the current and the new manager.
function ManagerPicker({ clinic, busy, onAssign, onCancel, onExpired }) {
  const [draft, setDraft] = useState('');
  const [query, setQuery] = useState({ search: '', page: 1 });
  const [searchError, setSearchError] = useState(null);
  const [data, setData] = useState({ loading: true, value: null, error: null });
  const [selected, setSelected] = useState(null);
  const generation = useRef(0);

  const load = useCallback(async () => {
    const run = ++generation.current;
    setData((current) => ({ ...current, loading: true, error: null }));
    const session = await loadSession();
    if (!session) {
      await onExpired();
      return;
    }
    const result = await listAdminUsers(session.accessToken, { ...query, role: 'ClinicAdmin', status: 'Active', pageSize: LIMITS.pageSize });
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await onExpired();
      return;
    }
    setData({ loading: false, value: result.ok ? result.value : null, error: result.ok ? null : result });
  }, [query, onExpired]);

  useEffect(() => {
    load();
  }, [load]);

  const search = () => {
    const checked = validateSearch(draft);
    if (!checked.ok) {
      setSearchError(checked.error);
      return;
    }
    setSearchError(null);
    setSelected(null);
    setQuery({ search: checked.value, page: 1 });
  };

  const list = data.value;
  const managers = eligibleManagers(list, clinic);

  return (
    <View style={styles.picker}>
      <View style={styles.line}>
        <Text style={styles.lineLabel}>Current manager</Text>
        <Text style={styles.lineValue}>{currentManagerLabel(clinic)}</Text>
      </View>
      <View style={styles.line}>
        <Text style={styles.lineLabel}>New manager</Text>
        <Text style={styles.lineValue}>{selected ? selected.displayName : 'Not chosen'}</Text>
      </View>
      <Field
        label="Search clinic administrators"
        value={draft}
        onChangeText={(value) => { setDraft(value); setSearchError(null); }}
        onSubmitEditing={search}
        returnKeyType="search"
        autoCapitalize="none"
        autoCorrect={false}
        maxLength={LIMITS.searchMax}
        error={searchError}
      />
      <GhostButton title="Search" onPress={search} disabled={data.loading || busy} />
      {data.loading ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading clinic administrators" /> : null}
      {data.error ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={data.error.forbidden ? ASSIGN_MESSAGES.forbidden : data.error.title || ASSIGN_MESSAGES.managersFailed} />
          {data.error.forbidden ? null : <GhostButton title="Try again" onPress={load} />}
        </>
      ) : null}
      {list && managers.length === 0 ? <Text style={styles.empty}>{emptyManagersMessage(query.search)}</Text> : null}
      <View style={styles.choices} accessibilityRole="radiogroup" accessibilityLabel="Clinic administrators">
        {managers.map((manager) => {
          const on = selected?.userId === manager.userId;
          return (
            <Pressable
              key={manager.userId}
              accessibilityRole="radio"
              accessibilityState={{ selected: on }}
              accessibilityLabel={`${manager.displayName}, ${manager.email}`}
              onPress={() => setSelected(manager)}
              disabled={busy}
              style={[styles.choice, on ? styles.choiceSelected : null]}
            >
              <Text style={styles.choiceName}>{manager.displayName}</Text>
              <Text style={styles.choiceEmail}>{manager.email}</Text>
            </Pressable>
          );
        })}
      </View>
      {list && (list.hasPrevious || list.hasNext) ? (
        <View style={styles.pager}>
          <GhostButton title="Previous" onPress={() => { setSelected(null); setQuery((current) => ({ ...current, page: current.page - 1 })); }} disabled={!list.hasPrevious || data.loading || busy} />
          <GhostButton title="Next" onPress={() => { setSelected(null); setQuery((current) => ({ ...current, page: current.page + 1 })); }} disabled={!list.hasNext || data.loading || busy} />
        </View>
      ) : null}
      <PrimaryButton title={actionLabel(assignmentAction(clinic))} onPress={() => onAssign(selected)} loading={busy} disabled={!selected || busy} showArrow={false} />
      <GhostButton title="Cancel" onPress={onCancel} disabled={busy} />
    </View>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 8 },
  note: { fontSize: 13, lineHeight: 18, color: colors.muted },
  subhead: { fontSize: 13, fontWeight: '700', color: colors.muted, marginTop: 4 },
  empty: { fontSize: 14, lineHeight: 20, color: colors.muted, marginVertical: 8 },
  card: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.input, padding: 12, gap: 6, marginVertical: 4, backgroundColor: colors.white },
  nameRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8, flexWrap: 'wrap' },
  name: { flexShrink: 1, fontSize: 15, fontWeight: '700', color: colors.text },
  tag: { fontSize: 12, fontWeight: '700', color: colors.text, borderRadius: radius.pill, paddingHorizontal: 8, paddingVertical: 2, overflow: 'hidden' },
  tag_pending: { backgroundColor: colors.blue },
  tag_success: { backgroundColor: colors.green },
  line: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'baseline', gap: 12 },
  lineLabel: { flexShrink: 0, fontSize: 14, color: colors.text },
  lineValue: { flexShrink: 1, fontSize: 14, fontWeight: '700', color: colors.text, textAlign: 'right' },
  pager: { flexDirection: 'row', justifyContent: 'space-between', gap: 8, marginTop: 8 },
  picker: { borderTopWidth: 1, borderTopColor: colors.border, paddingTop: 8, gap: 6, marginTop: 4 },
  choices: { gap: 6 },
  choice: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.input, padding: 10, backgroundColor: colors.white },
  choiceSelected: { borderColor: colors.focus, backgroundColor: colors.green },
  choiceName: { fontSize: 14, fontWeight: '700', color: colors.text },
  choiceEmail: { fontSize: 13, color: colors.muted },
});
