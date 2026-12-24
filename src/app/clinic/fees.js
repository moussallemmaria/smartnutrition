import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import Ionicons from '@expo/vector-icons/Ionicons';
import * as WebBrowser from 'expo-web-browser';
import { useCallback, useEffect, useRef, useState } from 'react';
import { ActivityIndicator, Alert, AppState, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import { listManagedClinics } from '../../api/clinicAdmin';
import { listPaymentMethods } from '../../api/payments';
import {
  cancelFeePayment,
  getClinicPlatformFees,
  getCurrentFeePayment,
  startFeePayment,
  verifyFeePayment,
} from '../../api/platformFees';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { IconBadge, PillButton, TONES } from '../../components/modern';
import { API_BASE_URL } from '../../config';
import { chooseClinic, CLINIC_ADMIN_MESSAGES } from '../../lib/clinicAdminUi';
import { openCheckoutUrl } from '../../lib/paymentCheckout';
import * as returnStore from '../../lib/paymentReturnStore';
import { checkoutUrl } from '../../lib/paymentUi';
import {
  PLATFORM_FEE_MESSAGES,
  describeClinicFeesState,
  describeFeeAttempt,
  feeAmount,
  feeRows,
  feeSummary,
  statusTone,
} from '../../lib/platformFeeUi';
import { clearSession, loadSession } from '../../session';
import { colors, font, radius, ui } from '../../theme';

const FEE_TONES = {
  pending: { bg: ui.mist, ink: TONES.mist.ink, icon: 'time-outline' },
  failed: { bg: ui.blush, ink: TONES.blush.ink, icon: 'alert-circle-outline' },
  success: { bg: ui.sage, ink: TONES.sage.ink, icon: 'checkmark-circle-outline' },
  neutral: { bg: ui.lavender, ink: TONES.lavender.ink, icon: 'receipt-outline' },
};

function confirmCancel() {
  if (Platform.OS === 'web') {
    return Promise.resolve(typeof window !== 'undefined' && window.confirm(PLATFORM_FEE_MESSAGES.cancelConfirm));
  }
  return new Promise((resolve) => {
    Alert.alert('Cancel payment?', PLATFORM_FEE_MESSAGES.cancelConfirm, [
      { text: 'Keep payment', style: 'cancel', onPress: () => resolve(false) },
      { text: 'Cancel payment', style: 'destructive', onPress: () => resolve(true) },
    ], { cancelable: true, onDismiss: () => resolve(false) });
  });
}

// FR-075 Platform Clinic Fee for the clinic administrator (BR-077 to BR-094): one selected clinic, its monthly fees,
// test payment with the FR-069 simulated methods, and receipts through FR-070 Payments. The amount always comes from
// the stored fee; Paid is shown only after the server has verified the payment. There is no editing or waiving here.
export default function ClinicFeesScreen() {
  const params = useLocalSearchParams();
  const requestedId = typeof params.clinicId === 'string' ? params.clinicId : null;
  const clinicRef = useRef(requestedId);
  const [clinicId, setClinicId] = useState(requestedId);
  const [state, setState] = useState({ loading: true, fees: null, error: null, noClinic: false });
  const [methods, setMethods] = useState(null);
  const [selectedFeeId, setSelectedFeeId] = useState(null);
  const [method, setMethod] = useState(null);
  const [attempt, setAttempt] = useState(null);
  const [busy, setBusy] = useState(null);
  const [message, setMessage] = useState(null);
  const awaitingReturn = useRef(null);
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

  const verify = useCallback(async (feeId, paymentId) => {
    const access = await token();
    if (!access || !clinicRef.current) return null;
    const result = await verifyFeePayment(access, clinicRef.current, feeId, paymentId);
    if (result.unauthorized) {
      await expired();
      return null;
    }
    if (!result.ok) {
      setMessage({ kind: result.kind || 'danger', title: result.title || PLATFORM_FEE_MESSAGES.verifyFailed });
      return null;
    }
    returnStore.clearPendingFeeReturn(feeId);
    setAttempt(result.value);
    return result.value;
  }, [token, expired]);

  const load = useCallback(async ({ keepMessage = false } = {}) => {
    const run = ++generation.current;
    setState((current) => ({ ...current, loading: true, error: null }));
    if (!keepMessage) setMessage(null);
    const access = await token();
    if (!access) return;
    let id = clinicRef.current;
    if (!id) {
      const list = await listManagedClinics(access);
      if (run !== generation.current) return;
      if (list.unauthorized) {
        await expired();
        return;
      }
      if (!list.ok) {
        setState({ loading: false, fees: null, error: list, noClinic: false });
        return;
      }
      id = chooseClinic(list.clinics, null)?.clinicId ?? null;
      if (!id) {
        setState({ loading: false, fees: null, error: null, noClinic: true });
        return;
      }
      clinicRef.current = id;
      setClinicId(id);
    }
    const [result, methodList] = await Promise.all([getClinicPlatformFees(access, id), listPaymentMethods(access)]);
    if (run !== generation.current) return;
    if (result.unauthorized || methodList.unauthorized) {
      await expired();
      return;
    }
    setMethods(methodList.ok ? methodList.methods : { available: false, message: methodList.title, methods: [] });
    if (!result.ok) {
      setState({ loading: false, fees: null, error: result, noClinic: false });
      return;
    }
    const fees = result.value;
    setState({ loading: false, fees, error: null, noClinic: false });
    const payable = fees.fees.filter((item) => item.canPay);
    setSelectedFeeId((current) =>
      payable.some((item) => item.feeId === current)
        ? current
        : (fees.current?.canPay ? fees.current.feeId : payable[payable.length - 1]?.feeId) ?? null);
    // A payment still in progress is checked once on open; nothing is started automatically.
    const inProgress = fees.fees.find((item) => item.paymentInProgress);
    if (inProgress) {
      const current = await getCurrentFeePayment(access, id, inProgress.feeId);
      if (run !== generation.current) return;
      if (current.ok && current.value.status === 'Pending') {
        const checked = await verify(inProgress.feeId, current.value.paymentId);
        if (checked && checked.status !== 'Pending' && run === generation.current) {
          const again = await getClinicPlatformFees(access, id);
          if (again.ok && run === generation.current) setState({ loading: false, fees: again.value, error: null, noClinic: false });
        }
      }
    }
  }, [token, expired, verify]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  // Coming back from the browser (or the web tab) only verifies; it never starts a payment.
  useEffect(() => {
    const subscription = AppState.addEventListener('change', async (next) => {
      const open = awaitingReturn.current;
      if (next !== 'active' || !open) return;
      awaitingReturn.current = null;
      setBusy('verify');
      await verify(open.feeId, open.paymentId);
      setBusy(null);
      await load({ keepMessage: true });
    });
    return () => subscription.remove();
  }, [verify, load]);

  const fees = state.fees;
  const view = describeClinicFeesState({ loading: state.loading, error: state.error, fees, clinicId });
  const selected = fees?.fees.find((item) => item.feeId === selectedFeeId) || null;
  const enabledMethods = methods?.available ? methods.methods : [];
  const chosenMethod = enabledMethods.find((item) => item.method === method)?.method ?? enabledMethods[0]?.method ?? null;
  const attemptView = describeFeeAttempt(attempt && attempt.feeId === selected?.feeId ? attempt : null);
  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));

  const pay = async () => {
    if (!selected || !chosenMethod || busy) return;
    setBusy('start');
    setMessage(null);
    const access = await token();
    if (!access) return;
    const result = await startFeePayment(access, clinicRef.current, selected.feeId, chosenMethod);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setBusy(null);
      setMessage({ kind: result.kind || 'danger', title: result.title || PLATFORM_FEE_MESSAGES.startFailed });
      if (result.conflict) await load({ keepMessage: true });
      return;
    }
    const started = result.value;
    setAttempt({ ...started, checkoutPath: null });
    const url = checkoutUrl(API_BASE_URL, started.checkoutPath);
    if (!url) {
      setBusy(null);
      setMessage({ kind: 'danger', title: PLATFORM_FEE_MESSAGES.checkoutLinkInvalid });
      return;
    }
    returnStore.setPendingFeeReturn({ clinicId: clinicRef.current, feeId: started.feeId, paymentId: started.paymentId });
    const outcome = await openCheckoutUrl(url, {
      platform: Platform.OS,
      webBrowser: WebBrowser,
      openWindow: Platform.OS === 'web' && typeof window !== 'undefined' ? window.open.bind(window) : null,
    }).catch(() => ({ type: 'error' }));
    if (outcome?.type === 'opened') {
      awaitingReturn.current = { feeId: started.feeId, paymentId: started.paymentId };
      setBusy(null);
      setMessage({ kind: 'warning', title: PLATFORM_FEE_MESSAGES.webReturn });
      return;
    }
    if (outcome?.type === 'blocked') {
      returnStore.clearPendingFeeReturn(started.feeId);
      setBusy(null);
      setMessage({ kind: 'warning', title: PLATFORM_FEE_MESSAGES.popupBlocked });
      return;
    }
    // Return link, closed browser or error: all only mean "check now".
    setBusy('verify');
    await verify(started.feeId, started.paymentId);
    setBusy(null);
    await load({ keepMessage: true });
  };

  const checkStatus = async () => {
    if (!attempt || busy) return;
    setBusy('verify');
    await verify(attempt.feeId, attempt.paymentId);
    setBusy(null);
    await load({ keepMessage: true });
  };

  const cancel = async () => {
    if (!attempt || busy || !(await confirmCancel())) return;
    setBusy('cancel');
    const access = await token();
    if (!access) return;
    const result = await cancelFeePayment(access, clinicRef.current, attempt.feeId, attempt.paymentId);
    setBusy(null);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (result.ok) {
      returnStore.clearPendingFeeReturn(attempt.feeId);
      setAttempt(result.value);
    } else setMessage({ kind: result.kind || 'danger', title: result.title });
    await load({ keepMessage: true });
  };

  const pendingAttempt = attempt && attempt.status === 'Pending' && attempt.feeId === selected?.feeId;

  return (
    <ScreenShell title="Platform fee" onBack={back}>
      <Text style={styles.lead}>
        The monthly SmartNutrition platform fee for {fees?.clinicName || 'your clinic'}. Amounts are set by the platform and
        are in USD.
      </Text>

      <View style={styles.testNotice} accessible accessibilityRole="alert">
        <Ionicons name="flask-outline" size={18} color={TONES.sand.ink} style={{ marginTop: 1 }} />
        <Text style={styles.testNoticeText}>{PLATFORM_FEE_MESSAGES.testWarning}</Text>
      </View>

      {view.kind === 'loading' ? <ActivityIndicator color={ui.sageInk} style={{ marginTop: 12 }} accessibilityLabel="Loading platform fees" /> : null}
      {view.kind === 'error' ? (
        <>
          <MessageBox {...view.message} />
          <GhostButton title="Try again" onPress={() => load()} />
        </>
      ) : null}
      {state.noClinic ? (
        <MessageBox kind="warning" title={CLINIC_ADMIN_MESSAGES.noClinicTitle} errors={[CLINIC_ADMIN_MESSAGES.noClinicBody]} />
      ) : null}
      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}

      {view.kind === 'ready' ? (
        <>
          <SectionTitle icon="calendar-outline" title="This month" />
          {fees.current ? (
            <FeeCard item={fees.current} highlighted />
          ) : (
            <View style={styles.monthEmpty}>
              <IconBadge iconName="hourglass-outline" tone="white" size={40} />
              <Text style={styles.monthEmptyText}>{fees.notice || PLATFORM_FEE_MESSAGES.noFees}</Text>
            </View>
          )}
          <View style={styles.notice}>
            <View style={styles.ruleRow}>
              <View style={[styles.ruleIcon, { backgroundColor: ui.sand }]}>
                <Ionicons name="calendar-number-outline" size={14} color={TONES.sand.ink} />
              </View>
              <Text style={styles.noticeText}>{PLATFORM_FEE_MESSAGES.dueNote}</Text>
            </View>
            <View style={styles.ruleRow}>
              <View style={[styles.ruleIcon, { backgroundColor: ui.sage }]}>
                <Ionicons name="shield-checkmark-outline" size={14} color={TONES.sage.ink} />
              </View>
              <Text style={styles.noticeText}>{PLATFORM_FEE_MESSAGES.operationsNote}</Text>
            </View>
          </View>

          {selected ? (
            <View style={styles.card}>
              <Text style={styles.name}>Pay {selected.periodLabel}</Text>
              <Text style={styles.amount}>{feeAmount(selected.amount, selected.currency)}</Text>
              {methods && !methods.available ? <MessageBox kind="warning" title={methods.message} /> : null}
              {enabledMethods.length > 0 && !pendingAttempt ? (
                <View style={styles.chips} accessibilityRole="radiogroup">
                  {enabledMethods.map((item) => {
                    const on = item.method === chosenMethod;
                    return (
                      <Pressable
                        key={item.method}
                        accessibilityRole="radio"
                        accessibilityState={{ selected: on }}
                        onPress={() => setMethod(item.method)}
                        style={[styles.chip, on ? styles.chipSelected : null]}
                      >
                        <Text style={[styles.chipText, on ? styles.chipTextSelected : null]}>{item.label}</Text>
                      </Pressable>
                    );
                  })}
                </View>
              ) : null}
              {attemptView ? <MessageBox kind={attemptView.kind} title={attemptView.title} /> : null}
              {pendingAttempt ? (
                <>
                  <GhostButton title={busy === 'verify' ? 'Checking…' : 'Check payment status'} onPress={checkStatus} disabled={Boolean(busy)} />
                  <GhostButton title={busy === 'cancel' ? 'Cancelling…' : 'Cancel this payment'} onPress={cancel} disabled={Boolean(busy)} />
                </>
              ) : (
                <PrimaryButton
                  title={selected.paymentInProgress ? 'Continue test payment' : `Pay ${feeAmount(selected.amount, selected.currency)} (test)`}
                  onPress={pay}
                  loading={busy === 'start' || busy === 'verify'}
                  disabled={!chosenMethod || Boolean(busy)}
                />
              )}
            </View>
          ) : null}

          <SectionTitle icon="time-outline" title="Fee history" />
          {view.empty ? (
            <View style={styles.emptyCard}>
              <IconBadge iconName="receipt-outline" tone="lavender" size={42} />
              <Text style={styles.emptyText}>{PLATFORM_FEE_MESSAGES.noFees}</Text>
            </View>
          ) : null}
          {fees.fees.map((item) => (
            <FeeCard
              key={item.feeId}
              item={item}
              selected={item.feeId === selectedFeeId}
              onSelect={item.canPay && item.feeId !== selectedFeeId ? () => { setSelectedFeeId(item.feeId); setAttempt(null); } : null}
            />
          ))}

          <Pressable
            accessibilityRole="button"
            onPress={() => router.push('/payments')}
            style={({ pressed }) => [styles.records, pressed && { opacity: 0.85 }]}
          >
            <Ionicons name="receipt-outline" size={17} color={TONES.lavender.ink} />
            <Text style={styles.recordsText}>Open payment records</Text>
          </Pressable>
          <Text style={styles.footnote}>Fee payments and their confirmations are also listed in Payments.</Text>
        </>
      ) : null}
    </ScreenShell>
  );
}

