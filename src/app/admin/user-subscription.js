import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Alert, Platform, Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import { changeUserSubscription, getUserSubscription } from '../../api/adminSubscription';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox } from '../../components/ui';
import { TONES } from '../../components/modern';
import {
  ADMIN_SUBSCRIPTION_MESSAGES,
  REASON_MAX,
  describeAdminSubscriptionResult,
  describeViewState,
  validateReason,
} from '../../lib/adminSubscriptionUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

const initialsOf = (text) =>
  String(text ?? '')
    .trim()
    .split(/\s+/)
    .slice(0, 2)
    .map((part) => part.charAt(0).toUpperCase())
    .join('');
// Icons for the server-described summary rows (labels come from describeAdminView).
const ROW_ICONS = {
  'Premium since': 'play-circle-outline',
  'Last started': 'play-circle-outline',
  'Premium until': 'flag-outline',
  'Last ended': 'flag-outline',
  'Renewal available now': 'refresh-outline',
};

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
      <View style={styles.person}>
        <View style={styles.avatar}>
          <Text style={styles.avatarText}>{initialsOf(name) || '?'}</Text>
        </View>
        <View style={{ flex: 1, minWidth: 0 }}>
          <Text style={styles.lead}>{name}</Text>
          <Text style={styles.personNote}>Subscription management</Text>
        </View>
      </View>

      {state.kind === 'loading' ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading the subscription" /> : null}
      {state.kind === 'forbidden' || state.kind === 'refused' ? <MessageBox kind="warning" title={state.title} /> : null}
      {state.kind === 'error' ? (
        <>
          <MessageBox kind="danger" title={state.title} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}

      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}

      {view ? (
        <View style={{ gap: 14 }}>
          {(() => {
            // Premium is on exactly when the server's view offers cancellation.
            const premium = view.actions.includes('cancel');
            const [plan, status, ...details] = view.rows;
            const look = premium ? TONES.lavender : TONES.sand;
            return (
              <View style={[styles.summary, { backgroundColor: look.bg }]}>
                <View style={styles.summaryShape} />
                <View style={styles.summaryTop}>
                  <View style={styles.summaryIcon}>
                    <Ionicons name={premium ? 'diamond' : 'leaf-outline'} size={22} color={look.ink} />
                  </View>
                  <View style={{ flex: 1, minWidth: 0 }} accessible accessibilityLabel={`${plan[0]}: ${plan[1]}`}>
                    <Text style={[styles.summaryEyebrow, { color: look.ink }]}>CURRENT PLAN</Text>
                    <Text style={styles.summaryPlan}>{plan[1]}</Text>
                  </View>
                </View>
                <View style={styles.statusPill} accessible accessibilityLabel={`${status[0]}: ${status[1]}`}>
                  <View style={[styles.statusDot, { backgroundColor: premium ? TONES.sage.ink : TONES.sand.ink }]} />
                  <Text style={styles.statusText}>{status[1]}</Text>
                </View>
                {details.length ? (
                  <View style={styles.details}>
                    {details.map(([label, value], index) => (
                      <View
                        key={label}
                        style={[styles.line, index > 0 ? styles.lineDivider : null]}
                        accessible
                        accessibilityLabel={`${label}: ${value}`}
                      >
                        <Ionicons name={ROW_ICONS[label] ?? 'information-circle-outline'} size={15} color={look.ink} />
                        <Text style={styles.lineLabel}>{label}</Text>
                        <Text style={styles.lineValue}>{value}</Text>
                      </View>
                    ))}
                  </View>
                ) : null}
              </View>
            );
          })()}

          <View style={styles.section}>
            <View style={styles.sectionHead}>
              <Ionicons name="document-text-outline" size={16} color={TONES.mist.ink} />
              <Text style={styles.sectionTitle}>Reason (kept in the audit log)</Text>
            </View>
            <TextInput
              accessibilityLabel="Reason (kept in the audit log)"
              style={[styles.reason, reasonError ? styles.reasonError : null]}
              value={reason}
              onChangeText={(value) => {
                setReason(value);
                setReasonError(null);
              }}
              maxLength={REASON_MAX}
              multiline
              textAlignVertical="top"
              placeholder="Why is this change being made?"
              placeholderTextColor={ui.muted}
            />
            <View style={styles.reasonFoot}>
              {reasonError ? (
                <Text style={styles.errorText} accessibilityLiveRegion="polite">
                  {reasonError}
                </Text>
              ) : (
                <Text style={styles.note}>Required for both actions.</Text>
              )}
              <Text style={styles.counter}>
                {reason.length}/{REASON_MAX}
              </Text>
            </View>
          </View>

          <View style={[styles.section, styles.grantSection]}>
            <View style={styles.sectionHead}>
              <Ionicons name="add-circle-outline" size={16} color={TONES.sage.ink} />
              <Text style={styles.sectionTitle}>Grant Premium</Text>
            </View>
            <Text style={styles.note}>{ADMIN_SUBSCRIPTION_MESSAGES.oneMonth}</Text>
            <ActionButton
              title="Grant one month of Premium"
              iconName="diamond-outline"
              tone="grant"
              onPress={() => run('grant')}
              loading={busy === 'grant'}
              disabled={Boolean(busy) || data.loading}
            />
          </View>

          {view.actions.includes('cancel') ? (
            <View style={[styles.section, styles.cancelSection]}>
              <View style={styles.sectionHead}>
                <Ionicons name="warning-outline" size={16} color={TONES.blush.ink} />
                <Text style={[styles.sectionTitle, { color: TONES.blush.ink }]}>Cancel Premium</Text>
              </View>
              <Text style={styles.note}>{ADMIN_SUBSCRIPTION_MESSAGES.noRefund}</Text>
              <ActionButton
                title="Cancel Premium now"
                iconName="close-circle-outline"
                tone="cancel"
                onPress={() => run('cancel')}
                loading={busy === 'cancel'}
                disabled={Boolean(busy) || data.loading}
              />
            </View>
          ) : null}

          <View style={styles.historyHead}>
            <Text style={styles.subhead}>History</Text>
            {view.history.length ? <Text style={styles.counter}>{view.history.length} {view.history.length === 1 ? 'period' : 'periods'}</Text> : null}
          </View>
          {view.historyEmpty ? (
            <View style={styles.emptyCard}>
              <Ionicons name="time-outline" size={18} color={ui.muted} />
              <Text style={styles.note}>{view.historyEmpty}</Text>
            </View>
          ) : null}
          {view.history.length ? (
            <View style={styles.timeline}>
              {view.history.map((row, index) => {
                const tone = row.source === 'Granted' ? TONES.sage : TONES.mist;
                const last = index === view.history.length - 1;
                return (
                  <View key={row.key} style={styles.historyRow}>
                    <View style={styles.rail}>
                      <View style={[styles.railDot, { backgroundColor: tone.bg, borderColor: tone.ink }]} />
                      {!last ? <View style={styles.railLine} /> : null}
                    </View>
                    <View style={[styles.historyCard, last ? null : { marginBottom: 8 }]}>
                      <View style={{ flex: 1, minWidth: 0, gap: 2 }}>
                        <Text style={styles.detail}>{row.range}</Text>
                        {row.note ? <Text style={styles.note}>{row.note}</Text> : null}
                      </View>
                      <Text style={[styles.tag, { backgroundColor: tone.bg, color: tone.ink }]}>{row.sourceLabel}</Text>
                    </View>
                  </View>
                );
              })}
            </View>
          ) : null}
        </View>
      ) : null}
    </ScreenShell>
  );
}

