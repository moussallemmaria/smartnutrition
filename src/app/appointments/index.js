import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { listDietitianAppointments, listMyAppointments } from '../../api/appointments';
import { ScreenShell } from '../../components/ScreenShell';
import { MessageBox, PrimaryButton } from '../../components/ui';
import { describeAppointmentsListState, holdListLabel } from '../../lib/appointmentBookingUi';
import { syncAppointmentReminders } from '../../lib/appointmentReminderScheduler';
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
      const mine = await listMyAppointments(session.accessToken, { force: true });
      if (mine.unauthorized) {
        await expired();
        return;
      }
      if (mine.ok) {
        setState({ status: 'ready', role: 'user', items: mine.items });
        // FR-066: reschedule this device's reminders from the list just loaded.
        syncAppointmentReminders({ token: session.accessToken, bookings: mine.items, role: 'user' });
        return;
      }
      if (mine.forbidden) {
        const dietitian = await listDietitianAppointments(session.accessToken, { force: true });
        if (dietitian.unauthorized) {
          await expired();
          return;
        }
        if (dietitian.ok) {
          setState({ status: 'ready', role: 'dietitian', items: dietitian.items });
          syncAppointmentReminders({
            token: session.accessToken,
            bookings: dietitian.items,
            role: 'dietitian',
          });
          return;
        }
        setState({
          status: dietitian.forbidden ? 'forbidden' : 'error',
          message: dietitian,
        });
        return;
      }
      setState({ status: 'error', message: mine });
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

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const isDietitian = state.role === 'dietitian';
  const list = describeAppointmentsListState({
    loading: state.status === 'loading',
    error: state.status === 'error' || state.status === 'forbidden' ? state.message : null,
    items: state.status === 'ready' ? state.items : [],
    role: state.role || 'user',
  });

  return (
    <ScreenShell title="My appointments" onBack={back}>
      <Text style={styles.lead}>
        {isDietitian
          ? 'Online and in-person appointments booked with you, with status, time, and client when available.'
          : 'Your Online and in-person appointments. Complete a deposit to confirm a reserved time.'}
      </Text>
      {!isDietitian ? (
        <PrimaryButton title="Find a dietitian" onPress={() => router.push('/dietitians')} showArrow={false} />
      ) : (
        <PrimaryButton title="Refresh" onPress={load} showArrow={false} />
      )}
      <Pressable
        accessibilityRole="button"
        onPress={() => router.push('/appointment-reminders')}
        style={styles.reminderLink}
      >
        <Text style={styles.reminderLinkText}>Appointment reminders</Text>
      </Pressable>

      {list.kind === 'loading' ? (
        <ActivityIndicator color={colors.focus} style={{ marginTop: 24 }} />
      ) : null}
      {state.status === 'forbidden' ? (
        <MessageBox kind="warning" title={state.message?.title || 'Appointments are not available for this account.'} />
      ) : null}
      {list.kind === 'error' && state.status === 'error' ? (
        <View style={{ gap: 12, marginTop: 12 }}>
          <MessageBox kind="error" title={list.title} />
          <PrimaryButton title="Retry" onPress={load} showArrow={false} />
        </View>
      ) : null}
      {list.kind === 'empty' ? <Text style={styles.muted}>{list.title}</Text> : null}
      {list.kind === 'ready'
        ? list.items.map((item) => (
            <Pressable
              key={item.appointmentId}
              style={styles.card}
              onPress={() => router.push(`/appointments/${item.appointmentId}`)}
            >
              <Text style={styles.cardTitle}>
                {isDietitian
                  ? item.clientDisplayName || 'Client'
                  : item.dietitianDisplayName || 'Dietitian'}
              </Text>
              <Text style={styles.type}>{item.modeLabel}</Text>
              <Text style={styles.meta}>
                {[item.dateLabel, item.startTimeLabel && item.endTimeLabel
                  ? `${item.startTimeLabel} – ${item.endTimeLabel}`
                  : item.windowLabel]
                  .filter(Boolean)
                  .join(' · ')}
              </Text>
              <Text style={styles.meta}>Status: {item.statusLabel}</Text>
              {item.rescheduledToAppointmentId ? (
                <Text style={styles.meta}>Moved to a new time — open to see the replacement.</Text>
              ) : null}
              {item.rescheduledFromAppointmentId ? (
                <Text style={styles.meta}>Rescheduled from an earlier time.</Text>
              ) : null}
              {item.consultationDetail ? (
                <Text style={styles.meta}>{item.consultationDetail}</Text>
              ) : null}
              {!isDietitian && item.depositLabel ? (
                <Text style={styles.meta}>Deposit {item.depositLabel}</Text>
              ) : null}
              {!isDietitian && holdListLabel(item) ? (
                <Text style={styles.meta}>{holdListLabel(item)}</Text>
              ) : null}
            </Pressable>
          ))
        : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 12 },
  muted: { fontSize: 14, color: colors.muted, marginTop: 16 },
  reminderLink: { alignSelf: 'flex-start', paddingVertical: 10 },
  reminderLinkText: { fontSize: 14, fontWeight: '600', color: colors.focus },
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
  type: { fontSize: 14, fontWeight: '600', color: colors.focus },
  meta: { fontSize: 13, color: colors.muted },
});
