import { router, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import {
  createAppointmentBooking,
  listBookableAppointments,
  rescheduleAppointment,
} from '../../api/appointments';
import { ScreenShell } from '../../components/ScreenShell';
import { MessageBox, PrimaryButton } from '../../components/ui';
import {
  bookingIdempotencyKey,
  describeBookableState,
  modeLabel,
  newBookingAttemptId,
  normalizeAppointmentMode,
  offeredAppointmentModes,
  validateBookingStart,
} from '../../lib/appointmentBookingUi';
import { syncAppointmentReminders } from '../../lib/appointmentReminderScheduler';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

function parseOfferFlag(raw) {
  if (raw == null) return null;
  const value = Array.isArray(raw) ? raw[0] : raw;
  if (value === '1' || value === 'true' || value === true) return true;
  if (value === '0' || value === 'false' || value === false) return false;
  return null;
}

export default function BookAppointmentScreen() {
  const params = useLocalSearchParams();
  const attemptIdRef = useRef(newBookingAttemptId());
  const dietitianId = useMemo(() => {
    const raw = params.dietitianId;
    return Array.isArray(raw) ? raw[0] : raw;
  }, [params.dietitianId]);
  // FR-065: when present, this screen picks a new time for an existing Booked appointment.
  const rescheduleAppointmentId = useMemo(() => {
    const raw = params.rescheduleAppointmentId;
    const value = Array.isArray(raw) ? raw[0] : raw;
    return value || null;
  }, [params.rescheduleAppointmentId]);
  const isReschedule = Boolean(rescheduleAppointmentId);
  const initialMode = useMemo(() => {
    const raw = params.mode;
    return normalizeAppointmentMode(Array.isArray(raw) ? raw[0] : raw);
  }, [params.mode]);

  const initialOffers = useMemo(
    () =>
      offeredAppointmentModes({
        offersOnline: parseOfferFlag(params.offersOnline) !== false,
        offersInPerson: parseOfferFlag(params.offersInPerson) !== false,
      }),
    [params.offersOnline, params.offersInPerson],
  );

  const [offeredModes, setOfferedModes] = useState(initialOffers);
  const [mode, setMode] = useState(
    () =>
      (initialMode && (initialOffers.length === 0 || initialOffers.includes(initialMode))
        ? initialMode
        : initialOffers[0]) || 'Online',
  );
  const [selectedId, setSelectedId] = useState(null);
  const [bookable, setBookable] = useState(null);
  const [loading, setLoading] = useState(true);
  const [submitting, setSubmitting] = useState(false);
  const [message, setMessage] = useState(null);
  const [fieldErrors, setFieldErrors] = useState({});
  const [token, setToken] = useState(null);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    setLoading(true);
    setMessage(null);
    setSelectedId(null);
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }
      setToken(session.accessToken);
      if (!dietitianId) {
        setMessage({ kind: 'error', title: 'No dietitian was selected.' });
        setLoading(false);
        return;
      }
      const selectedMode = normalizeAppointmentMode(mode) || mode;
      const result = await listBookableAppointments(session.accessToken, {
        dietitianId,
        mode: selectedMode,
        rescheduleAppointmentId,
        force: true,
      });
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setBookable(null);
        setMessage({ kind: 'error', title: result.title || 'Availability could not be loaded.' });
        setLoading(false);
        return;
      }
      const nextOffers =
        result.offeredModes?.length > 0
          ? result.offeredModes
          : offeredAppointmentModes({
              offersOnline: result.offersOnline,
              offersInPerson: result.offersInPerson,
            });
      if (nextOffers.length > 0) {
        setOfferedModes(nextOffers);
        if (!nextOffers.includes(selectedMode)) {
          setMode(nextOffers[0]);
          setLoading(false);
          return;
        }
      }
      setBookable(result);
    } catch (error) {
      setMessage({ kind: 'error', title: error?.message || 'Availability could not be loaded.' });
    } finally {
      setLoading(false);
    }
  }, [dietitianId, expired, mode, rescheduleAppointmentId]);

  useEffect(() => {
    load();
  }, [load]);

  const view = describeBookableState({
    loading,
    error: message?.kind === 'error' && !bookable ? message : null,
    items: bookable?.items,
    mode,
  });

  const onContinue = async () => {
    if (!token || submitting) return;
    const errors = validateBookingStart({ mode, availabilityId: selectedId });
    setFieldErrors(errors);
    if (Object.keys(errors).length > 0) return;

    setSubmitting(true);
    setMessage(null);
    if (isReschedule) {
      try {
        const result = await rescheduleAppointment(token, rescheduleAppointmentId, {
          availabilityId: selectedId,
          mode,
        });
        if (result.unauthorized) {
          await expired();
          return;
        }
        if (!result.ok) {
          // The slot may have been taken or the booking changed: refresh the choices.
          if (result.conflict) await load();
          setMessage({ kind: result.kind || 'error', title: result.title || 'The appointment could not be rescheduled.' });
          return;
        }
        // FR-066: move reminders from the old time to the new one.
        syncAppointmentReminders({ token });
        router.replace(`/appointments/${result.booking.appointmentId}`);
      } finally {
        setSubmitting(false);
      }
      return;
    }
    try {
      const result = await createAppointmentBooking(token, {
        dietitianId,
        availabilityId: selectedId,
        mode,
        // One attempt id per visit: a double tap is recognised, a later booking of a freed slot is new.
        idempotencyKey: bookingIdempotencyKey({
          dietitianId,
          availabilityId: selectedId,
          mode,
          attemptId: attemptIdRef.current,
        }),
      });
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setMessage({ kind: 'error', title: result.title || 'Booking could not be started.' });
        return;
      }
      syncAppointmentReminders({ token });
      router.push(`/appointments/pay?appointmentId=${result.booking.appointmentId}`);
    } finally {
      setSubmitting(false);
    }
  };

  const back = () =>
    router.canGoBack() ? router.back() : router.replace(`/dietitians/${dietitianId}`);

  const modeChoices = offeredModes.length > 0 ? offeredModes : ['Online', 'InPerson'];

  return (
    <ScreenShell title={isReschedule ? 'Reschedule appointment' : 'Book appointment'} onBack={back}>
      {isReschedule ? (
        <Text style={styles.lead}>
          Pick a new time with the same dietitian. Your original price stays the same and the deposit
          you already paid moves to the new time — there is no new charge. A booking can be
          rescheduled only once.
        </Text>
      ) : (
        <Text style={styles.lead}>
          Choose an offered consultation type, then pick an open time. Prices and the required deposit
          come from the dietitian profile — the server validates them again.
        </Text>
      )}

      <Text style={styles.label}>Appointment type</Text>
      <View style={styles.row}>
        {modeChoices.map((value) => {
          const selected = mode === value;
          return (
            <Pressable
              key={value}
              accessibilityRole="button"
              accessibilityState={{ selected }}
              onPress={() => setMode(value)}
              style={[styles.chip, selected ? styles.chipSelected : null]}
            >
              <Text style={styles.chipText}>{modeLabel(value)}</Text>
            </Pressable>
          );
        })}
      </View>
      {fieldErrors.mode ? <Text style={styles.error}>{fieldErrors.mode}</Text> : null}

      {mode === 'InPerson' && bookable?.clinicAddress ? (
        <Text style={styles.meta}>Clinic: {bookable.clinicAddress}</Text>
      ) : null}
      {mode === 'Online' ? <Text style={styles.meta}>Online consultation</Text> : null}

      {!isReschedule && bookable?.depositLabel ? (
        <Text style={styles.meta}>
          Consultation {bookable.priceLabel} · Required deposit {bookable.depositLabel} (50%)
        </Text>
      ) : null}

      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}

      {view.kind === 'loading' ? <ActivityIndicator color={colors.focus} style={{ marginTop: 16 }} /> : null}
      {view.kind === 'error' ? (
        <PrimaryButton title="Retry" onPress={load} showArrow={false} />
      ) : null}
      {view.kind === 'empty' ? (
        <View style={styles.empty}>
          <Text style={styles.emptyTitle}>{view.title}</Text>
          {view.hint ? <Text style={styles.muted}>{view.hint}</Text> : null}
        </View>
      ) : null}

      {view.kind === 'ready'
        ? view.items.map((item) => {
            const selected = selectedId === item.availabilityId;
            return (
              <Pressable
                key={item.availabilityId}
                accessibilityRole="button"
                accessibilityState={{ selected }}
                onPress={() => setSelectedId(item.availabilityId)}
                style={[styles.card, selected ? styles.cardSelected : null]}
              >
                <Text style={styles.cardTitle}>{item.windowLabel}</Text>
                <Text style={styles.meta}>
                  {item.appointmentModeLabel} · Window {item.windowMode}
                </Text>
              </Pressable>
            );
          })
        : null}
      {fieldErrors.availabilityId ? (
        <Text style={styles.error}>{fieldErrors.availabilityId}</Text>
      ) : null}

      <PrimaryButton
        title={
          isReschedule
            ? submitting
              ? 'Rescheduling…'
              : 'Confirm new time'
            : submitting
              ? 'Reserving…'
              : 'Continue to deposit'
        }
        onPress={onContinue}
        showArrow={false}
        disabled={submitting || loading || !selectedId}
      />
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 12 },
  label: { fontSize: 14, fontWeight: '600', color: colors.text, marginBottom: 8 },
  row: { flexDirection: 'row', gap: 8, marginBottom: 12 },
  chip: {
    borderWidth: 1,
    borderColor: colors.border,
    borderRadius: radius.card,
    paddingHorizontal: 12,
    paddingVertical: 10,
    backgroundColor: colors.white,
  },
  chipSelected: { borderColor: colors.focus, backgroundColor: colors.green },
  chipText: { color: colors.text, fontSize: 14 },
  meta: { fontSize: 13, color: colors.muted, marginBottom: 8 },
  muted: { fontSize: 13, color: colors.muted, lineHeight: 18 },
  error: { fontSize: 13, color: colors.danger, marginBottom: 8 },
  empty: { padding: 16, borderRadius: radius.card, backgroundColor: colors.green, gap: 6, marginBottom: 12 },
  emptyTitle: { fontSize: 16, fontWeight: '600', color: colors.text },
  card: {
    borderWidth: 1,
    borderColor: colors.border,
    borderRadius: radius.card,
    padding: 14,
    marginBottom: 8,
    backgroundColor: colors.white,
    gap: 4,
  },
  cardSelected: { borderColor: colors.focus },
  cardTitle: { fontSize: 15, fontWeight: '600', color: colors.text },
});
