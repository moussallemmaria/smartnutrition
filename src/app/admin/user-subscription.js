import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Alert, Platform, StyleSheet, Text, View } from 'react-native';
import { changeUserSubscription, getUserSubscription } from '../../api/adminSubscription';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  ADMIN_SUBSCRIPTION_MESSAGES,
  REASON_MAX,
  describeAdminSubscriptionResult,
  describeViewState,
  validateReason,
} from '../../lib/adminSubscriptionUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

/** Asks before a change; resolves true only when confirmed (as on the Users screen). */
function confirmAction({ title, body, confirm }) {
  if (Platform.OS === 'web') {
    return Promise.resolve(typeof window !== 'undefined' && window.confirm(body));
  }
  return new Promise((resolve) => {
    Alert.alert(title, body, [
      { text: 'Go back', style: 'cancel', onPress: () => resolve(false) },
      { text: confirm, style: 'destructive', onPress: () => resolve(true) },
    ], { cancelable: true, onDismiss: () => resolve(false) });
  });
}

// FR-083 (proposed) Phase 2: a System Administrator views one regular user's subscription (plan, status, dates,
// renewal, Paid/Granted history), grants one month of Premium or cancels Premium now (no refund), with a required
// reason that the server keeps in the audit log. Opened from the Users screen. Whether anything is shown or offered
// depends only on the server's answer to GET .../subscription (platform admin, not your own account, regular user);
// the route's name is a label and nothing more.
export default function AdminUserSubscriptionScreen() {
  const params = useLocalSearchParams();
  const userId = typeof params.userId === 'string' ? params.userId : '';
  const name = typeof params.name === 'string' && params.name.trim() ? params.name.trim().slice(0, 120) : 'This user';
  const [data, setData] = useState({ loading: true, result: null });
  const [reason, setReason] = useState('');
  const [reasonError, setReasonError] = useState(null);
  const [busy, setBusy] = useState(null);
  const [message, setMessage] = useState(null);
  const running = useRef(false);
  const generation = useRef(0);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    const run = ++generation.current;
    setData((current) => ({ ...current, loading: true }));
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    const result = await getUserSubscription(session.accessToken, userId);
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await expired();
      return;
    }
    setData({ loading: false, result });
  }, [expired, userId]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const state = describeViewState(data);

  const run = async (action) => {
    if (running.current || state.kind !== 'ready') return;
    const checked = validateReason(reason);
    if (!checked.ok) {
      setReasonError(checked.error);
      return;
    }
    setReasonError(null);
    const confirmed = await confirmAction(
      action === 'grant'
        ? { title: 'Grant Premium?', body: `Give ${name} one month of Premium? ${ADMIN_SUBSCRIPTION_MESSAGES.oneMonth}`, confirm: 'Grant' }
        : { title: 'Cancel Premium?', body: `End Premium for ${name} now? ${ADMIN_SUBSCRIPTION_MESSAGES.noRefund}`, confirm: 'Cancel Premium' },
    );
    if (!confirmed) return;
    running.current = true;
    setBusy(action);
    setMessage(null);
    const session = await loadSession();
    const result = session
      ? await changeUserSubscription(session.accessToken, userId, action, checked.value)
      : { status: 401, body: null, networkError: null };
    running.current = false;
    setBusy(null);
    const outcome = describeAdminSubscriptionResult(result, action);
    if (outcome.unauthorized) {
      await expired();
      return;
    }
    if (outcome.change) setReason('');
    setMessage({ kind: outcome.kind, title: outcome.title });
    // The displayed subscription is always re-read from the server (never patched locally).
    if (outcome.refresh || outcome.forbidden) await load();
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/admin/users'));
  const view = state.kind === 'ready' ? state.view : null;

  return (
    <ScreenShell title="Subscription" onBack={back}>
      <Text style={styles.lead}>{name}</Text>

      {state.kind === 'loading' ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading the subscription" /> : null}
      {state.kind === 'forbidden' || state.kind === 'refused' ? <MessageBox kind="warning" title={state.title} /> : null}
      {state.kind === 'error' ? (
        <>
          <MessageBox kind="danger" title={state.title} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}

      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}

      {view ? (
        <View style={{ gap: 10 }}>
          <View style={styles.card}>
            {view.rows.map(([label, value]) => (
              <View key={label} style={styles.line} accessible accessibilityLabel={`${label}: ${value}`}>
                <Text style={styles.lineLabel}>{label}</Text>
                <Text style={styles.lineValue}>{value}</Text>
              </View>
            ))}
          </View>

          <Field
            label="Reason (kept in the audit log)"
            value={reason}
            onChangeText={(value) => {
              setReason(value);
              setReasonError(null);
            }}
            maxLength={REASON_MAX}
            multiline
            error={reasonError}
          />
          <Text style={styles.note}>{ADMIN_SUBSCRIPTION_MESSAGES.oneMonth}</Text>
          <PrimaryButton
            title="Grant one month of Premium"
            onPress={() => run('grant')}
            loading={busy === 'grant'}
            disabled={Boolean(busy) || data.loading}
            showArrow={false}
          />
          {view.actions.includes('cancel') ? (
            <>
              <Text style={styles.note}>{ADMIN_SUBSCRIPTION_MESSAGES.noRefund}</Text>
              <GhostButton title="Cancel Premium now" onPress={() => run('cancel')} disabled={Boolean(busy) || data.loading} />
            </>
          ) : null}

          <Text style={styles.subhead}>History</Text>
          {view.historyEmpty ? <Text style={styles.note}>{view.historyEmpty}</Text> : null}
          {view.history.map((row) => (
            <View key={row.key} style={styles.historyRow}>
              <View style={{ flexShrink: 1, gap: 2 }}>
                <Text style={styles.detail}>{row.range}</Text>
                {row.note ? <Text style={styles.note}>{row.note}</Text> : null}
              </View>
              <Text style={[styles.tag, row.source === 'Granted' ? styles.tagGranted : styles.tagPaid]}>{row.sourceLabel}</Text>
            </View>
          ))}
        </View>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 16, fontWeight: '700', color: colors.text, marginBottom: 8 },
  note: { fontSize: 13, lineHeight: 18, color: colors.muted },
  subhead: { fontSize: 13, fontWeight: '700', color: colors.muted, marginTop: 12 },
  card: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.input, padding: 12, gap: 6, backgroundColor: colors.white },
  line: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'baseline', gap: 12 },
  lineLabel: { flexShrink: 0, fontSize: 14, color: colors.text },
  lineValue: { flexShrink: 1, fontSize: 14, fontWeight: '700', color: colors.text, textAlign: 'right' },
  historyRow: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', paddingVertical: 6, gap: 8 },
  detail: { fontSize: 14, color: colors.text },
  tag: { fontSize: 12, fontWeight: '700', color: colors.text, borderRadius: radius.pill, paddingHorizontal: 8, paddingVertical: 2, overflow: 'hidden' },
  tagGranted: { backgroundColor: colors.green },
  tagPaid: { backgroundColor: colors.blue },
});
