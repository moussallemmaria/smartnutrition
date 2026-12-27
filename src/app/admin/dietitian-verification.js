import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Alert, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import { decideDietitianVerification, listDietitianVerification } from '../../api/adminDietitianVerification';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox } from '../../components/ui';
import { TONES } from '../../components/modern';
import {
  FILTERS,
  MESSAGES,
  actionsFor,
  applyDecision,
  confirmText,
  reviewRows,
  successText,
  viewState,
} from '../../lib/adminDietitianVerificationUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

// Display colours for the verification statuses (the statuses come from the server).
const STATUS_LOOKS = { Pending: 'sand', Verified: 'sage', Rejected: 'blush' };
const ROW_ICONS = {
  'E-mail': 'mail-outline',
  Specialization: 'ribbon-outline',
  Languages: 'language-outline',
  'Visit modes': 'videocam-outline',
  Affiliation: 'business-outline',
  'Consultation price': 'cash-outline',
  Account: 'person-circle-outline',
};
const initialsOf = (name) =>
  String(name ?? '')
    .trim()
    .split(/\s+/)
    .slice(0, 2)
    .map((part) => part.charAt(0).toUpperCase())
    .join('');

// A compact pastel pill button (sage = primary, blush = reject).
function Pill({ title, iconName, tone = 'white', onPress, disabled = false, loading = false }) {
  const look = TONES[tone] ?? TONES.white;
  const off = disabled || loading;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={title}
      accessibilityState={{ disabled: off, busy: loading }}
      onPress={onPress}
      disabled={off}
      style={({ pressed }) => [styles.pill, { backgroundColor: look.bg }, tone === 'white' ? styles.pillOutline : null, off && styles.pillOff, pressed && { opacity: 0.85 }]}
    >
      {loading ? <ActivityIndicator size="small" color={look.ink} /> : iconName ? <Ionicons name={iconName} size={15} color={look.ink} /> : null}
      <Text style={[styles.pillText, { color: look.ink }]}>{title}</Text>
    </Pressable>
  );
}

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
      <View style={styles.hero}>
        <View style={styles.heroShape} />
        <View style={styles.heroIcon}>
          <Ionicons name="shield-checkmark" size={22} color={TONES.sage.ink} />
        </View>
        <View style={{ flex: 1, gap: 2 }}>
          <Text style={styles.heroEyebrow}>DIETITIAN VERIFICATION</Text>
          <Text style={styles.lead}>
            Review dietitian accounts. Only Verified dietitians appear in the directory and can be booked. Verify or reject
            a Pending dietitian; the decision is final and recorded in the audit log.
          </Text>
        </View>
        {list ? (
          <View style={styles.heroCount} accessible accessibilityLabel={`${list.pendingCount} waiting for verification`}>
            <Text style={styles.heroCountValue}>{Number(list.pendingCount ?? 0).toLocaleString()}</Text>
            <Text style={styles.heroCountLabel}>waiting</Text>
          </View>
        ) : null}
      </View>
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
              {on ? <Ionicons name="checkmark" size={13} color={TONES.sage.ink} /> : null}
              <Text style={[styles.chipText, on ? styles.chipTextSelected : null]}>{option.label}</Text>
            </Pressable>
          );
        })}
      </View>
      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
      {view.kind === 'forbidden' ? <MessageBox kind="warning" title={MESSAGES.forbidden} /> : null}
      {view.kind === 'loading' || (data.loading && !list && view.kind !== 'error' && view.kind !== 'forbidden') ? (
        <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading dietitians" />
      ) : null}
      {view.kind === 'error' ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={view.message} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}
      {view.kind === 'empty' ? (
        <View style={styles.emptyCard}>
          <View style={styles.emptyIcon}>
            <Ionicons name={filter === 'Pending' ? 'shield-checkmark' : 'search-outline'} size={24} color={TONES.sage.ink} />
          </View>
          <Text style={styles.emptyTitle}>{view.message}</Text>
          <Text style={styles.emptyBody}>
            {filter === 'Pending' ? 'Dietitians who still need a decision will appear here.' : 'Try another status to see more dietitians.'}
          </Text>
        </View>
      ) : null}

      {view.kind === 'list' ? list.items.map((item) => {
        const actions = actionsFor(item);
        return (
          <View key={item.dietitianId} style={styles.card}>
            {(() => {
              const look = TONES[STATUS_LOOKS[item.verificationStatus] ?? 'mist'];
              return (
                <>
                  <View style={[styles.accent, { backgroundColor: look.bg }]} />
                  <View style={styles.nameRow}>
                    <View style={styles.avatar}>
                      <Text style={styles.avatarText}>{initialsOf(item.fullName) || '?'}</Text>
                    </View>
                    <View style={{ flex: 1, minWidth: 0, gap: 2 }}>
                      <Text style={styles.name}>{item.fullName}</Text>
                      {item.specialization ? <Text style={styles.specialization}>{item.specialization}</Text> : null}
                    </View>
                    <Text style={[styles.tag, { backgroundColor: look.bg, color: look.ink }]}>{item.verificationStatus}</Text>
                  </View>
                </>
              );
            })()}
            <View style={styles.meta}>
              {reviewRows(item).map(([label, value], index) => (
                <View key={label} style={[styles.line, index > 0 ? styles.lineDivider : null]} accessible accessibilityLabel={`${label}: ${value}`}>
                  <Ionicons name={ROW_ICONS[label] ?? 'information-circle-outline'} size={14} color={ui.muted} style={{ marginTop: 1 }} />
                  <Text style={styles.lineLabel}>{label}</Text>
                  <Text style={styles.lineValue}>{value}</Text>
                </View>
              ))}
            </View>
            {actions.length ? (
              <View style={styles.actionRow}>
                {actions.includes('reject') ? (
                  <Pill title="Reject" iconName="close-circle-outline" tone="blush" onPress={() => decide(item, 'reject')} disabled={Boolean(busyId)} />
                ) : null}
                {actions.includes('verify') ? (
                  <Pill
                    title="Verify"
                    iconName="shield-checkmark-outline"
                    tone="sage"
                    onPress={() => decide(item, 'verify')}
                    loading={busyId === item.dietitianId}
                    disabled={Boolean(busyId)}
                  />
                ) : null}
              </View>
            ) : null}
            {item.verificationStatus === 'Pending' && actions.length === 0 ? (
              <Text style={styles.note}>{MESSAGES.cannotDecide}</Text>
            ) : null}
          </View>
        );
      }) : null}
      <View style={{ height: 16 }} />
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  hero: { flexDirection: 'row', alignItems: 'center', gap: 12, padding: 16, borderRadius: 24, backgroundColor: ui.sage, overflow: 'hidden' },
  heroShape: { position: 'absolute', right: -40, top: -50, width: 160, height: 160, borderRadius: 80, backgroundColor: 'rgba(255,255,255,0.45)' },
  heroIcon: { width: 44, height: 44, borderRadius: 15, backgroundColor: 'rgba(255,255,255,0.8)', alignItems: 'center', justifyContent: 'center' },
  heroEyebrow: { fontFamily: font.bold, fontSize: 10, letterSpacing: 0.8, color: TONES.sage.ink },
  lead: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.ink },
  heroCount: { alignItems: 'center', minWidth: 60, paddingVertical: 8, paddingHorizontal: 10, borderRadius: 18, backgroundColor: ui.card },
  heroCountValue: { fontFamily: font.bold, fontSize: 22, color: TONES.sage.ink, letterSpacing: -0.5 },
  heroCountLabel: { fontFamily: font.medium, fontSize: 10, color: ui.muted },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 6 },
  chip: { flexDirection: 'row', alignItems: 'center', gap: 4, paddingHorizontal: 14, paddingVertical: 7, borderRadius: 999, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  chipSelected: { borderColor: TONES.sage.ink, backgroundColor: ui.sage },
  chipText: { fontFamily: font.medium, fontSize: 13, color: ui.inkSoft },
  chipTextSelected: { fontFamily: font.semibold, color: TONES.sage.ink },
  emptyCard: { alignItems: 'center', gap: 6, paddingVertical: 24, paddingHorizontal: 24, borderRadius: 22, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  emptyIcon: { width: 52, height: 52, borderRadius: 26, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.sage, marginBottom: 4 },
  emptyTitle: { fontFamily: font.bold, fontSize: 15, color: ui.ink, textAlign: 'center' },
  emptyBody: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted, textAlign: 'center' },
  note: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  card: { gap: 12, paddingVertical: 14, paddingRight: 14, paddingLeft: 18, borderRadius: 22, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card, overflow: 'hidden' },
  accent: { position: 'absolute', left: 0, top: 0, bottom: 0, width: 5 },
  nameRow: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  avatar: { width: 46, height: 46, borderRadius: 15, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.lavender },
  avatarText: { fontFamily: font.bold, fontSize: 15, color: TONES.lavender.ink },
  name: { fontFamily: font.bold, fontSize: 15, color: ui.ink, letterSpacing: -0.2 },
  specialization: { fontFamily: font.medium, fontSize: 12, color: TONES.lavender.ink },
  tag: { alignSelf: 'flex-start', fontFamily: font.semibold, fontSize: 11, borderRadius: 999, paddingHorizontal: 9, paddingVertical: 3, overflow: 'hidden' },
  meta: { paddingHorizontal: 12, borderRadius: 14, backgroundColor: ui.page, borderWidth: 1, borderColor: ui.line },
  line: { flexDirection: 'row', alignItems: 'flex-start', gap: 8, paddingVertical: 7 },
  lineDivider: { borderTopWidth: 1, borderTopColor: ui.line },
  lineLabel: { width: 104, fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  lineValue: { flex: 1, minWidth: 0, fontFamily: font.medium, fontSize: 13, lineHeight: 17, color: ui.ink },
  actionRow: { flexDirection: 'row', justifyContent: 'flex-end', flexWrap: 'wrap', gap: 8, paddingTop: 10, borderTopWidth: 1, borderTopColor: ui.line },
  pill: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 6, minHeight: 40, paddingHorizontal: 14, borderRadius: 999 },
  pillOutline: { borderWidth: 1, borderColor: ui.lineStrong },
  pillOff: { opacity: 0.4 },
  pillText: { fontFamily: font.semibold, fontSize: 13 },
});
