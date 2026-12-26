import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { listPayments } from '../../api/paymentHistory';
import { ScreenShell } from '../../components/ScreenShell';
import { PaymentStatusBadge } from '../../components/PaymentStatusBadge';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { Chip, IconBadge, InfoNote, PillButton, Tile, TileLabel } from '../../components/modern';
import { CLINIC_ADMIN_MESSAGES } from '../../lib/clinicAdminUi';
import { describeHistoryState, PAYMENT_HISTORY_MESSAGES } from '../../lib/paymentHistoryUi';
import { clearSession, loadSession } from '../../session';
import { colors, font, radius, ui, uiRadius } from '../../theme';

const PAGE_SIZE = 20;

// Regular-user redesign: the server's status tone picks the card's accent (same four tones as PaymentStatusBadge).
const STATUS_STYLE = Object.freeze({
  success: { tone: 'sage', icon: 'checkmark-circle-outline' },
  pending: { tone: 'sand', icon: 'time-outline' },
  failed: { tone: 'blush', icon: 'close-circle-outline' },
  refund: { tone: 'mist', icon: 'return-down-back-outline' },
});
const statusStyle = (tone) => STATUS_STYLE[tone] ?? STATUS_STYLE.pending;

/**
 * FR-070. Payment history for the signed-in account: own payments for a user, deposits for their appointments
 * for a dietitian, the clinic's deposits for a clinic administrator. The server decides what is visible.
 */