function ActionButton({ title, iconName, tone, onPress, loading, disabled }) {
  const grant = tone === 'grant';
  const ink = grant ? TONES.sage.ink : TONES.blush.ink;
  const off = disabled || loading;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={title}
      accessibilityState={{ disabled: off, busy: loading }}
      onPress={onPress}
      disabled={off}
      style={({ pressed }) => [grant ? styles.grantButton : styles.cancelButton, off && { opacity: 0.5 }, pressed && { opacity: 0.85 }]}
    >
      {loading ? <ActivityIndicator size="small" color={ink} /> : <Ionicons name={iconName} size={17} color={ink} />}
      <Text style={[styles.buttonText, { color: ink }]}>{title}</Text>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  person: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  avatar: { width: 48, height: 48, borderRadius: 16, backgroundColor: ui.sage, alignItems: 'center', justifyContent: 'center' },
  avatarText: { fontFamily: font.bold, fontSize: 16, color: TONES.sage.ink },
  lead: { fontFamily: font.bold, fontSize: 18, color: ui.ink, letterSpacing: -0.3 },
  personNote: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  summary: { gap: 12, padding: 16, borderRadius: 24, overflow: 'hidden' },
  summaryShape: { position: 'absolute', right: -50, top: -60, width: 170, height: 170, borderRadius: 85, backgroundColor: 'rgba(255,255,255,0.35)' },
  summaryTop: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  summaryIcon: { width: 46, height: 46, borderRadius: 16, backgroundColor: 'rgba(255,255,255,0.8)', alignItems: 'center', justifyContent: 'center' },
  summaryEyebrow: { fontFamily: font.bold, fontSize: 10, letterSpacing: 0.8 },
  summaryPlan: { fontFamily: font.bold, fontSize: 24, color: ui.ink, letterSpacing: -0.5 },
  statusPill: { flexDirection: 'row', alignItems: 'center', alignSelf: 'flex-start', gap: 6, paddingVertical: 6, paddingHorizontal: 12, borderRadius: 999, backgroundColor: 'rgba(255,255,255,0.85)' },
  statusDot: { width: 8, height: 8, borderRadius: 4 },
  statusText: { fontFamily: font.semibold, fontSize: 12, color: ui.ink },
  details: { paddingHorizontal: 12, borderRadius: 16, backgroundColor: 'rgba(255,255,255,0.7)' },
  line: { flexDirection: 'row', alignItems: 'center', gap: 8, paddingVertical: 10 },
  lineDivider: { borderTopWidth: 1, borderTopColor: ui.line },
  lineLabel: { flex: 1, fontFamily: font.regular, fontSize: 13, color: ui.inkSoft },
  lineValue: { fontFamily: font.semibold, fontSize: 13, color: ui.ink, textAlign: 'right' },
  section: { gap: 10, padding: 14, borderRadius: 20, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  grantSection: { borderColor: ui.sage },
  cancelSection: { backgroundColor: '#FFF8F8', borderColor: ui.blush },
  sectionHead: { flexDirection: 'row', alignItems: 'center', gap: 6 },
  sectionTitle: { flex: 1, fontFamily: font.bold, fontSize: 14, color: ui.ink },
  reason: { minHeight: 84, padding: 12, borderRadius: 14, borderWidth: 1, borderColor: ui.lineStrong, backgroundColor: ui.page, fontFamily: font.regular, fontSize: 14, color: ui.ink },
  reasonError: { borderColor: TONES.blush.ink },
  reasonFoot: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8 },
  errorText: { flex: 1, fontFamily: font.medium, fontSize: 12, color: TONES.blush.ink },
  counter: { fontFamily: font.medium, fontSize: 11, color: ui.muted },
  note: { flexShrink: 1, fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  grantButton: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 8, minHeight: 48, borderRadius: 999, backgroundColor: ui.sage },
  cancelButton: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 8, minHeight: 44, borderRadius: 999, borderWidth: 1, borderColor: TONES.blush.ink, backgroundColor: ui.card },
  buttonText: { fontFamily: font.semibold, fontSize: 14 },
  historyHead: { flexDirection: 'row', alignItems: 'baseline', justifyContent: 'space-between', marginTop: 4 },
  subhead: { fontFamily: font.bold, fontSize: 15, color: ui.ink },
  emptyCard: { flexDirection: 'row', alignItems: 'center', gap: 8, padding: 14, borderRadius: 18, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  timeline: { gap: 0 },
  historyRow: { flexDirection: 'row', gap: 10 },
  rail: { width: 14, alignItems: 'center', paddingTop: 16 },
  railDot: { width: 12, height: 12, borderRadius: 6, borderWidth: 1.5 },
  railLine: { flex: 1, width: 2, marginTop: 2, backgroundColor: ui.line },
  historyCard: { flex: 1, flexDirection: 'row', alignItems: 'center', gap: 8, paddingVertical: 12, paddingHorizontal: 14, borderRadius: 16, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  detail: { fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  tag: { fontFamily: font.semibold, fontSize: 11, borderRadius: 999, paddingHorizontal: 9, paddingVertical: 3, overflow: 'hidden' },
});