function FeeCard({ item, highlighted = false, selected = false, onSelect = null }) {
  const tone = statusTone(item);
  const look = FEE_TONES[tone] ?? FEE_TONES.neutral;
  return (
    <View
      style={[styles.card, highlighted ? styles.cardHighlighted : null, selected ? styles.cardSelected : null]}
      accessible={false}
    >
      <View style={styles.nameRow}>
        <View style={[styles.feeIcon, { backgroundColor: look.bg }]}>
          <Ionicons name={look.icon} size={18} color={look.ink} />
        </View>
        <View style={{ flex: 1, minWidth: 0 }}>
          <Text style={styles.name}>{item.periodLabel}</Text>
          <Text style={styles.summaryText}>{feeSummary(item)}</Text>
        </View>
        <Text style={[styles.tag, { backgroundColor: look.bg, color: look.ink }]} accessibilityLabel={`Status: ${item.displayStatus}`}>
          {item.displayStatus}
        </Text>
      </View>
      {feeRows(item).filter(([label]) => label !== 'Billing period' && label !== 'Status').map(([label, value], index) => (
        <View key={label} style={[styles.line, index === 0 ? styles.lineFirst : null]} accessible accessibilityLabel={`${label}: ${value}`}>
          <Text style={styles.lineLabel}>{label}</Text>
          <Text style={styles.lineValue}>{value}</Text>
        </View>
      ))}
      {item.status === 'Waived' ? <Text style={styles.detail}>{PLATFORM_FEE_MESSAGES.waived}</Text> : null}
      {item.receiptAvailable ? (
        <PillButton title="View receipt" onPress={() => router.push(`/payments/${item.paymentId}`)} light />
      ) : null}
      {onSelect ? <PillButton title={`Pay ${item.periodLabel}`} onPress={onSelect} /> : null}
    </View>
  );
}

