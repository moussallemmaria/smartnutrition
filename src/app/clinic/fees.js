import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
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
import { colors, radius } from '../../theme';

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
        <Text style={styles.testNoticeText}>{PLATFORM_FEE_MESSAGES.testWarning}</Text>
      </View>

      {view.kind === 'loading' ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading platform fees" /> : null}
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
          <Text style={styles.section}>This month</Text>
          {fees.current ? (
            <FeeCard item={fees.current} highlighted />
          ) : (
            <Text style={styles.empty}>{fees.notice || PLATFORM_FEE_MESSAGES.noFees}</Text>
          )}
          <View style={styles.notice}>
            <Text style={styles.noticeText}>{PLATFORM_FEE_MESSAGES.dueNote}</Text>
            <Text style={styles.noticeText}>{PLATFORM_FEE_MESSAGES.operationsNote}</Text>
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

          <Text style={styles.section}>Fee history</Text>
          {view.empty ? <Text style={styles.empty}>{PLATFORM_FEE_MESSAGES.noFees}</Text> : null}
          {fees.fees.map((item) => (
            <FeeCard
              key={item.feeId}
              item={item}
              selected={item.feeId === selectedFeeId}
              onSelect={item.canPay && item.feeId !== selectedFeeId ? () => { setSelectedFeeId(item.feeId); setAttempt(null); } : null}
            />
          ))}

          <GhostButton title="Open payment records" onPress={() => router.push('/payments')} />
          <Text style={styles.detail}>Fee payments and their confirmations are also listed in Payments.</Text>
        </>
      ) : null}
    </ScreenShell>
  );
}

function FeeCard({ item, highlighted = false, selected = false, onSelect = null }) {
  const tone = statusTone(item);
  return (
    <View
      style={[styles.card, highlighted ? styles.cardHighlighted : null, selected ? styles.cardSelected : null]}
      accessible={false}
    >
      <View style={styles.nameRow}>
        <Text style={styles.name}>{item.periodLabel}</Text>
        <Text style={[styles.tag, styles[`tag_${tone}`]]} accessibilityLabel={`Status: ${item.displayStatus}`}>
          {item.displayStatus}
        </Text>
      </View>
      <Text style={styles.detail}>{feeSummary(item)}</Text>
      {feeRows(item).filter(([label]) => label !== 'Billing period' && label !== 'Status').map(([label, value]) => (
        <View key={label} style={styles.line} accessible accessibilityLabel={`${label}: ${value}`}>
          <Text style={styles.lineLabel}>{label}</Text>
          <Text style={styles.lineValue}>{value}</Text>
        </View>
      ))}
      {item.status === 'Waived' ? <Text style={styles.detail}>{PLATFORM_FEE_MESSAGES.waived}</Text> : null}
      {item.receiptAvailable ? (
        <GhostButton title="View receipt" onPress={() => router.push(`/payments/${item.paymentId}`)} />
      ) : null}
      {onSelect ? <GhostButton title={`Pay ${item.periodLabel}`} onPress={onSelect} /> : null}
    </View>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 8 },
  testNotice: { borderRadius: radius.input, padding: 12, marginBottom: 8, backgroundColor: colors.yellow, borderWidth: 1, borderColor: colors.warning },
  testNoticeText: { fontSize: 15, fontWeight: '800', color: colors.warning, textAlign: 'center' },
  section: { fontSize: 16, fontWeight: '700', color: colors.text, marginTop: 16, marginBottom: 8 },
  empty: { fontSize: 14, lineHeight: 20, color: colors.muted, marginVertical: 8 },
  notice: { borderRadius: radius.input, padding: 10, marginVertical: 8, gap: 4, backgroundColor: colors.background, borderWidth: 1, borderColor: colors.border },
  noticeText: { fontSize: 13, lineHeight: 18, color: colors.text },
  card: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.input, padding: 12, gap: 6, marginBottom: 8, backgroundColor: colors.white },
  cardHighlighted: { borderColor: colors.focus },
  cardSelected: { borderColor: colors.focus, borderWidth: 2 },
  nameRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8, flexWrap: 'wrap' },
  name: { fontSize: 16, fontWeight: '700', color: colors.text },
  amount: { fontSize: 24, fontWeight: '700', color: colors.text },
  tag: { fontSize: 12, fontWeight: '700', color: colors.text, borderRadius: radius.pill, paddingHorizontal: 8, paddingVertical: 2, overflow: 'hidden' },
  tag_pending: { backgroundColor: colors.blue },
  tag_failed: { backgroundColor: colors.yellow, color: colors.warning },
  tag_success: { backgroundColor: colors.green },
  tag_neutral: { backgroundColor: colors.lavender },
  line: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'baseline', gap: 12 },
  lineLabel: { flexShrink: 1, fontSize: 14, color: colors.text },
  lineValue: { fontSize: 14, fontWeight: '700', color: colors.text },
  detail: { fontSize: 13, lineHeight: 18, color: colors.muted },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginVertical: 4 },
  chip: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.card, paddingHorizontal: 12, paddingVertical: 8, backgroundColor: colors.white },
  chipSelected: { borderColor: colors.focus, backgroundColor: colors.green },
  chipText: { fontSize: 14, color: colors.text },
  chipTextSelected: { fontWeight: '600' },
});
