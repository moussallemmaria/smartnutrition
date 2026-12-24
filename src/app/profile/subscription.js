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
import Ionicons from '@expo/vector-icons/Ionicons';
import { MessageBox, PrimaryButton } from '../../components/ui';
import { Chip, IconBadge, PillButton, Tile, TileLabel } from '../../components/modern';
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
import { font, ui, uiRadius } from '../../theme';

// Display only: an icon per simulated payment method.
const METHOD_ICONS = Object.freeze({ Card: 'card-outline', Whish: 'phone-portrait-outline', OMT: 'cash-outline' });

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

  const premium = view.kind === 'ready' && view.planLabel === 'Premium';
  const heroTone = premium ? 'lavender' : 'sand';

  return (
    <ScreenShell title="Premium" onBack={back}>
      {view.kind === 'loading' ? <ActivityIndicator color={ui.sageInk} style={{ marginTop: 24 }} /> : null}
      {view.kind === 'error' ? (
        <View style={{ gap: 12, marginTop: 12 }}>
          <MessageBox kind="error" title={view.title} />
          <PrimaryButton title="Retry" onPress={load} showArrow={false} />
        </View>
      ) : null}

      {view.kind === 'ready' ? (
        <View style={{ gap: 12 }}>
          <Tile tone={heroTone} style={styles.hero}>
            <View style={styles.heroTop}>
              <IconBadge iconName={premium ? 'star' : 'leaf-outline'} tone="white" size={46} />
              <View style={{ flex: 1, minWidth: 0 }}>
                <TileLabel tone={heroTone}>YOUR PLAN</TileLabel>
                <Text style={styles.plan}>{view.planLabel} plan</Text>
              </View>
              <Chip label={view.statusLabel} tone="white" />
            </View>
            <View style={styles.facts}>
              {view.startDate ? <Fact iconName="play-circle-outline" text={`Current period started ${view.startDate}`} /> : null}
              {view.endDate ? <Fact iconName="calendar-outline" text={`Premium until ${view.endDate}`} /> : null}
              {view.renewalCancelled ? <Fact iconName="pause-circle-outline" text="Renewal: cancelled" /> : null}
              {view.planLabel === 'Premium' ? (
                <Fact iconName="refresh-outline" text={`Renewal available now: ${view.canRenew ? 'Yes' : 'No'}`} />
              ) : null}
            </View>
            <View style={styles.priceBox}>
              <Text style={styles.priceCaption}>PREMIUM</Text>
              <Text style={styles.price}>{view.priceLabel}</Text>
            </View>
            {view.notes.map((note) => (
              <Text key={note} style={styles.heroNote}>
                {note}
              </Text>
            ))}
          </Tile>

          {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
          {message?.action ? (
            <PrimaryButton title={message.action.title} onPress={() => router.replace(message.action.route)} showArrow={false} />
          ) : null}

          {wantsPayment ? (
            <View style={styles.card}>
              <View style={styles.cardHead}>
                <IconBadge iconName="wallet-outline" tone="sage" size={30} />
                <Text style={styles.cardTitle}>{view.actions.includes('renew') ? 'Renew Premium' : 'Get Premium'}</Text>
              </View>
              {/* FR-083 M6: price, manual renewal, cancellation and refund terms, shown before checkout. */}
              <View accessibilityLabel="Premium terms" style={styles.terms}>
                {purchaseDisclosures(state.overview).map((line) => (
                  <View key={line} style={styles.termRow}>
                    <Ionicons name="checkmark-circle-outline" size={15} color={ui.mistInk} />
                    <Text style={styles.termText}>{line}</Text>
                  </View>
                ))}
              </View>
              <Text style={styles.label}>Payment method</Text>
              {methods?.available ? (
                <View style={styles.methods} accessibilityRole="radiogroup">
                  {methods.methods.map((item) => (
                    <Pressable
                      key={item.method}
                      accessibilityRole="radio"
                      accessibilityState={{ selected: method === item.method }}
                      onPress={() => setMethod(item.method)}
                      style={({ pressed }) => [styles.method, method === item.method && styles.methodSelected, pressed && { opacity: 0.85 }]}
                    >
                      <Ionicons
                        name={method === item.method ? 'checkmark-circle' : METHOD_ICONS[item.method] || 'card-outline'}
                        size={16}
                        color={method === item.method ? ui.sageInk : ui.muted}
                      />
                      <Text style={[styles.methodText, method === item.method && styles.methodTextSelected]}>{item.label}</Text>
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
              <View style={styles.simulated}>
                <Ionicons name="flask-outline" size={13} color={ui.sandInk} />
                <Text style={styles.simulatedText}>{PREMIUM_MESSAGES.simulated}</Text>
              </View>
            </View>
          ) : null}

          {pending.current ? <PillButton title="Check payment" onPress={check} disabled={busy} light /> : null}
          {view.actions.includes('cancel') ? (
            <PillButton title="Cancel renewal" onPress={() => changeRenewal(true)} disabled={busy} light />
          ) : null}
          {view.actions.includes('undo') ? (
            <PillButton title="Undo cancellation" onPress={() => changeRenewal(false)} disabled={busy} light />
          ) : null}

          <View style={styles.card}>
            <View style={styles.cardHead}>
              <IconBadge iconName="time-outline" tone="lavender" size={30} />
              <Text style={styles.cardTitle}>Subscription history</Text>
            </View>
            {view.historyEmpty ? (
              <View style={styles.empty}>
                <Ionicons name="sparkles-outline" size={20} color={ui.muted} />
                <Text style={styles.note}>{view.historyEmpty}</Text>
              </View>
            ) : null}
            {view.history.map((row, index) => (
              <View key={row.key} style={[styles.row, index > 0 && styles.rowLine]}>
                <Text style={styles.meta}>{row.range}</Text>
                <Chip label={row.sourceLabel} tone={row.source === 'Granted' ? 'lavender' : 'sage'} />
              </View>
            ))}
          </View>
        </View>
      ) : null}
    </ScreenShell>
  );
}

function Fact({ iconName, text }) {
  return (
    <View style={styles.fact}>
      <Ionicons name={iconName} size={14} color={ui.ink} />
      <Text style={styles.factText}>{text}</Text>
    </View>
  );
}

const styles = StyleSheet.create({
  hero: { padding: 16, gap: 12 },
  heroTop: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  plan: { fontFamily: font.bold, fontSize: 22, color: ui.ink, letterSpacing: -0.4 },
  facts: { gap: 6 },
  fact: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  factText: { fontFamily: font.medium, fontSize: 13, color: ui.ink, flexShrink: 1 },
  priceBox: { alignSelf: 'flex-start', paddingHorizontal: 14, paddingVertical: 8, borderRadius: uiRadius.row, backgroundColor: ui.card },
  priceCaption: { fontFamily: font.medium, fontSize: 10, letterSpacing: 0.6, color: ui.muted },
  price: { fontFamily: font.bold, fontSize: 20, color: ui.ink, letterSpacing: -0.3 },
  heroNote: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.ink },
  card: { padding: 14, gap: 12, borderRadius: uiRadius.tile, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  cardHead: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  cardTitle: { fontFamily: font.semibold, fontSize: 15, color: ui.ink },
  terms: { gap: 8, padding: 12, borderRadius: uiRadius.row, backgroundColor: ui.mist },
  termRow: { flexDirection: 'row', alignItems: 'flex-start', gap: 8 },
  termText: { flex: 1, fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.ink },
  label: { fontFamily: font.semibold, fontSize: 12, color: ui.muted },
  methods: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  method: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 6,
    paddingVertical: 10,
    paddingHorizontal: 14,
    borderRadius: uiRadius.pill,
    borderWidth: 1,
    borderColor: ui.line,
    backgroundColor: ui.card,
  },
  methodSelected: { borderColor: ui.sageInk, backgroundColor: ui.sage },
  methodText: { fontFamily: font.medium, fontSize: 13, color: ui.ink },
  methodTextSelected: { fontFamily: font.semibold, color: ui.sageInk },
  simulated: { flexDirection: 'row', alignItems: 'center', gap: 6, alignSelf: 'center' },
  simulatedText: { fontFamily: font.medium, fontSize: 11, color: ui.sandInk },
  note: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  empty: { alignItems: 'center', gap: 6, paddingVertical: 6 },
  row: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', paddingVertical: 10 },
  rowLine: { borderTopWidth: 1, borderTopColor: ui.line },
  meta: { fontFamily: font.medium, fontSize: 13, color: ui.ink, flexShrink: 1 },
});
