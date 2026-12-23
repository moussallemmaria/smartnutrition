import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { listPayments } from '../../api/paymentHistory';
import { ScreenShell } from '../../components/ScreenShell';
import { PaymentStatusBadge } from '../../components/PaymentStatusBadge';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { CLINIC_ADMIN_MESSAGES } from '../../lib/clinicAdminUi';
import { describeHistoryState, PAYMENT_HISTORY_MESSAGES } from '../../lib/paymentHistoryUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

const PAGE_SIZE = 20;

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

  return (
    <ScreenShell title="Payments" onBack={back}>
      <Text style={styles.lead}>
        {role === 'Dietitian'
          ? 'Deposits for appointments booked with you.'
          : role === 'ClinicAdmin'
            ? 'Deposits for appointments booked with your clinic.'
            : 'Every payment you started, newest first. Open a completed payment to see its confirmation.'}
      </Text>
      {role === 'ClinicAdmin' ? <Text style={styles.lead}>{CLINIC_ADMIN_MESSAGES.unresolvedNotice}</Text> : null}

      {list.kind === 'loading' ? <ActivityIndicator color={colors.focus} style={{ marginTop: 24 }} /> : null}
      {list.kind === 'error' ? (
        <View style={{ gap: 12, marginTop: 12 }}>
          <MessageBox kind={state.error?.forbidden ? 'warning' : 'error'} title={list.title} />
          {state.error?.forbidden ? null : <PrimaryButton title="Retry" onPress={load} showArrow={false} />}
        </View>
      ) : null}
      {list.kind === 'empty' ? (
        <View style={styles.empty}>
          <Text style={styles.emptyText}>{list.title}</Text>
          {role === 'User' || !role ? (
            <GhostButton title="Find a dietitian" onPress={() => router.push('/dietitians')} />
          ) : null}
        </View>
      ) : null}
      {list.kind === 'ready'
        ? list.rows.map((row) => {
            return (
              <Pressable
                key={row.key}
                accessibilityRole="button"
                accessibilityLabel={`${row.title}, ${row.statusLabel}. Open payment details.`}
                style={({ pressed }) => [styles.card, pressed && { opacity: 0.8 }]}
                onPress={() => router.push(`/payments/${row.key}`)}
              >
                <View style={styles.cardTop}>
                  <Text style={styles.amount}>{row.title}</Text>
                  <PaymentStatusBadge label={row.statusLabel} tone={row.tone} />
                </View>
                {row.lines.map((line) => (
                  <Text key={line} style={styles.meta}>
                    {line}
                  </Text>
                ))}
                {row.receiptAvailable ? <Text style={styles.receiptHint}>Confirmation available</Text> : null}
              </Pressable>
            );
          })
        : null}
      {list.kind === 'ready' && list.hasMore ? (
        <View style={{ marginTop: 12 }}>
          <GhostButton title={state.loadingMore ? 'Loading…' : 'Show more'} onPress={loadMore} disabled={state.loadingMore} />
        </View>
      ) : null}
      {list.kind === 'ready' ? <Text style={styles.safety}>{PAYMENT_HISTORY_MESSAGES.safety}</Text> : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 12 },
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
  receiptHint: { fontSize: 13, fontWeight: '600', color: colors.focus, marginTop: 2 },
  safety: { fontSize: 12, color: colors.muted, marginTop: 16, lineHeight: 18 },
});
