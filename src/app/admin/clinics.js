import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Alert, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import { assignClinicManager, createAdminClinic, listAdminClinics, listAdminUsers } from '../../api/admin';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox } from '../../components/ui';
import { TONES } from '../../components/modern';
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
import { font, ui } from '../../theme';

const ROW_ICONS = { Manager: 'person-outline', 'Manager e-mail': 'mail-outline' };

// A compact pastel pill button used across this screen (sage = primary, white = secondary, blush = cancel).
function Pill({ title, iconName, tone = 'white', onPress, disabled = false, loading = false, iconAfter = false }) {
  const look = TONES[tone] ?? TONES.white;
  const off = disabled || loading;
  const icon = iconName ? <Ionicons name={iconName} size={15} color={look.ink} /> : null;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={title}
      accessibilityState={{ disabled: off, busy: loading }}
      onPress={onPress}
      disabled={off}
      style={({ pressed }) => [
        styles.pill,
        { backgroundColor: look.bg },
        tone === 'white' ? styles.pillOutline : null,
        off && styles.pillOff,
        pressed && { opacity: 0.85 },
      ]}
    >
      {loading ? <ActivityIndicator size="small" color={look.ink} /> : iconAfter ? null : icon}
      <Text style={[styles.pillText, { color: look.ink }]}>{title}</Text>
      {!loading && iconAfter ? icon : null}
    </Pressable>
  );
}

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
      <View style={styles.hero}>
        <View style={styles.heroShape} />
        <View style={styles.heroIcon}>
          <Ionicons name="business" size={22} color={TONES.lavender.ink} />
        </View>
        <View style={{ flex: 1, gap: 2 }}>
          <Text style={styles.heroEyebrow}>CLINIC DIRECTORY</Text>
          <Text style={styles.lead}>Every clinic on the platform. A clinic without a clinic administrator is shown as Unassigned.</Text>
        </View>
        {list ? (
          <View style={styles.heroCount} accessible accessibilityLabel={`${list.totalCount} clinics`}>
            <Text style={styles.heroCountValue}>{Number(list.totalCount ?? 0).toLocaleString()}</Text>
            <Text style={styles.heroCountLabel}>{query.search ? 'matching' : 'clinics'}</Text>
          </View>
        ) : null}
      </View>
      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}

      {form.open ? (
        <View style={[styles.panel, styles.createPanel]}>
          <View style={styles.panelHead}>
            <View style={[styles.panelIcon, { backgroundColor: ui.card }]}>
              <Ionicons name="add" size={18} color={TONES.sage.ink} />
            </View>
            <Text style={styles.panelTitle}>New clinic</Text>
          </View>
          <Field label="Clinic name" value={form.name} onChangeText={edit('name')} maxLength={CLINIC_LIMITS.nameMax} error={form.errors.name} />
          <Field label="Address (optional)" value={form.address} onChangeText={edit('address')} maxLength={CLINIC_LIMITS.addressMax} error={form.errors.address} />
          <View style={styles.infoNote}>
            <Ionicons name="information-circle-outline" size={15} color={TONES.sand.ink} />
            <Text style={styles.infoText}>Billing starts the month after creation. A clinic administrator is assigned separately.</Text>
          </View>
          <View style={styles.actionRow}>
            <Pill title="Cancel" onPress={() => setForm({ open: false, name: '', address: '', errors: {} })} disabled={busy} />
            <Pill title="Create clinic" iconName="checkmark" tone="sage" onPress={create} loading={busy} disabled={busy} />
          </View>
        </View>
      ) : (
        !forbidden ? (
          <Pressable
            accessibilityRole="button"
            accessibilityLabel="Create clinic"
            onPress={() => { setMessage(null); setForm((current) => ({ ...current, open: true })); }}
            style={({ pressed }) => [styles.createTile, pressed && { opacity: 0.85 }]}
          >
            <View style={styles.panelIcon}>
              <Ionicons name="add" size={18} color={TONES.sage.ink} />
            </View>
            <View style={{ flex: 1 }}>
              <Text style={styles.panelTitle}>Create clinic</Text>
              <Text style={styles.note}>Add a clinic; assign its administrator afterwards.</Text>
            </View>
            <Ionicons name="chevron-forward" size={18} color={TONES.sage.ink} />
          </Pressable>
        ) : null
      )}

      <View style={styles.panel}>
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
        <Pill title="Search" iconName="search-outline" tone="mist" onPress={search} disabled={data.loading} />
      </View>

      {forbidden ? <MessageBox kind="warning" title={CLINIC_MESSAGES.forbidden} /> : null}
      {data.loading && !list ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading clinics" /> : null}
      {data.error && !forbidden ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={data.error.title || CLINIC_MESSAGES.listFailed} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}
      {list ? <Text style={styles.subhead}>{clinicPageLabel(list)}</Text> : null}
      {list && list.items.length === 0 ? (
        <View style={styles.emptyCard}>
          <Ionicons name="business-outline" size={20} color={TONES.lavender.ink} />
          <Text style={styles.empty}>{emptyClinicMessage(query)}</Text>
        </View>
      ) : null}

      {list?.items.map((clinic) => (
        <View key={clinic.clinicId} style={styles.card}>
          {(() => {
            const assigned = clinicTone(clinic) === 'success';
            const look = assigned ? TONES.sage : TONES.sand;
            return (
              <>
                <View style={[styles.accent, { backgroundColor: look.bg }]} />
                <View style={styles.nameRow}>
                  <View style={[styles.clinicIcon, { backgroundColor: look.bg }]}>
                    <Ionicons name="business-outline" size={19} color={look.ink} />
                  </View>
                  <Text style={styles.name}>{clinic.name}</Text>
                  <Text style={[styles.tag, { backgroundColor: look.bg, color: look.ink }]}>{clinic.managerStatus}</Text>
                </View>
                <View style={styles.meta}>
                  {clinicRows(clinic).map(([label, value]) => (
                    <View key={label} style={styles.line} accessible accessibilityLabel={`${label}: ${value}`}>
                      <Ionicons name={ROW_ICONS[label] ?? 'information-circle-outline'} size={14} color={ui.muted} style={{ marginTop: 2 }} />
                      <Text style={styles.lineLabel}>{label}</Text>
                      <Text style={styles.lineValue}>{value}</Text>
                    </View>
                  ))}
                </View>
              </>
            );
          })()}
          {picker === clinic.clinicId ? (
            <ManagerPicker
              clinic={clinic}
              busy={assigning}
              onAssign={(manager) => assign(clinic, manager)}
              onCancel={() => setPicker(null)}
              onExpired={expired}
            />
          ) : assignmentAction(clinic) ? (
            <Pill
              title={actionLabel(assignmentAction(clinic))}
              iconName="swap-horizontal-outline"
              tone="lavender"
              onPress={() => { setMessage(null); setPicker(clinic.clinicId); }}
              disabled={assigning || data.loading}
            />
          ) : null}
        </View>
      ))}

      {list && (list.hasPrevious || list.hasNext) ? (
        <View style={styles.pager}>
          <Pill title="Previous page" iconName="chevron-back" onPress={() => goToPage(list.page - 1)} disabled={!list.hasPrevious || data.loading} />
          <Text style={styles.pageNumber}>Page {list.page}</Text>
          <Pill title="Next page" iconName="chevron-forward" iconAfter onPress={() => goToPage(list.page + 1)} disabled={!list.hasNext || data.loading} />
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
      <View style={styles.pickerHead}>
        <Ionicons name="swap-horizontal" size={15} color={TONES.lavender.ink} />
        <Text style={styles.pickerTitle}>Manager reassignment</Text>
      </View>
      <View style={styles.swap}>
        <View style={styles.swapSide} accessible accessibilityLabel={`Current manager: ${currentManagerLabel(clinic)}`}>
          <Text style={styles.swapLabel}>Current manager</Text>
          <Text style={styles.swapValue}>{currentManagerLabel(clinic)}</Text>
        </View>
        <Ionicons name="arrow-forward" size={16} color={TONES.lavender.ink} />
        <View
          style={[styles.swapSide, selected ? styles.swapSideOn : null]}
          accessible
          accessibilityLabel={`New manager: ${selected ? selected.displayName : 'Not chosen'}`}
        >
          <Text style={styles.swapLabel}>New manager</Text>
          <Text style={[styles.swapValue, selected ? null : styles.swapPlaceholder]}>{selected ? selected.displayName : 'Not chosen'}</Text>
        </View>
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
      <Pill title="Search" iconName="search-outline" tone="mist" onPress={search} disabled={data.loading || busy} />
      {data.loading ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading clinic administrators" /> : null}
      {data.error ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={data.error.forbidden ? ASSIGN_MESSAGES.forbidden : data.error.title || ASSIGN_MESSAGES.managersFailed} />
          {data.error.forbidden ? null : <GhostButton title="Try again" onPress={load} />}
        </>
      ) : null}
      {list && managers.length === 0 ? (
        <View style={styles.infoNote}>
          <Ionicons name="alert-circle-outline" size={15} color={TONES.sand.ink} />
          <Text style={styles.infoText}>{emptyManagersMessage(query.search)}</Text>
        </View>
      ) : null}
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
              <Ionicons name={on ? 'radio-button-on' : 'radio-button-off'} size={18} color={on ? TONES.sage.ink : ui.muted} />
              <View style={{ flex: 1, minWidth: 0 }}>
                <Text style={styles.choiceName}>{manager.displayName}</Text>
                <Text style={styles.choiceEmail}>{manager.email}</Text>
              </View>
            </Pressable>
          );
        })}
      </View>
      {list && (list.hasPrevious || list.hasNext) ? (
        <View style={styles.pager}>
          <Pill title="Previous" iconName="chevron-back" onPress={() => { setSelected(null); setQuery((current) => ({ ...current, page: current.page - 1 })); }} disabled={!list.hasPrevious || data.loading || busy} />
          <Pill title="Next" iconName="chevron-forward" iconAfter onPress={() => { setSelected(null); setQuery((current) => ({ ...current, page: current.page + 1 })); }} disabled={!list.hasNext || data.loading || busy} />
        </View>
      ) : null}
      <View style={styles.actionRow}>
        <Pill title="Cancel" onPress={onCancel} disabled={busy} />
        <Pill title={actionLabel(assignmentAction(clinic))} iconName="checkmark" tone="sage" onPress={() => onAssign(selected)} loading={busy} disabled={!selected || busy} />
      </View>
    </View>
  );
}

