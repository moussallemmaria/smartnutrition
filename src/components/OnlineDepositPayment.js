import * as WebBrowser from 'expo-web-browser';
import { useEffect, useMemo, useRef, useState } from 'react';
import { ActivityIndicator, Alert, AppState, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import {
  cancelPaymentAttempt,
  getCurrentPaymentAttempt,
  listPaymentMethods,
  startPaymentAttempt,
  verifyPaymentAttempt,
} from '../api/payments';
import { API_BASE_URL } from '../config';
import { openCheckoutUrl } from '../lib/paymentCheckout';
import { createDepositPaymentFlow } from '../lib/paymentFlow';
import * as paymentReturnStore from '../lib/paymentReturnStore';
import { PAYMENT_MESSAGES, attemptDetailRows, canSwitchMethod, otherPaymentsNote } from '../lib/paymentUi';
import { colors, radius } from '../theme';
import { GhostButton, MessageBox, PrimaryButton } from './ui';

/** Asks before giving up an open attempt. Resolves true only when the user confirms. */
function confirmCancelAttempt() {
  if (Platform.OS === 'web') {
    return Promise.resolve(typeof window !== 'undefined' && window.confirm(PAYMENT_MESSAGES.cancelAttemptConfirm));
  }
  return new Promise((resolve) => {
    Alert.alert('Cancel payment?', PAYMENT_MESSAGES.cancelAttemptConfirm, [
      { text: 'Keep payment', style: 'cancel', onPress: () => resolve(false) },
      { text: 'Cancel payment', style: 'destructive', onPress: () => resolve(true) },
    ], { cancelable: true, onDismiss: () => resolve(false) });
  });
}

/**
 * FR-069 Phase 6. Online deposit payment for one appointment: method choice, simulated checkout,
 * return and verification. Shown only by the pay screen. Confirmation comes only from the backend.
 *
 * Props: token, appointmentId, canStart (an unexpired PendingDeposit hold), onMethods(methods),
 * onConfirmed(attempt), onAppointmentChanged(), onUnauthorized(), onBookAgain().
 */
export function OnlineDepositPayment({
  token,
  appointmentId,
  canStart,
  onMethods,
  onConfirmed,
  onAppointmentChanged,
  onUnauthorized,
  onBookAgain,
}) {
  const [state, setState] = useState(null);
  const [switchTarget, setSwitchTarget] = useState(null);
  const canStartRef = useRef(canStart);
  canStartRef.current = canStart;
  const callbacks = useRef({});
  callbacks.current = { onMethods, onConfirmed, onAppointmentChanged, onUnauthorized };

  const flow = useMemo(() => {
    if (!token || !appointmentId) return null;
    return createDepositPaymentFlow({
      api: {
        listMethods: () => listPaymentMethods(token),
        currentAttempt: (id) => getCurrentPaymentAttempt(token, id),
        startAttempt: (id, method) => startPaymentAttempt(token, id, method),
        verifyAttempt: (id, paymentId) => verifyPaymentAttempt(token, id, paymentId),
        cancelAttempt: (id, paymentId) => cancelPaymentAttempt(token, id, paymentId),
      },
      openCheckout: (url) =>
        openCheckoutUrl(url, {
          platform: Platform.OS,
          webBrowser: WebBrowser,
          openWindow: Platform.OS === 'web' && typeof window !== 'undefined' ? window.open.bind(window) : null,
        }),
      apiBaseUrl: API_BASE_URL,
      appointmentId,
      returnStore: paymentReturnStore,
      canStart: () => canStartRef.current === true,
      onChange: (next) => setState(next),
      onConfirmed: (attempt) => callbacks.current.onConfirmed?.(attempt),
      onAppointmentChanged: (attempt) => callbacks.current.onAppointmentChanged?.(attempt),
    });
  }, [token, appointmentId]);

  useEffect(() => {
    if (!flow) return undefined;
    flow.load();
    // Coming back from the browser (or another tab on web) only verifies; it never starts a payment.
    const subscription = AppState.addEventListener('change', (next) => {
      if (next === 'active') flow.onAppActive();
    });
    return () => {
      subscription.remove();
      flow.dispose();
    };
  }, [flow]);

  useEffect(() => {
    if (state?.unauthorized) callbacks.current.onUnauthorized?.();
  }, [state?.unauthorized]);

  useEffect(() => {
    if (state?.methods) callbacks.current.onMethods?.(state.methods);
  }, [state?.methods]);

  if (!flow || !state) return null;

  const busy = state.phase !== 'ready';
  const methods = state.methods;
  const attempt = state.attempt;
  const view = state.view;
  const failure = state.failure;
  const selected = methods?.methods.find((item) => item.method === state.selectedMethod) || null;
  const pending = attempt?.status === 'Pending';
  const showStart = Boolean(methods?.available) && canStart && !pending && !view?.confirmed;
  // BR-059: other enabled methods the open attempt can be switched to.
  const switchOptions =
    pending && canStart && methods?.available
      ? methods.methods.filter((option) => canSwitchMethod(attempt, methods, option.method))
      : [];
  const switchSelected = switchOptions.find((option) => option.method === switchTarget) || null;
  const othersNote = otherPaymentsNote(attempt);
  const cancelAttempt = async () => {
    if (busy) return;
    if (await confirmCancelAttempt()) flow.cancelAttempt();
  };

  if (state.phase === 'loading' && !methods) {
    return <ActivityIndicator color={colors.focus} style={{ marginTop: 16 }} />;
  }

  if (state.methodsFailure) {
    return (
      <View style={styles.stack}>
        <MessageBox kind={state.methodsFailure.kind || 'danger'} title={state.methodsFailure.title} />
        <GhostButton title="Try again" onPress={() => flow.load()} disabled={busy} />
      </View>
    );
  }

  // Online payment off: the pay screen keeps its existing behaviour; only the notice is shown here.
  if (!methods?.available) {
    return canStart ? <MessageBox kind="warning" title={methods?.message} /> : null;
  }

  return (
    <View style={styles.stack}>
      <Text style={styles.heading}>Online deposit</Text>

      {state.message ? <MessageBox kind={state.message.kind} title={state.message.title} /> : null}
      {failure ? <MessageBox kind={failure.kind || 'danger'} title={failure.title} /> : null}
      {failure?.retryAfterSeconds ? (
        <Text style={styles.muted}>You can try again in about {failure.retryAfterSeconds} seconds.</Text>
      ) : null}

      {attempt && view ? (
        <View style={styles.card}>
          <MessageBox kind={view.kind} title={view.title} />
          {view.detail ? <Text style={styles.muted}>{view.detail}</Text> : null}
          {attempt.testLabel ? <Text style={styles.testLabel}>{attempt.testLabel}</Text> : null}
          {attemptDetailRows(attempt).map((row) => (
            <View key={row.label} style={styles.row}>
              <Text style={styles.label}>{row.label}</Text>
              <Text style={styles.value}>{row.value}</Text>
            </View>
          ))}
          {pending && view.canResume && canStart ? (
            <PrimaryButton
              title={state.phase === 'starting' ? 'Opening payment…' : 'Continue payment'}
              onPress={() => flow.resume()}
              disabled={busy}
              showArrow={false}
            />
          ) : null}
          {view.canVerify ? (
            <GhostButton
              title={state.phase === 'verifying' ? 'Checking…' : 'Check payment status'}
              onPress={() => flow.verify()}
              disabled={busy}
            />
          ) : null}
          {pending && view.canResume && canStart ? (
            <GhostButton
              title={state.phase === 'cancelling' ? 'Cancelling…' : 'Cancel this payment'}
              onPress={cancelAttempt}
              disabled={busy}
            />
          ) : null}
          {othersNote ? <MessageBox kind="warning" title={othersNote} /> : null}
        </View>
      ) : null}

      {switchOptions.length > 0 ? (
        <View style={styles.stack}>
          <Text style={styles.label}>Pay with another method</Text>
          <View style={styles.chips}>
            {switchOptions.map((option) => {
              const isSelected = option.method === switchTarget;
              return (
                <Pressable
                  key={option.method}
                  accessibilityRole="radio"
                  accessibilityState={{ selected: isSelected, disabled: busy }}
                  onPress={() => setSwitchTarget(option.method)}
                  disabled={busy}
                  style={[styles.chip, isSelected ? styles.chipSelected : null]}
                >
                  <Text style={styles.chipText}>{option.label}</Text>
                </Pressable>
              );
            })}
          </View>
          {switchSelected?.testLabel ? <Text style={styles.testLabel}>{switchSelected.testLabel}</Text> : null}
          <Text style={styles.muted}>{PAYMENT_MESSAGES.switchMethod}</Text>
          <GhostButton
            title={switchSelected ? `Switch to ${switchSelected.label}` : 'Choose a method to switch'}
            onPress={() => {
              if (!switchSelected) return;
              flow.switchMethod(switchSelected.method).then(() => setSwitchTarget(null));
            }}
            disabled={busy || !switchSelected}
          />
        </View>
      ) : null}

      {failure?.holdExpired || failure?.attemptLimit ? (
        <PrimaryButton title="Book again" onPress={onBookAgain} showArrow={false} />
      ) : null}

      {showStart ? (
        <View style={styles.stack}>
          <Text style={styles.label}>Payment method</Text>
          <View style={styles.chips}>
            {methods.methods.map((option) => {
              const isSelected = option.method === state.selectedMethod;
              return (
                <Pressable
                  key={option.method}
                  accessibilityRole="radio"
                  accessibilityState={{ selected: isSelected, disabled: busy }}
                  onPress={() => flow.select(option.method)}
                  disabled={busy}
                  style={[styles.chip, isSelected ? styles.chipSelected : null]}
                >
                  <Text style={styles.chipText}>{option.label}</Text>
                </Pressable>
              );
            })}
          </View>
          {selected?.testLabel ? <Text style={styles.testLabel}>{selected.testLabel}</Text> : null}
          <Text style={styles.muted}>
            The test payment page opens in your browser. Use only the test details it shows, never your own
            card or wallet details. Your payment is confirmed only after SmartNutrition checks it.
          </Text>
          <PrimaryButton
            title={state.phase === 'starting' || state.phase === 'checkout' ? 'Opening payment…' : 'Continue to payment'}
            onPress={() => flow.start()}
            disabled={busy || !selected}
            showArrow={false}
          />
        </View>
      ) : null}
    </View>
  );
}

const styles = StyleSheet.create({
  stack: { gap: 8, marginTop: 8 },
  heading: { fontSize: 15, fontWeight: '600', color: colors.text, marginTop: 8 },
  card: {
    padding: 12,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.white,
    gap: 8,
  },
  row: { gap: 2 },
  label: { fontSize: 12, color: colors.muted, textTransform: 'uppercase', letterSpacing: 0.4 },
  value: { fontSize: 14, color: colors.text },
  muted: { fontSize: 13, lineHeight: 18, color: colors.muted },
  testLabel: { fontSize: 13, fontWeight: '600', color: colors.text },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  chip: {
    borderWidth: 1,
    borderColor: colors.border,
    borderRadius: radius.card,
    paddingHorizontal: 12,
    paddingVertical: 10,
    backgroundColor: colors.white,
  },
  chipSelected: { borderColor: colors.focus, backgroundColor: colors.green },
  chipText: { color: colors.text },
});
