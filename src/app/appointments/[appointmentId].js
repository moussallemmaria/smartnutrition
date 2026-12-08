import { router, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { getMyAppointment } from '../../api/appointments';
import { ScreenShell } from '../../components/ScreenShell';
import { MessageBox, PrimaryButton } from '../../components/ui';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

export default function AppointmentConfirmationScreen() {
  const params = useLocalSearchParams();
  const appointmentId = useMemo(() => {
    const raw = params.appointmentId;
    return Array.isArray(raw) ? raw[0] : raw;
  }, [params.appointmentId]);

  const [booking, setBooking] = useState(null);
  const [loading, setLoading] = useState(true);
  const [message, setMessage] = useState(null);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }
      const result = await getMyAppointment(session.accessToken, appointmentId);
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setMessage({ kind: 'error', title: result.title || 'Appointment unavailable.' });
        setLoading(false);
        return;
      }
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

  return (
    <ScreenShell title="Appointment" onBack={back}>
      {loading ? <ActivityIndicator color={colors.focus} style={{ marginTop: 24 }} /> : null}
      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
      {booking ? (
        <View style={styles.card}>
          <Text style={styles.title}>
            {booking.status === 'Booked' ? 'Appointment confirmed' : `Status: ${booking.status}`}
          </Text>
          <Text style={styles.meta}>{booking.windowLabel}</Text>
          <Text style={styles.meta}>Type: {booking.modeLabel}</Text>
          <Text style={styles.meta}>Consultation: {booking.priceLabel}</Text>
          <Text style={styles.meta}>Deposit: {booking.depositLabel}</Text>
          {booking.paymentStatus ? (
            <Text style={styles.meta}>
              Payment: {booking.paymentStatus}
              {booking.paymentMethod ? ` · ${booking.paymentMethod}` : ''}
              {booking.isolatedTestDeposit ? ' · isolated test' : ''}
            </Text>
          ) : null}
          {booking.status === 'PendingDeposit' ? (
            <PrimaryButton
              title="Continue to deposit"
              onPress={() => router.push(`/appointments/pay?appointmentId=${booking.appointmentId}`)}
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
    gap: 8,
  },
  title: { fontSize: 18, fontWeight: '600', color: colors.text },
  meta: { fontSize: 14, color: colors.muted },
});