export default function PaymentHistoryScreen() {
  const [state, setState] = useState({ loading: true, page: null, error: null, loadingMore: false });
  const generation = useRef(0);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    const run = ++generation.current;
    setState((current) => ({ ...current, loading: true, error: null }));
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    const result = await listPayments(session.accessToken, { offset: 0, limit: PAGE_SIZE });
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await expired();
      return;
    }
    setState({ loading: false, loadingMore: false, page: result.ok ? result.page : null, error: result.ok ? null : result });
  }, [expired]);

  const loadMore = useCallback(async () => {
    const page = state.page;
    if (!page?.hasMore || state.loadingMore) return;
    setState((current) => ({ ...current, loadingMore: true }));
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    const result = await listPayments(session.accessToken, { offset: page.items.length, limit: PAGE_SIZE });
    if (result.unauthorized) {
      await expired();
      return;
    }
    setState((current) => {
      if (!result.ok || !current.page) return { ...current, loadingMore: false, error: result.ok ? null : result };
      const known = new Set(current.page.items.map((item) => item.paymentId));
      const items = [...current.page.items, ...result.page.items.filter((item) => !known.has(item.paymentId))];
      return { ...current, loadingMore: false, page: { ...result.page, items } };
    });
  }, [expired, state.page, state.loadingMore]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const back = () => (router.canGoBack() ? router.back() : router.replace('/profile'));
  const list = describeHistoryState({ loading: state.loading, error: state.error, page: state.page });
  const role = state.page?.viewerRole;

  const dietitian = role === 'Dietitian';
  const clinic = role === 'ClinicAdmin';
  const rows = list.kind === 'ready' ? list.rows : [];
  const ready = rows.filter((row) => row.receiptAvailable).length;
  return (
    <ScreenShell title="Payments" onBack={back}>
      <Tile tone="sand" style={styles.hero}>
        <View style={styles.heroTop}>
          <IconBadge iconName="wallet-outline" tone="white" size={44} />
          <View style={{ flex: 1, gap: 2 }}>
            <TileLabel tone="sand">{clinic ? 'CLINIC DEPOSITS' : dietitian ? 'DEPOSITS FOR YOU' : 'YOUR PAYMENTS'}</TileLabel>
            <Text style={styles.heroText}>
              {clinic
                ? 'Deposits for appointments booked with your clinic.'
                : dietitian
                  ? 'Deposits for appointments booked with you.'
                  : 'Every payment you started, newest first. Open a completed payment to see its confirmation.'}
            </Text>
          </View>
        </View>
        {rows.length > 0 ? (
          <View style={styles.heroChips}>
            <Chip label={`${rows.length} shown`} tone="white" />
            {ready > 0 ? <Chip label={`${ready} with confirmation`} tone="sage" /> : null}
          </View>
        ) : null}
      </Tile>
      {role === 'ClinicAdmin' ? <Text style={styles.lead}>{CLINIC_ADMIN_MESSAGES.unresolvedNotice}</Text> : null}

      {list.kind === 'loading' ? <ActivityIndicator color={ui.sageInk} style={{ marginTop: 24 }} /> : null}
      {list.kind === 'error' ? (
        <View style={{ gap: 12, marginTop: 12 }}>
          <MessageBox kind={state.error?.forbidden ? 'warning' : 'error'} title={list.title} />
          {state.error?.forbidden ? null : <PillButton title="Retry" onPress={load} />}
        </View>
      ) : null}
      {list.kind === 'empty' ? (
        <Tile tone="mist" style={styles.emptyTile}>
          <IconBadge iconName="receipt-outline" tone="white" size={44} />
          <Text style={styles.emptyTitle}>{list.title}</Text>
          {dietitian || clinic ? null : <PillButton title="Find a dietitian" onPress={() => router.push('/dietitians')} light />}
        </Tile>
      ) : null}

      {rows.map((row) => {
        const accent = statusStyle(row.tone);
        const [summary, ...details] = row.lines;
        return (
          <Pressable
            key={row.key}
            accessibilityRole="button"
            accessibilityLabel={`${row.title}, ${row.statusLabel}. Open payment details.`}
            style={({ pressed }) => [styles.payCard, pressed && { opacity: 0.85, transform: [{ scale: 0.99 }] }]}
            onPress={() => router.push(`/payments/${row.key}`)}
          >
            <View style={styles.payTop}>
              <IconBadge iconName={accent.icon} tone={accent.tone} size={40} />
              <View style={{ flex: 1, minWidth: 0 }}>
                <Text style={styles.payAmount}>{row.title}</Text>
                {summary ? (
                  <Text style={styles.paySummary} numberOfLines={1}>
                    {summary}
                  </Text>
                ) : null}
              </View>
              <Chip label={row.statusLabel} tone={accent.tone} />
            </View>
            {details.length > 0 ? (
              <View style={styles.payDetails}>
                {details.map((line) => (
                  <Text key={line} style={styles.payMeta}>
                    {line}
                  </Text>
                ))}
              </View>
            ) : null}
            <View style={styles.payFoot}>
              {row.receiptAvailable ? (
                <View style={styles.receiptPill}>
                  <Ionicons name="document-text-outline" size={14} color={ui.sageInk} />
                  <Text style={styles.receiptText}>Confirmation available</Text>
                </View>
              ) : (
                <View />
              )}
              <Ionicons name="chevron-forward" size={18} color={ui.muted} />
            </View>
          </Pressable>
        );
      })}

      {list.kind === 'ready' && list.hasMore ? (
        <View style={{ marginTop: 14 }}>
          <PillButton title={state.loadingMore ? 'Loading…' : 'Show more'} onPress={loadMore} disabled={state.loadingMore} light />
        </View>
      ) : null}
      {list.kind === 'ready' ? (
        <View style={{ marginTop: 16 }}>
          <InfoNote title="About these payments" details={[PAYMENT_HISTORY_MESSAGES.safety]} />
        </View>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.sandInk, backgroundColor: ui.sand, borderRadius: 12, overflow: 'hidden', paddingVertical: 7, paddingHorizontal: 12, marginTop: 4 },
  empty: { marginTop: 16, gap: 12 },
  emptyText: { fontSize: 14, color: colors.muted },
  card: {
    marginTop: 10,
    padding: 14,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.white,
    gap: 4,
  },
  cardTop: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8 },
  amount: { fontSize: 16, fontWeight: '700', color: colors.text },
  meta: { fontSize: 13, color: colors.muted },
  receiptHint: { fontSize: 13, fontWeight: '600', color: colors.success, marginTop: 2 },
  safety: { fontSize: 12, color: colors.muted, marginTop: 16, lineHeight: 18 },
  // Regular-user redesign.
  hero: { padding: 16, gap: 12, marginBottom: 6 },
  heroTop: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  heroText: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.ink },
  heroChips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  emptyTile: { marginTop: 12, padding: 18, gap: 12, alignItems: 'center' },
  emptyTitle: { fontFamily: font.medium, fontSize: 14, lineHeight: 20, color: ui.ink, textAlign: 'center' },
  payCard: {
    marginTop: 12,
    padding: 14,
    borderRadius: uiRadius.tile,
    borderWidth: 1,
    borderColor: ui.line,
    backgroundColor: ui.card,
    gap: 10,
  },
  payTop: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  payAmount: { fontFamily: font.bold, fontSize: 18, color: ui.ink, letterSpacing: -0.3 },
  paySummary: { fontFamily: font.regular, fontSize: 12, color: ui.muted, marginTop: 1 },
  payDetails: { borderTopWidth: 1, borderTopColor: ui.line, paddingTop: 10, gap: 4 },
  payMeta: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  payFoot: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between' },
  receiptPill: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 6,
    paddingHorizontal: 10,
    paddingVertical: 5,
    borderRadius: uiRadius.pill,
    backgroundColor: ui.sage,
  },
  receiptText: { fontFamily: font.semibold, fontSize: 11, color: ui.sageInk },
});
