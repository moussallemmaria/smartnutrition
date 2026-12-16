import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Alert, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import {
  approveDietitianApplication,
  listDietitianApplications,
  rejectDietitianApplication,
} from '../../api/dietitianApplications';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  LIMITS,
  MESSAGES,
  applicationRows,
  approveConfirmText,
  rejectConfirmText,
  statusTone,
  validateRejectionReason,
} from '../../lib/dietitianApplicationUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

/** Asks before a decision; resolves true only when confirmed. */
function confirmAction(title, body, action) {
  if (Platform.OS === 'web') {
    return Promise.resolve(typeof window !== 'undefined' && window.confirm(body));
  }
  return new Promise((resolve) => {
    Alert.alert(title, body, [
      { text: 'Go back', style: 'cancel', onPress: () => resolve(false) },
      { text: action, style: 'destructive', onPress: () => resolve(true) },
    ], { cancelable: true, onDismiss: () => resolve(false) });
  });
}

const FILTERS = [
  { value: 'Pending', label: 'Pending' },
  { value: 'Approved', label: 'Approved' },
  { value: 'Rejected', label: 'Rejected' },
  { value: null, label: 'All' },
];

// FR-076 minimal System Administrator review of dietitian applications (not the full FR-077 or FR-078): list,
// "Approve & Verify" and reject with a reason. The server accepts only the stored Admin role and re-checks every rule;
// a decided application cannot be decided again.
export default function AdminDietitianApplicationsScreen() {
  const [filter, setFilter] = useState('Pending');
  const [data, setData] = useState({ loading: true, value: null, error: null });
  const [message, setMessage] = useState(null);
  const [rejecting, setRejecting] = useState({ id: null, reason: '', error: null });
  const [busyId, setBusyId] = useState(null);
  const generation = useRef(0);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const token = useCallback(async () => {
    const session = await loadSession();
    if (!session) await expired();
    return session?.accessToken ?? null;
  }, [expired]);

  const load = useCallback(async () => {
    const run = ++generation.current;
    setData((current) => ({ ...current, loading: true, error: null }));
    const access = await token();
    if (!access) return;
    const result = await listDietitianApplications(access, filter);
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await expired();
      return;
    }
    setData({ loading: false, value: result.ok ? result.value : null, error: result.ok ? null : result });
  }, [filter, token, expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));

  const finish = async (result, success) => {
    if (result.unauthorized) {
      await expired();
      return false;
    }
    if (!result.ok) {
      setMessage({ kind: result.kind || 'danger', title: result.title });
      if (result.conflict || result.notFound) await load();
      return false;
    }
    setMessage({ kind: 'success', title: success(result.value) });
    await load();
    return true;
  };

  const approve = async (item) => {
    if (busyId) return;
    if (!(await confirmAction('Approve & Verify?', approveConfirmText(item), 'Approve & Verify'))) return;
    setBusyId(item.applicationId);
    setMessage(null);
    try {
      const access = await token();
      if (!access) return;
      const result = await approveDietitianApplication(access, item.applicationId);
      await finish(result, (value) => `${value.fullName} is now a verified independent dietitian.`);
    } finally {
      setBusyId(null);
    }
  };

  const reject = async (item) => {
    if (busyId) return;
    const checked = validateRejectionReason(rejecting.reason);
    if (!checked.ok) {
      setRejecting((current) => ({ ...current, error: checked.error }));
      return;
    }
    if (!(await confirmAction('Reject application?', rejectConfirmText(item), 'Reject'))) return;
    setBusyId(item.applicationId);
    setMessage(null);
    try {
      const access = await token();
      if (!access) return;
      const result = await rejectDietitianApplication(access, item.applicationId, checked.reason);
      if (!result.ok && result.fieldErrors?.reason) {
        setRejecting((current) => ({ ...current, error: result.fieldErrors.reason }));
        return;
      }
      if (await finish(result, (value) => `The application from ${value.fullName} was rejected.`)) {
        setRejecting({ id: null, reason: '', error: null });
      }
    } finally {
      setBusyId(null);
    }
  };

  const overview = data.value;
  const forbidden = data.error?.forbidden;

  return (
    <ScreenShell title="Dietitian applications" onBack={back}>
      <Text style={styles.lead}>
        Review people who registered as dietitians. Approving verifies them as independent dietitians; they can join a
        clinic later only through that clinic’s administrator.
      </Text>
      {overview ? <Text style={styles.subhead}>{overview.pendingCount} waiting for review</Text> : null}
      <View style={styles.chips} accessibilityRole="radiogroup" accessibilityLabel="Status filter">
        {FILTERS.map((option) => {
          const on = option.value === filter;
          return (
            <Pressable
              key={option.label}
              accessibilityRole="radio"
              accessibilityState={{ selected: on }}
              onPress={() => { setFilter(option.value); setMessage(null); setRejecting({ id: null, reason: '', error: null }); }}
              style={[styles.chip, on ? styles.chipSelected : null]}
            >
              <Text style={[styles.chipText, on ? styles.chipTextSelected : null]}>{option.label}</Text>
            </Pressable>
          );
        })}
      </View>
      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
      {forbidden ? <MessageBox kind="warning" title={MESSAGES.forbiddenAdmin} /> : null}
      {data.loading && !overview ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading applications" /> : null}
      {data.error && !forbidden ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={data.error.title || MESSAGES.loadFailed} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}
      {overview && overview.applications.length === 0 ? (
        <Text style={styles.empty}>{filter === 'Pending' ? 'No applications are waiting for review.' : 'No applications match this filter.'}</Text>
      ) : null}

      {overview?.applications.map((item) => (
        <View key={item.applicationId} style={styles.card}>
          <View style={styles.nameRow}>
            <Text style={styles.name}>{item.fullName}</Text>
            <Text style={[styles.tag, styles[`tag_${statusTone(item.status)}`]]}>{item.status}</Text>
          </View>
          {applicationRows(item, { admin: true }).filter(([label]) => label !== 'Name').map(([label, value]) => (
            <View key={label} style={styles.line} accessible accessibilityLabel={`${label}: ${value}`}>
              <Text style={styles.lineLabel}>{label}</Text>
              <Text style={styles.lineValue}>{value}</Text>
            </View>
          ))}
          {item.status === 'Pending' && rejecting.id !== item.applicationId ? (
            <>
              <PrimaryButton
                title="Approve & Verify"
                onPress={() => approve(item)}
                loading={busyId === item.applicationId}
                disabled={Boolean(busyId)}
              />
              <GhostButton
                title="Reject"
                onPress={() => setRejecting({ id: item.applicationId, reason: '', error: null })}
                disabled={Boolean(busyId)}
              />
            </>
          ) : null}
          {item.status === 'Pending' && rejecting.id === item.applicationId ? (
            <>
              <Field
                label="Reason for the rejection"
                value={rejecting.reason}
                onChangeText={(reason) => setRejecting((current) => ({ ...current, reason, error: null }))}
                maxLength={LIMITS.reasonMax}
                multiline
                error={rejecting.error}
                hint="The applicant sees this reason."
              />
              <PrimaryButton title="Reject application" onPress={() => reject(item)} loading={busyId === item.applicationId} disabled={Boolean(busyId)} />
              <GhostButton title="Cancel" onPress={() => setRejecting({ id: null, reason: '', error: null })} disabled={Boolean(busyId)} />
            </>
          ) : null}
        </View>
      ))}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 8 },
  subhead: { fontSize: 13, fontWeight: '700', color: colors.muted, marginTop: 4 },
  empty: { fontSize: 14, lineHeight: 20, color: colors.muted, marginVertical: 8 },
  card: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.input, padding: 12, gap: 6, marginVertical: 4, backgroundColor: colors.white },
  nameRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8, flexWrap: 'wrap' },
  name: { flexShrink: 1, fontSize: 15, fontWeight: '700', color: colors.text },
  tag: { fontSize: 12, fontWeight: '700', color: colors.text, borderRadius: radius.pill, paddingHorizontal: 8, paddingVertical: 2, overflow: 'hidden' },
  tag_pending: { backgroundColor: colors.blue },
  tag_failed: { backgroundColor: colors.yellow, color: colors.warning },
  tag_success: { backgroundColor: colors.green },
  line: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'baseline', gap: 12 },
  lineLabel: { flexShrink: 0, fontSize: 14, color: colors.text },
  lineValue: { flexShrink: 1, fontSize: 14, fontWeight: '700', color: colors.text, textAlign: 'right' },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginVertical: 6 },
  chip: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.card, paddingHorizontal: 12, paddingVertical: 8, backgroundColor: colors.white },
  chipSelected: { borderColor: colors.focus, backgroundColor: colors.green },
  chipText: { fontSize: 14, color: colors.text },
  chipTextSelected: { fontWeight: '600' },
});
