import { router, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { ActivityIndicator, Alert, StyleSheet, Text, View } from 'react-native';
import {
  cancelAppointment,
  cancelDietitianAppointment,
  getDietitianAppointment,
  getMyAppointment,
} from '../../api/appointments';
import { getCurrentPaymentAttempt } from '../../api/payments';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  appointmentActions,
  appointmentDetailRows,
  cancellationConfirmation,
  depositConfirmationMessage,
  depositPolicyNote,
  holdView,
  rescheduleLinks,
  rescheduleRoute,
} from '../../lib/appointmentBookingUi';
import { syncAppointmentReminders } from '../../lib/appointmentReminderScheduler';
import { describeAttempt, otherPaymentsNote } from '../../lib/paymentUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

export default function AppointmentConfirmationScreen() {
  const params = useLocalSearchParams();
  const appointmentId = useMemo(() => {
    const raw = params.appointmentId;
    return Array.isArray(raw) ? raw[0] : raw;
  }, [params.appointmentId]);

  const [booking, setBooking] = useState(null);
  const [role, setRole] = useState('user');
  const [loading, setLoading] = useState(true);
  const [message, setMessage] = useState(null);
  const [token, setToken] = useState(null);
  const [cancelling, setCancelling] = useState(false);
  // FR-069: the appointment's current online payment attempt (read-only), or null.
  const [paymentAttempt, setPaymentAttempt] = useState(null);
  // FR-068: set by the pay screen after the deposit is recorded.
  const justConfirmed = (Array.isArray(params.confirmed) ? params.confirmed[0] : params.confirmed) === '1';

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    setLoading(true);
    setMessage(null);
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }
      setToken(session.accessToken);
      if (!appointmentId) {
        setMessage({ kind: 'error', title: 'Appointment details are missing.' });
        setLoading(false);
        return;
      }

      let result = await getMyAppointment(session.accessToken, appointmentId);
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (result.forbidden) {
        result = await getDietitianAppointment(session.accessToken, appointmentId);
        if (result.unauthorized) {
          await expired();
          return;
        }
      }
      if (!result.ok) {
        setBooking(null);
        setMessage({ kind: 'error', title: result.title || 'Appointment unavailable.' });
        setLoading(false);
        return;
      }
      setRole(result.role || 'user');
      setBooking(result.booking);
      // FR-069: show the current online payment state when reopening. No attempt (404), online
      // payment switched off or any error simply shows nothing; it never blocks the appointment.
      setPaymentAttempt(null);
      if ((result.role || 'user') === 'user') {
        const current = await getCurrentPaymentAttempt(session.accessToken, appointmentId);
        if (current.ok) setPaymentAttempt(current.attempt);
      }
    } catch (error) {
      setMessage({ kind: 'error', title: error?.message || 'Appointment unavailable.' });
    } finally {
      setLoading(false);
    }
  }, [appointmentId, expired]);

  useEffect(() => {
    load();
  }, [load]);

  const back = () => (router.canGoBack() ? router.back() : router.replace('/appointments'));
  const rows = appointmentDetailRows(booking, { role });
  const isDietitian = role === 'dietitian';
  const actions = appointmentActions(booking, { role });
  const policyNote = depositPolicyNote(booking, { role });
  const links = rescheduleLinks(booking);
  const hold = isDietitian ? null : holdView(booking);
  // A confirmed deposit is already shown by the confirmation above; other states get a notice.
  const paymentView = isDietitian ? null : describeAttempt(paymentAttempt);
  const paymentNotice = paymentView && paymentView.state !== 'succeeded' ? paymentView : null;
  // BR-060: other payments of this appointment still being returned stay visible next to the deposit.
  const othersNote = isDietitian ? null : otherPaymentsNote(paymentAttempt);

  // FR-065: cancellation always goes through a confirmation dialog first.
  const runCancel = async () => {
    if (!token || !booking || cancelling) return;
    setCancelling(true);
    setMessage(null);
    try {
      const result = isDietitian
        ? await cancelDietitianAppointment(token, booking.appointmentId)
        : await cancelAppointment(token, booking.appointmentId);
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        // A conflict means the appointment changed or is no longer eligible: show fresh state.
        if (result.conflict) await load();
        setMessage({ kind: result.kind || 'error', title: result.title });
        return;
      }
      setBooking(result.booking);
      setMessage({ kind: 'success', title: 'Appointment cancelled.' });
      // FR-066: drop this appointment's reminders now rather than on the next launch.
      syncAppointmentReminders({ token });
    } finally {
      setCancelling(false);
    }
  };

  const confirmCancel = () => {
    if (!booking || !actions.canCancel || cancelling) return;
    const dialog = cancellationConfirmation(booking, { role });
    Alert.alert(dialog.title, dialog.message, [
      { text: dialog.dismissLabel, style: 'cancel' },
      { text: dialog.confirmLabel, style: 'destructive', onPress: runCancel },
    ]);
  };

  const startReschedule = () => {
    const route = actions.canReschedule ? rescheduleRoute(booking) : null;
    if (route) router.push(route);
  };

  return (
    <ScreenShell title="Appointment" onBack={back}>
      {loading ? <ActivityIndicator color={colors.focus} style={{ marginTop: 24 }} /> : null}
      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
      {justConfirmed && !message && booking?.status === 'Booked' ? (
        <MessageBox kind="success" title={depositConfirmationMessage(booking)} />
      ) : null}
      {hold ? <MessageBox kind={hold.kind} title={hold.title} /> : null}
      {paymentNotice ? <MessageBox kind={paymentNotice.kind} title={paymentNotice.title} /> : null}
      {paymentNotice?.detail ? <Text style={styles.note}>{paymentNotice.detail}</Text> : null}
      {othersNote ? <MessageBox kind="warning" title={othersNote} /> : null}
      {booking ? (
        <View style={styles.card}>
          <Text style={styles.title}>
            {booking.status === 'Booked' ? 'Appointment confirmed' : `Status: ${booking.statusLabel}`}
          </Text>
          <Text style={styles.type}>{booking.modeLabel}</Text>
          {rows.map((row) => (
            <View key={row.label} style={styles.row}>
              <Text style={styles.label}>{row.label}</Text>
              <Text style={styles.value}>{row.value}</Text>
            </View>
          ))}
          {policyNote ? <Text style={styles.note}>{policyNote}</Text> : null}
          {actions.canPay ? (
            <PrimaryButton
              title={paymentAttempt?.status === 'Pending' ? 'Continue payment' : 'Continue to deposit'}
              onPress={() => router.push(`/appointments/pay?appointmentId=${booking.appointmentId}`)}
              showArrow={false}
            />
          ) : null}
          {actions.canReschedule ? (
            <PrimaryButton
              title="Reschedule"
              onPress={startReschedule}
              showArrow={false}
              disabled={cancelling}
            />
          ) : null}
          {actions.canCancel ? (
            <GhostButton
              title={cancelling ? 'Cancelling…' : 'Cancel appointment'}
              onPress={confirmCancel}
              disabled={cancelling}
            />
          ) : null}
          {links.map((link) => (
            <GhostButton
              key={link.kind}
              title={link.label}
              onPress={() => router.push(`/appointments/${link.appointmentId}`)}
            />
          ))}
          {isDietitian && booking.clientUserId ? (
            <PrimaryButton
              title="Open client"
              onPress={() => router.push(`/clients/${booking.clientUserId}`)}
              showArrow={false}
            />
          ) : null}
          <PrimaryButton
            title="My appointments"
            onPress={() => router.replace('/appointments')}
            showArrow={false}
          />
        </View>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  card: {
    marginTop: 12,
    padding: 16,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.white,
    gap: 10,
  },
  title: { fontSize: 18, fontWeight: '600', color: colors.text },
  type: { fontSize: 15, fontWeight: '600', color: colors.focus, marginBottom: 4 },
  row: { gap: 2 },
  label: { fontSize: 12, color: colors.muted, textTransform: 'uppercase', letterSpacing: 0.4 },
  value: { fontSize: 14, color: colors.text },
  note: { fontSize: 13, lineHeight: 18, color: colors.muted },
});