const styles = StyleSheet.create({
  hero: { flexDirection: 'row', alignItems: 'center', gap: 12, padding: 16, borderRadius: 24, backgroundColor: ui.lavender, overflow: 'hidden' },
  heroShape: { position: 'absolute', right: -40, top: -50, width: 160, height: 160, borderRadius: 80, backgroundColor: 'rgba(255,255,255,0.4)' },
  heroIcon: { width: 44, height: 44, borderRadius: 15, backgroundColor: 'rgba(255,255,255,0.8)', alignItems: 'center', justifyContent: 'center' },
  heroEyebrow: { fontFamily: font.bold, fontSize: 10, letterSpacing: 0.8, color: TONES.lavender.ink },
  lead: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.ink },
  heroCount: { alignItems: 'center', minWidth: 60, paddingVertical: 8, paddingHorizontal: 10, borderRadius: 18, backgroundColor: ui.card },
  heroCountValue: { fontFamily: font.bold, fontSize: 22, color: TONES.lavender.ink, letterSpacing: -0.5 },
  heroCountLabel: { fontFamily: font.medium, fontSize: 10, color: ui.muted },
  panel: { gap: 10, padding: 14, borderRadius: 20, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  createPanel: { backgroundColor: '#F6FAF3', borderColor: ui.sage },
  panelHead: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  panelIcon: { width: 34, height: 34, borderRadius: 12, backgroundColor: ui.sage, alignItems: 'center', justifyContent: 'center' },
  panelTitle: { fontFamily: font.bold, fontSize: 15, color: ui.ink },
  createTile: { flexDirection: 'row', alignItems: 'center', gap: 12, padding: 14, borderRadius: 20, borderWidth: 1, borderColor: ui.sage, backgroundColor: '#F6FAF3' },
  infoNote: { flexDirection: 'row', alignItems: 'flex-start', gap: 8, padding: 10, borderRadius: 14, backgroundColor: ui.sand },
  infoText: { flex: 1, fontFamily: font.medium, fontSize: 12, lineHeight: 17, color: TONES.sand.ink },
  actionRow: { flexDirection: 'row', justifyContent: 'flex-end', flexWrap: 'wrap', gap: 8 },
  pill: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 6, minHeight: 40, paddingHorizontal: 16, borderRadius: 999 },
  pillOutline: { borderWidth: 1, borderColor: ui.lineStrong },
  pillOff: { opacity: 0.4 },
  pillText: { fontFamily: font.semibold, fontSize: 13 },
  note: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  subhead: { fontFamily: font.semibold, fontSize: 12, color: ui.muted, paddingHorizontal: 2 },
  emptyCard: { alignItems: 'center', gap: 8, padding: 20, borderRadius: 20, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  empty: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted, textAlign: 'center' },
  card: { gap: 12, paddingVertical: 14, paddingRight: 14, paddingLeft: 18, borderRadius: 22, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card, overflow: 'hidden' },
  accent: { position: 'absolute', left: 0, top: 0, bottom: 0, width: 5 },
  nameRow: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  clinicIcon: { width: 40, height: 40, borderRadius: 14, alignItems: 'center', justifyContent: 'center' },
  name: { flex: 1, fontFamily: font.bold, fontSize: 15, color: ui.ink, letterSpacing: -0.2 },
  tag: { fontFamily: font.semibold, fontSize: 11, borderRadius: 999, paddingHorizontal: 9, paddingVertical: 3, overflow: 'hidden' },
  meta: { gap: 6, paddingVertical: 10, paddingHorizontal: 12, borderRadius: 14, backgroundColor: ui.page, borderWidth: 1, borderColor: ui.line },
  line: { flexDirection: 'row', alignItems: 'flex-start', gap: 8 },
  lineLabel: { width: 96, fontFamily: font.regular, fontSize: 12, lineHeight: 18, color: ui.muted },
  lineValue: { flex: 1, minWidth: 0, fontFamily: font.medium, fontSize: 13, lineHeight: 18, color: ui.ink },
  pager: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8, marginTop: 4 },
  pageNumber: { fontFamily: font.semibold, fontSize: 13, color: ui.inkSoft },
  picker: { gap: 10, padding: 12, borderRadius: 18, backgroundColor: '#F8F5FD', borderWidth: 1, borderColor: ui.lavender },
  pickerHead: { flexDirection: 'row', alignItems: 'center', gap: 6 },
  pickerTitle: { fontFamily: font.bold, fontSize: 13, color: TONES.lavender.ink },
  swap: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  swapSide: { flex: 1, minWidth: 0, gap: 2, padding: 10, borderRadius: 14, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  swapSideOn: { backgroundColor: ui.sage, borderColor: ui.sage },
  swapLabel: { fontFamily: font.medium, fontSize: 10, color: ui.muted, textTransform: 'uppercase', letterSpacing: 0.4 },
  swapValue: { fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  swapPlaceholder: { color: ui.muted, fontFamily: font.regular },
  choices: { gap: 6 },
  choice: { flexDirection: 'row', alignItems: 'center', gap: 10, padding: 10, borderRadius: 14, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  choiceSelected: { borderColor: TONES.sage.ink, backgroundColor: ui.sage },
  choiceName: { fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  choiceEmail: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
});
