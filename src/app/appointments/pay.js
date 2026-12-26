import { router, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { getMyAppointment, payAppointmentDeposit } from '../../api/appointments';
import { OnlineDepositPayment } from '../../components/OnlineDepositPayment';
import { ScreenShell } from '../../components/ScreenShell';
import { MessageBox, PrimaryButton } from '../../components/ui';
import {
  depositPaymentView,
  holdView,
  paymentMethods,
  statusLabel,
} from '../../lib/appointmentBookingUi';
import { syncAppointmentReminders } from '../../lib/appointmentReminderScheduler';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

export default function PayAppointmentDepositScreen() {
  const params = useLocalSearchParams();
  const appointmentId = useMemo(() => {
    const raw = params.appointmentId;
    return Array.isArray(raw) ? raw[0] : raw;
  }, [params.appointmentId]);

  const [booking, setBooking] = useState(null);
  const [method, setMethod] = useState('Card');
  const [loading, setLoading] = useState(true);
  const [submitting, setSubmitting] = useState(false);
  const [message, setMessage] = useState(null);
  const [token, setToken] = useState(null);
  // FR-069: what GET /api/account/payments/methods returned (null until loaded).
  const [onlineMethods, setOnlineMethods] = useState(null);
  // FR-068: re-render every 15 s so the hold countdown and expiry stay current.
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 15000);
    return () => clearInterval(timer);
  }, []);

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
      setToken(session.accessToken);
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
      if (result.booking.status === 'Booked') {
        router.replace(`/appointments/${result.booking.appointmentId}`);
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

  // Only an unexpired PendingDeposit hold can be paid; anything else is shown without a payment form.
  const payment = depositPaymentView(booking, now);
  const hold = holdView(booking, now);
  // FR-063 isolated test deposit: only when the server reports no online payment method. While
  // FR-069 online methods are enabled it is never offered (the server refuses it as well).
  const legacyTestDeposit = onlineMethods?.available === false;

  const bookAgain = () => {
    if (!booking?.dietitianId) {
      router.replace('/appointments');
      return;
    }
    router.replace(`/appointments/book?dietitianId=${booking.dietitianId}&mode=${booking.mode || 'Online'}`);
  };

  // FR-069: the appointment changed during a payment (expired, cancelled, already confirmed).
  const refreshBooking = useCallback(async () => {
    if (!token || !appointmentId) return;
    const fresh = await getMyAppointment(token, appointmentId);
    if (fresh.unauthorized) {
      await expired();
      return;
    }
    if (!fresh.ok) return;
    setBooking(fresh.booking);
    if (fresh.booking.status === 'Booked') {
      router.replace(`/appointments/${fresh.booking.appointmentId}`);
    }
  }, [token, appointmentId, expired]);

  // FR-069: only the backend's verified Succeeded result gets here.
  const onlineConfirmed = useCallback(
    (attempt) => {
      if (attempt?.status !== 'Succeeded' || attempt?.appointmentStatus !== 'Booked') return;
      syncAppointmentReminders({ token });
      router.replace(`/appointments/${appointmentId}?confirmed=1`);
    },
    [token, appointmentId],
  );

  const onPay = async () => {
    if (!token || submitting || !booking || !payment.canPay) return;
    if (!legacyTestDeposit) return;
    setSubmitting(true);
    setMessage(null);
    try {
      const result = await payAppointmentDeposit(token, booking.appointmentId, {
        method,
        isolatedTestSettle: true,
      });
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        // FR-068: an expired or changed hold is shown in its fresh state.
        if (result.conflict) {
          const fresh = await getMyAppointment(token, booking.appointmentId);
          if (fresh.ok) setBooking(fresh.booking);
        }
        setMessage({ kind: 'error', title: result.title || 'Deposit failed.' });
        return;
      }
      // FR-066: the appointment is now Booked, so its reminders can be scheduled.
      syncAppointmentReminders({ token });
      // FR-068: the detail screen shows the confirmation.
      router.replace(`/appointments/${result.booking.appointmentId}?confirmed=1`);
    } finally {
      setSubmitting(false);
    }
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/appointments'));

  return (
    <ScreenShell title="Pay deposit" onBack={back}>
      {loading ? <ActivityIndicator color={colors.focus} style={{ marginTop: 24 }} /> : null}
      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}

      {booking ? (
        <View style={styles.stack}>
          <Text style={styles.title}>{booking.windowLabel}</Text>
          <Text style={styles.meta}>Type: {booking.modeLabel}</Text>
          <Text style={styles.meta}>Status: {statusLabel(booking.status)}</Text>
        </View>
      ) : null}

      {booking && !payment.canPay ? (
        <View style={styles.stack}>
          <MessageBox kind={payment.kind} title={payment.title} />
          {payment.expired && booking.dietitianId ? (
            <PrimaryButton
              title="Book again"
              onPress={() =>
                router.replace(
                  `/appointments/book?dietitianId=${booking.dietitianId}&mode=${booking.mode || 'Online'}`,
                )
              }
              showArrow={false}
            />
          ) : null}
          <PrimaryButton
            title="Open appointment"
            onPress={() => router.replace(`/appointments/${booking.appointmentId}`)}
            showArrow={false}
          />
        </View>
      ) : null}

      {booking && payment.canPay ? (
        <View style={styles.stack}>
          <Text style={styles.meta}>Consultation: {booking.priceLabel}</Text>
          <Text style={styles.meta}>Required deposit (50%): {booking.depositLabel}</Text>
          {hold ? <MessageBox kind={hold.kind} title={hold.title} /> : null}
        </View>
      ) : null}

      {booking && payment.canPay && legacyTestDeposit ? (
        <View style={styles.stack}>
          <View style={styles.notice}>
            <Text style={styles.noticeTitle}>Test payment only</Text>
            <Text style={styles.muted}>
              SmartNutrition cannot take real Card, Whish or OMT payments yet. Confirming records your
              deposit as a test payment and confirms the appointment. No money is charged.
            </Text>
          </View>

          <Text style={styles.label}>Payment method</Text>
          <View style={styles.row}>
            {paymentMethods().map((option) => {
              const selected = method === option.value;
              return (
                <Pressable
                  key={option.value}
                  accessibilityRole="button"
                  accessibilityState={{ selected }}
                  onPress={() => setMethod(option.value)}
                  style={[styles.chip, selected ? styles.chipSelected : null]}
                >
                  <Text style={styles.chipText}>{option.label}</Text>
                </Pressable>
              );
            })}
          </View>

          <PrimaryButton
            title={submitting ? 'Settling deposit…' : 'Confirm test deposit'}
            onPress={onPay}
            showArrow={false}
            disabled={submitting || !payment.canPay}
          />
        </View>
      ) : null}

      {booking && token ? (
        <OnlineDepositPayment
          token={token}
          appointmentId={booking.appointmentId}
          canStart={payment.canPay}
          onMethods={setOnlineMethods}
          onConfirmed={onlineConfirmed}
          onAppointmentChanged={refreshBooking}
          onUnauthorized={expired}
          onBookAgain={bookAgain}
        />
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  stack: { gap: 8, marginTop: 8 },
  title: { fontSize: 17, fontWeight: '600', color: colors.text },
  meta: { fontSize: 14, color: colors.muted },
  muted: { fontSize: 13, lineHeight: 18, color: colors.muted },
  label: { fontSize: 14, fontWeight: '600', color: colors.text, marginTop: 8 },
  notice: {
    marginTop: 8,
    padding: 12,
    borderRadius: radius.card,
    backgroundColor: colors.green,
    gap: 4,
  },
  noticeTitle: { fontSize: 14, fontWeight: '600', color: colors.text },
  row: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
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
