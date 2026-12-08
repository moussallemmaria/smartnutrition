import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { listMyAppointments } from '../../api/appointments';
import { ScreenShell } from '../../components/ScreenShell';
import { MessageBox, PrimaryButton } from '../../components/ui';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

export default function MyAppointmentsScreen() {
  const [state, setState] = useState({ status: 'loading' });

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }
      const result = await listMyAppointments(session.accessToken, { force: true });
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (result.forbidden) {
        setState({ status: 'forbidden', message: result });
        return;
      }
      if (!result.ok) {
        setState({ status: 'error', message: result });
        return;
      }
      setState({ status: 'ready', items: result.items });
    } catch (error) {
      setState({
        status: 'error',
        message: { title: error?.message || 'Appointments could not be loaded.' },
      });
    }
  }, [expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const back = () => (router.canGoBack() ? router.back() : router.replace('/profile'));

  return (
    <ScreenShell title="My appointments" onBack={back}>
      <Text style={styles.lead}>
        Your PendingDeposit and Booked visits. Complete a deposit to confirm a reserved time.
      </Text>
      <PrimaryButton title="Find a dietitian" onPress={() => router.push('/dietitians')} showArrow={false} />

      {state.status === 'loading' ? (
        <ActivityIndicator color={colors.focus} style={{ marginTop: 24 }} />
      ) : null}
      {state.status === 'forbidden' ? (
        <MessageBox kind="warning" title={state.message?.title || 'Regular users only.'} />
      ) : null}
      {state.status === 'error' ? (
        <View style={{ gap: 12, marginTop: 12 }}>
          <MessageBox kind="error" title={state.message?.title || 'Could not load.'} />
          <PrimaryButton title="Retry" onPress={load} showArrow={false} />
        </View>
      ) : null}
      {state.status === 'ready' && state.items.length === 0 ? (
        <Text style={styles.muted}>No appointments yet. Book from a dietitian profile.</Text>
      ) : null}
      {state.status === 'ready'
        ? state.items.map((item) => (
            <Pressable
              key={item.appointmentId}
              style={styles.card}
              onPress={() => router.push(`/appointments/${item.appointmentId}`)}
            >
              <Text style={styles.cardTitle}>{item.windowLabel}</Text>
              <Text style={styles.meta}>
                {item.modeLabel} · {item.status}
              </Text>
              <Text style={styles.meta}>Deposit {item.depositLabel}</Text>
            </Pressable>
          ))
        : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 12 },
  muted: { fontSize: 14, color: colors.muted, marginTop: 16 },
  card: {
    marginTop: 10,
    padding: 14,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.white,
    gap: 4,
  },
  cardTitle: { fontSize: 15, fontWeight: '600', color: colors.text },
  meta: { fontSize: 13, color: colors.muted },
});