function SectionTitle({ icon, title }) {
  return (
    <View style={styles.sectionRow}>
      <Ionicons name={icon} size={15} color={ui.inkSoft} />
      <Text style={styles.section} accessibilityRole="header">
        {title}
      </Text>
    </View>
  );
}

const styles = StyleSheet.create({
  lead: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted },
  testNotice: { flexDirection: 'row', alignItems: 'flex-start', gap: 10, paddingVertical: 12, paddingHorizontal: 14, borderRadius: 16, backgroundColor: '#FBF1D2', borderWidth: 1, borderColor: '#E7D49A' },
  testNoticeText: { flex: 1, fontFamily: font.bold, fontSize: 13, lineHeight: 19, color: TONES.sand.ink },
  sectionRow: { flexDirection: 'row', alignItems: 'center', gap: 6, marginTop: 6 },
  section: { fontFamily: font.bold, fontSize: 15, color: ui.ink },
  empty: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted },
  monthEmpty: { flexDirection: 'row', alignItems: 'center', gap: 12, padding: 14, borderRadius: 20, backgroundColor: ui.lavender },
  monthEmptyText: { flex: 1, fontFamily: font.medium, fontSize: 13, lineHeight: 19, color: TONES.lavender.ink },
  emptyCard: { alignItems: 'center', gap: 8, paddingVertical: 20, paddingHorizontal: 22, borderRadius: 22, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  emptyText: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted, textAlign: 'center' },
  notice: { gap: 10, padding: 12, borderRadius: 18, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  ruleRow: { flexDirection: 'row', alignItems: 'flex-start', gap: 10 },
  ruleIcon: { width: 26, height: 26, borderRadius: 13, alignItems: 'center', justifyContent: 'center' },
  noticeText: { flex: 1, fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.inkSoft, paddingTop: 4 },
  card: { gap: 8, padding: 14, borderRadius: 22, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  cardHighlighted: { borderColor: TONES.sage.ink },
  cardSelected: { borderColor: TONES.sage.ink, borderWidth: 2 },
  nameRow: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  feeIcon: { width: 40, height: 40, borderRadius: 20, alignItems: 'center', justifyContent: 'center' },
  name: { fontFamily: font.bold, fontSize: 16, color: ui.ink, letterSpacing: -0.2 },
  summaryText: { fontFamily: font.regular, fontSize: 12, color: ui.muted, marginTop: 1 },
  amount: { fontFamily: font.bold, fontSize: 26, color: ui.ink, letterSpacing: -0.4 },
  tag: { fontFamily: font.semibold, fontSize: 11, borderRadius: 999, paddingHorizontal: 9, paddingVertical: 3, overflow: 'hidden' },
  line: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'baseline', gap: 12 },
  lineFirst: { paddingTop: 10, borderTopWidth: 1, borderTopColor: ui.line },
  lineLabel: { flexShrink: 1, fontFamily: font.regular, fontSize: 13, color: ui.inkSoft },
  lineValue: { fontFamily: font.bold, fontSize: 13, color: ui.ink },
  detail: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  footnote: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted, textAlign: 'center' },
  records: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 8, minHeight: 50, marginTop: 4, borderRadius: 999, backgroundColor: ui.lavender },
  recordsText: { fontFamily: font.semibold, fontSize: 15, color: TONES.lavender.ink },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginVertical: 4 },
  chip: { paddingHorizontal: 12, paddingVertical: 7, borderRadius: 999, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  chipSelected: { backgroundColor: ui.ink, borderColor: ui.ink },
  chipText: { fontFamily: font.medium, fontSize: 13, color: ui.ink },
  chipTextSelected: { color: ui.card },
});
