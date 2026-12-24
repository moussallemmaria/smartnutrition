import * as WebBrowser from 'expo-web-browser';
import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import { ActivityIndicator, AppState, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import { listPaymentMethods } from '../../api/payments';
import {
  cancelPremiumRenewal,
  confirmPremiumCheckout,
  getPremiumOverview,
  startPremiumCheckout,
  undoPremiumCancellation,
} from '../../api/premiumSubscription';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { API_BASE_URL } from '../../config';
import { openCheckoutUrl } from '../../lib/paymentCheckout';
import { checkoutUrl } from '../../lib/paymentUi';
import {
  PREMIUM_MESSAGES,
  describeActionFailure,
  profileSetupAction,
  describeConfirmation,
  describeScreen,
  paymentMethodsNote,
  purchaseDisclosures,
} from '../../lib/premiumSubscriptionUi';
import { PLAN_CHOICE_ROUTES, isOnboardingVisit } from '../../lib/planChoiceUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

/**
 * FR-083 (proposed) Phase 1. The regular user's Premium plan: status, dates, renewal, price, Paid/Granted history,
 * and upgrade, renew, cancel-renewal and undo actions. Premium is shown only as the server reports it; after a
 * checkout the app only asks the backend to check the payment with the provider. Simulated payments only.
 */
export default function PremiumSubscriptionScreen() {
  // Opened from the sign-up plan choice: leaving this screen continues onboarding (profile setup).
  const onboarding = isOnboardingVisit(useLocalSearchParams());
  const [state, setState] = useState({ loading: true, error: null, overview: null });
  const [methods, setMethods] = useState(null);
  const [method, setMethod] = useState(null);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState(null);
  // The open checkout's payment id, kept only to ask the backend to check it. Never shown.
  const pending = useRef(null);
  const generation = useRef(0);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const withSession = useCallback(async () => {
    const session = await loadSession();
    if (!session) await expired();
    return session;
  }, [expired]);

  const load = useCallback(async () => {
    const run = ++generation.current;
    setState((current) => ({ ...current, loading: true, error: null }));
    const session = await withSession();
    if (!session) return;
    const [overview, methodList] = await Promise.all([
      getPremiumOverview(session.accessToken),
      listPaymentMethods(session.accessToken),
    ]);
    if (run !== generation.current) return;
    if (overview.unauthorized || methodList.unauthorized) {
      await expired();
      return;
    }
    setState({ loading: false, error: overview.ok ? null : overview, overview: overview.ok ? overview.value : null });
    const available = methodList.ok ? methodList.methods : null;
    setMethods(available);
    setMethod((current) => current ?? available?.methods?.[0]?.method ?? null);
  }, [expired, withSession]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const check = useCallback(async () => {
    const paymentId = pending.current;
    if (!paymentId) return;
    const session = await withSession();
    if (!session) return;
    setBusy(true);
    setMessage({ kind: 'info', title: PREMIUM_MESSAGES.checking });
    const result = await confirmPremiumCheckout(session.accessToken, paymentId);
    setBusy(false);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setMessage({ kind: 'error', title: describeActionFailure(result) });
      return;
    }
    const outcome = describeConfirmation(result.value);
    if (outcome.done) pending.current = null;
    setMessage({ kind: outcome.kind, title: outcome.title });
    await load();
  }, [expired, load, withSession]);

  // Web: the checkout opens in a new tab; check again when the app's tab is focused.
  useEffect(() => {
    const listener = AppState.addEventListener('change', (next) => {
      if (next === 'active' && pending.current && !busy) check();
    });
    return () => listener.remove();
  }, [busy, check]);

  const startCheckout = async (renew) => {
    if (busy || !method) return;
    const session = await withSession();
    if (!session) return;
    setBusy(true);
    setMessage(null);
    const result = await startPremiumCheckout(session.accessToken, method, { renew });
    if (result.unauthorized) {
      setBusy(false);
      await expired();
      return;
    }
    if (!result.ok) {
      setBusy(false);
      setMessage({ kind: 'warning', title: describeActionFailure(result), action: profileSetupAction(result) });
      return;
    }
    pending.current = result.value.paymentId;
    const url = checkoutUrl(API_BASE_URL, result.value.checkoutPath);
    const opened = await openCheckoutUrl(url, {
      platform: Platform.OS,
      webBrowser: WebBrowser,
      openWindow: typeof window !== 'undefined' ? window.open?.bind(window) : null,
    });
    setBusy(false);
    if (opened.type === 'blocked' || opened.type === 'error') {
      setMessage({ kind: 'warning', title: opened.type === 'blocked' ? PREMIUM_MESSAGES.checkoutBlocked : PREMIUM_MESSAGES.checkoutError });
      return;
    }
    if (opened.type === 'opened') {
      setMessage({ kind: 'info', title: PREMIUM_MESSAGES.pending });
      return;
    }
    // Native browser closed (paid, cancelled or dismissed): only the backend's check decides.
    await check();
  };

  const changeRenewal = async (cancel) => {
    if (busy) return;
    const session = await withSession();
    if (!session) return;
    setBusy(true);
    setMessage(null);
    const result = cancel
      ? await cancelPremiumRenewal(session.accessToken)
      : await undoPremiumCancellation(session.accessToken);
    setBusy(false);
    if (result.unauthorized) {
      await expired();
      return;
    }
    setMessage(
      result.ok
        ? { kind: 'success', title: cancel ? PREMIUM_MESSAGES.cancelled : PREMIUM_MESSAGES.undone }
        : { kind: 'warning', title: describeActionFailure(result) },
    );
    await load();
  };

  const back = () => {
    if (onboarding) {
      router.replace(PLAN_CHOICE_ROUTES.free);
      return;
    }
    if (router.canGoBack()) router.back();
    else router.replace('/profile');
  };
  const view = describeScreen(state);
  const canPay = methods?.available === true && Boolean(method);
  const wantsPayment = view.kind === 'ready' && (view.actions.includes('upgrade') || view.actions.includes('renew'));

  return (
    <ScreenShell title="Premium" onBack={back}>
      {view.kind === 'loading' ? <ActivityIndicator color={colors.focus} style={{ marginTop: 24 }} /> : null}
      {view.kind === 'error' ? (
        <View style={{ gap: 12, marginTop: 12 }}>
          <MessageBox kind="error" title={view.title} />
          <PrimaryButton title="Retry" onPress={load} showArrow={false} />
        </View>
      ) : null}

      {view.kind === 'ready' ? (
        <View style={{ gap: 12 }}>
          <View style={styles.card}>
            <Text style={styles.plan}>{view.planLabel} plan</Text>
            <Text style={styles.status}>Status: {view.statusLabel}</Text>
            {view.startDate ? <Text style={styles.meta}>Current period started {view.startDate}</Text> : null}
            {view.endDate ? <Text style={styles.meta}>Premium until {view.endDate}</Text> : null}
            {view.renewalCancelled ? <Text style={styles.meta}>Renewal: cancelled</Text> : null}
            {view.planLabel === 'Premium' ? (
              <Text style={styles.meta}>Renewal available now: {view.canRenew ? 'Yes' : 'No'}</Text>
            ) : null}
            <Text style={styles.price}>{view.priceLabel}</Text>
            {view.notes.map((note) => (
              <Text key={note} style={styles.note}>
                {note}
              </Text>
            ))}
          </View>

          {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
          {message?.action ? (
            <PrimaryButton title={message.action.title} onPress={() => router.replace(message.action.route)} showArrow={false} />
          ) : null}

          {wantsPayment ? (
            <View style={{ gap: 8 }}>
              {/* FR-083 M6: price, manual renewal, cancellation and refund terms, shown before checkout. */}
              <View accessibilityLabel="Premium terms">
                {purchaseDisclosures(state.overview).map((line) => (
                  <Text key={line} style={styles.note}>
                    {line}
                  </Text>
                ))}
              </View>
              {methods?.available ? (
                <View style={styles.methods} accessibilityRole="radiogroup">
                  {methods.methods.map((item) => (
                    <Pressable
                      key={item.method}
                      accessibilityRole="radio"
                      accessibilityState={{ selected: method === item.method }}
                      onPress={() => setMethod(item.method)}
                      style={[styles.method, method === item.method && styles.methodSelected]}
                    >
                      <Text style={styles.methodText}>{item.label}</Text>
                    </Pressable>
                  ))}
                </View>
              ) : (
                <Text style={styles.note}>{paymentMethodsNote(methods)}</Text>
              )}
              {view.actions.includes('upgrade') ? (
                <PrimaryButton title="Upgrade to Premium" onPress={() => startCheckout(false)} loading={busy} disabled={!canPay} />
              ) : null}
              {view.actions.includes('renew') ? (
                <PrimaryButton title="Renew Premium" onPress={() => startCheckout(true)} loading={busy} disabled={!canPay} />
              ) : null}
              <Text style={styles.note}>{PREMIUM_MESSAGES.simulated}</Text>
            </View>
          ) : null}

          {pending.current ? <GhostButton title="Check payment" onPress={check} disabled={busy} /> : null}
          {view.actions.includes('cancel') ? (
            <GhostButton title="Cancel renewal" onPress={() => changeRenewal(true)} disabled={busy} />
          ) : null}
          {view.actions.includes('undo') ? (
            <GhostButton title="Undo cancellation" onPress={() => changeRenewal(false)} disabled={busy} />
          ) : null}

          <Text style={styles.section}>History</Text>
          {view.historyEmpty ? <Text style={styles.note}>{view.historyEmpty}</Text> : null}
          {view.history.map((row) => (
            <View key={row.key} style={styles.row}>
              <Text style={styles.meta}>{row.range}</Text>
              <Text style={[styles.badge, row.source === 'Granted' && styles.badgeGranted]}>{row.sourceLabel}</Text>
            </View>
          ))}
        </View>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  card: { backgroundColor: colors.white, borderRadius: radius.card, borderWidth: 1, borderColor: colors.border, padding: 16, gap: 6 },
  plan: { fontSize: 20, fontWeight: '700', color: colors.text },
  status: { fontSize: 15, color: colors.text },
  meta: { fontSize: 14, color: colors.muted },
  price: { fontSize: 16, fontWeight: '600', color: colors.text, marginTop: 4 },
  note: { fontSize: 13, lineHeight: 18, color: colors.muted },
  methods: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  method: { paddingVertical: 8, paddingHorizontal: 14, borderRadius: radius.pill, borderWidth: 1, borderColor: colors.inputBorder },
  methodSelected: { borderColor: colors.focus, borderWidth: 2 },
  methodText: { fontSize: 14, color: colors.text },
  section: { fontSize: 16, fontWeight: '600', color: colors.text, marginTop: 8 },
  row: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', paddingVertical: 6 },
  badge: { fontSize: 12, color: colors.muted },
  badgeGranted: { color: colors.focus },
});
