import { router, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useMemo, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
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
import { Chip, IconBadge, PillButton, TextLink, TextLinks, Tile, TileLabel } from '../../components/modern';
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
import { colors, font, radius, ui, uiRadius } from '../../theme';

// Regular-user redesign. Display grouping only: every row from appointmentDetailRows() is still shown.
const STATUS_TONES = Object.freeze({ Booked: 'sage', PendingDeposit: 'sand', Cancelled: 'blush' });
const WHEN_LABELS = new Set(['Date', 'Time']);
const FEE_LABELS = new Set(['Consultation', 'Deposit', 'Payment']);

function DetailRow({ label, value, last }) {
  return (
    <View style={[styles.mRow, !last && styles.mRowLine]}>
      <Text style={styles.mLabel}>{label}</Text>
      <Text style={styles.mValue}>{value}</Text>
    </View>
  );
}

function DetailSection({ iconName, tone, title, rows }) {
  if (!rows.length) return null;
  return (
    <View style={styles.mSection}>
      <View style={styles.mSectionHead}>
        <IconBadge iconName={iconName} tone={tone} size={30} />
        <Text style={styles.mSectionTitle}>{title}</Text>
      </View>
      {rows.map((row, index) => (
        <DetailRow key={row.label} label={row.label} value={row.value} last={index === rows.length - 1} />
      ))}
    </View>
  );
}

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

  // Users and dietitians share this layout; dietitians also get Open client and never the payment notices.
  {
    const tone = STATUS_TONES[booking?.status] ?? 'mist';
    const value = (label) => rows.find((row) => row.label === label)?.value;
    const whenRows = rows.filter((row) => WHEN_LABELS.has(row.label));
    const feeRows = rows.filter((row) => FEE_LABELS.has(row.label));
    const otherRows = rows.filter((row) => !WHEN_LABELS.has(row.label) && !FEE_LABELS.has(row.label) && row.label !== 'Status');
    return (
      <ScreenShell title="Appointment" onBack={back}>
        {loading ? <ActivityIndicator color={ui.sageInk} style={{ marginTop: 24 }} /> : null}
        <View style={styles.mMessages}>
          {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
          {justConfirmed && !message && booking?.status === 'Booked' ? (
            <MessageBox kind="success" title={depositConfirmationMessage(booking)} />
          ) : null}
          {hold ? <MessageBox kind={hold.kind} title={hold.title} /> : null}
          {paymentNotice ? <MessageBox kind={paymentNotice.kind} title={paymentNotice.title} /> : null}
          {paymentNotice?.detail ? <Text style={styles.mNote}>{paymentNotice.detail}</Text> : null}
          {othersNote ? <MessageBox kind="warning" title={othersNote} /> : null}
        </View>
        {booking ? (
          <>
            <Tile tone={tone} style={styles.mHero}>
              <View style={styles.mHeroTop}>
                <IconBadge iconName={booking.mode === 'InPerson' ? 'location-outline' : 'videocam-outline'} tone="white" size={44} />
                <View style={{ flex: 1, minWidth: 0 }}>
                  <TileLabel tone={tone}>{(booking.modeLabel || 'Appointment').toUpperCase()}</TileLabel>
                  <Text style={styles.mHeroTitle}>
                    {booking.status === 'Booked' ? 'Appointment confirmed' : `Status: ${booking.statusLabel}`}
                  </Text>
                </View>
                <Chip label={booking.statusLabel} tone="white" />
              </View>
              {whenRows.length ? (
                <View style={styles.mWhen}>
                  {value('Date') ? (
                    <View style={styles.mWhenItem}>
                      <Ionicons name="calendar-outline" size={16} color={ui.ink} />
                      <Text style={styles.mWhenText}>{value('Date')}</Text>
                    </View>
                  ) : null}
                  {value('Time') ? (
                    <View style={styles.mWhenItem}>
                      <Ionicons name="time-outline" size={16} color={ui.ink} />
                      <Text style={styles.mWhenText}>{value('Time')}</Text>
                    </View>
                  ) : null}
                </View>
              ) : null}
            </Tile>

            <DetailSection iconName="person-outline" tone="lavender" title="Appointment" rows={otherRows} />
            <DetailSection iconName="card-outline" tone="sand" title="Price and payment" rows={feeRows} />

            {policyNote ? (
              <View style={styles.mPolicy}>
                <View style={styles.mSectionHead}>
                  <Ionicons name="shield-checkmark-outline" size={18} color={ui.mistInk} />
                  <Text style={styles.mSectionTitle}>Cancellation policy</Text>
                </View>
                <Text style={styles.mPolicyText}>{policyNote}</Text>
              </View>
            ) : null}

            <View style={styles.mActions}>
              {actions.canPay ? (
                <PillButton
                  title={paymentAttempt?.status === 'Pending' ? 'Continue payment' : 'Continue to deposit'}
                  onPress={() => router.push(`/appointments/pay?appointmentId=${booking.appointmentId}`)}
                />
              ) : null}
              {actions.canReschedule ? (
                <PillButton title="Reschedule" onPress={startReschedule} disabled={cancelling} />
              ) : null}
              {actions.canCancel ? (
                <PillButton
                  title={cancelling ? 'Cancelling…' : 'Cancel appointment'}
                  onPress={confirmCancel}
                  disabled={cancelling}
                  light
                />
              ) : null}
              {links.length ? (
                <TextLinks>
                  {links.map((link) => (
                    <TextLink
                      key={link.kind}
                      title={link.label}
                      onPress={() => router.push(`/appointments/${link.appointmentId}`)}
                    />
                  ))}
                </TextLinks>
              ) : null}
              {isDietitian && booking.clientUserId ? (
                <PillButton title="Open client" onPress={() => router.push(`/clients/${booking.clientUserId}`)} />
              ) : null}
              <PillButton title="My appointments" onPress={() => router.replace('/appointments')} light />
            </View>
          </>
        ) : null}
      </ScreenShell>
    );
  }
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
  type: { fontSize: 15, fontWeight: '600', color: colors.success, marginBottom: 4 },
  row: { gap: 2 },
  label: { fontSize: 12, color: colors.muted, textTransform: 'uppercase', letterSpacing: 0.4 },
  value: { fontSize: 14, color: colors.text },
  note: { fontSize: 13, lineHeight: 18, color: colors.muted },
  // Regular-user redesign.
  mMessages: { gap: 8 },
  mNote: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  mHero: { marginTop: 8, padding: 16, gap: 12 },
  mHeroTop: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  mHeroTitle: { fontFamily: font.bold, fontSize: 19, color: ui.ink, letterSpacing: -0.3 },
  mWhen: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  mWhenItem: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 6,
    paddingHorizontal: 12,
    paddingVertical: 8,
    borderRadius: uiRadius.pill,
    backgroundColor: ui.card,
  },
  mWhenText: { fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  mSection: {
    marginTop: 12,
    paddingHorizontal: 14,
    paddingVertical: 12,
    borderRadius: uiRadius.tile,
    borderWidth: 1,
    borderColor: ui.line,
    backgroundColor: ui.card,
  },
  mSectionHead: { flexDirection: 'row', alignItems: 'center', gap: 10, marginBottom: 4 },
  mSectionTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  mRow: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'flex-start', gap: 12, paddingVertical: 9 },
  mRowLine: { borderBottomWidth: 1, borderBottomColor: ui.line },
  mLabel: { fontFamily: font.regular, fontSize: 12, color: ui.muted, flexShrink: 0, maxWidth: '42%' },
  mValue: { fontFamily: font.medium, fontSize: 13, color: ui.ink, flexShrink: 1, textAlign: 'right' },
  mPolicy: { marginTop: 12, padding: 14, borderRadius: uiRadius.tile, backgroundColor: ui.mist, gap: 4 },
  mPolicyText: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.ink },
  mActions: { marginTop: 16, gap: 10 },
});
