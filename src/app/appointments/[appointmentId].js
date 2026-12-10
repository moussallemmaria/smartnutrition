import { router, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { getDietitianAppointment, getMyAppointment } from '../../api/appointments';
import { ScreenShell } from '../../components/ScreenShell';
import { MessageBox, PrimaryButton } from '../../components/ui';
import { appointmentDetailRows } from '../../lib/appointmentBookingUi';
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

  return (
    <ScreenShell title="Appointment" onBack={back}>
      {loading ? <ActivityIndicator color={colors.focus} style={{ marginTop: 24 }} /> : null}
      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
      {booking ? (
        <View style={styles.card}>
          <Text style={styles.title}>
            {booking.status === 'Booked' ? 'Appointment confirmed' : `Status: ${booking.status}`}
          </Text>
          <Text style={styles.type}>{booking.modeLabel}</Text>
          {rows.map((row) => (
            <View key={row.label} style={styles.row}>
              <Text style={styles.label}>{row.label}</Text>
              <Text style={styles.value}>{row.value}</Text>
            </View>
          ))}
          {!isDietitian && booking.status === 'PendingDeposit' ? (
            <PrimaryButton
              title="Continue to deposit"
              onPress={() => router.push(`/appointments/pay?appointmentId=${booking.appointmentId}`)}
              showArrow={false}
            />
          ) : null}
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
});
