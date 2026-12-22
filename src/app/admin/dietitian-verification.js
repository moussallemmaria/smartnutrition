import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Alert, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import { decideDietitianVerification, listDietitianVerification } from '../../api/adminDietitianVerification';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  FILTERS,
  MESSAGES,
  actionsFor,
  applyDecision,
  confirmText,
  reviewRows,
  statusTone,
  successText,
  viewState,
} from '../../lib/adminDietitianVerificationUi';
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

// FR-078 Dietitian Verification (System Administrator): review dietitians and decide Pending ones
// (Pending → Verified or Pending → Rejected). The server accepts only the stored Admin role, re-checks every rule and
// records each decision in the audit log; a decided status cannot be decided again here.
export default function AdminDietitianVerificationScreen() {
  const [filter, setFilter] = useState('Pending');
  const [data, setData] = useState({ loading: true, value: null, error: null });
  const [message, setMessage] = useState(null);
  const [busyId, setBusyId] = useState(null);
  const busy = useRef(false);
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
    const result = await listDietitianVerification(access, filter);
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

  const decide = async (item, decision) => {
    // One decision at a time; a second tap while saving does nothing.
    if (busy.current) return;
    const title = decision === 'verify' ? 'Verify dietitian?' : 'Reject dietitian?';
    const action = decision === 'verify' ? 'Verify' : 'Reject';
    if (!(await confirmAction(title, confirmText(item, decision), action))) return;
    busy.current = true;
    setBusyId(item.dietitianId);
    setMessage(null);
    try {
      const access = await token();
      if (!access) return;
      const result = await decideDietitianVerification(access, item.dietitianId, decision);
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setMessage({ kind: result.kind || 'danger', title: result.title });
        if (result.conflict || result.notFound) await load();
        return;
      }
      setData((current) => ({ ...current, value: applyDecision(current.value, result.value, filter) }));
      setMessage({ kind: 'success', title: successText(result.value, decision) });
      await load();
    } finally {
      busy.current = false;
      setBusyId(null);
    }
  };

  const list = data.value;
  const view = viewState(data, filter);

  return (
    <ScreenShell title="Dietitian verification" onBack={back}>
      <Text style={styles.lead}>
        Review dietitian accounts. Only Verified dietitians appear in the directory and can be booked. Verify or reject
        a Pending dietitian; the decision is final and recorded in the audit log.
      </Text>
      {list ? <Text style={styles.subhead}>{list.pendingCount} waiting for verification</Text> : null}
      <View style={styles.chips} accessibilityRole="radiogroup" accessibilityLabel="Status filter">
        {FILTERS.map((option) => {
          const on = option.value === filter;
          return (
            <Pressable
              key={option.label}
              accessibilityRole="radio"
              accessibilityState={{ selected: on }}
              onPress={() => { setFilter(option.value); setMessage(null); }}
              disabled={Boolean(busyId)}
              style={[styles.chip, on ? styles.chipSelected : null]}
            >
              <Text style={[styles.chipText, on ? styles.chipTextSelected : null]}>{option.label}</Text>
            </Pressable>
          );
        })}
      </View>
      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
      {view.kind === 'forbidden' ? <MessageBox kind="warning" title={MESSAGES.forbidden} /> : null}
      {view.kind === 'loading' || (data.loading && !list && view.kind !== 'error' && view.kind !== 'forbidden') ? (
        <ActivityIndicator color={colors.text} accessibilityLabel="Loading dietitians" />
      ) : null}
      {view.kind === 'error' ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={view.message} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}
      {view.kind === 'empty' ? <Text style={styles.empty}>{view.message}</Text> : null}

      {view.kind === 'list' ? list.items.map((item) => {
        const actions = actionsFor(item);
        return (
          <View key={item.dietitianId} style={styles.card}>
            <View style={styles.nameRow}>
              <Text style={styles.name}>{item.fullName}</Text>
              <Text style={[styles.tag, styles[`tag_${statusTone(item.verificationStatus)}`]]}>{item.verificationStatus}</Text>
            </View>
            {reviewRows(item).map(([label, value]) => (
              <View key={label} style={styles.line} accessible accessibilityLabel={`${label}: ${value}`}>
                <Text style={styles.lineLabel}>{label}</Text>
                <Text style={styles.lineValue}>{value}</Text>
              </View>
            ))}
            {actions.includes('verify') ? (
              <PrimaryButton
                title="Verify"
                onPress={() => decide(item, 'verify')}
                loading={busyId === item.dietitianId}
                disabled={Boolean(busyId)}
              />
            ) : null}
            {actions.includes('reject') ? (
              <GhostButton title="Reject" onPress={() => decide(item, 'reject')} disabled={Boolean(busyId)} />
            ) : null}
            {item.verificationStatus === 'Pending' && actions.length === 0 ? (
              <Text style={styles.note}>{MESSAGES.cannotDecide}</Text>
            ) : null}
          </View>
        );
      }) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 8 },
  subhead: { fontSize: 13, fontWeight: '700', color: colors.muted, marginTop: 4 },
  empty: { fontSize: 14, lineHeight: 20, color: colors.muted, marginVertical: 8 },
  note: { fontSize: 13, lineHeight: 18, color: colors.muted },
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
