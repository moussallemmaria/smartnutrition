import { router, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { createAppointmentBooking, listBookableAppointments } from '../../api/appointments';
import { ScreenShell } from '../../components/ScreenShell';
import { MessageBox, PrimaryButton } from '../../components/ui';
import {
  describeBookableState,
  modeLabel,
  validateBookingStart,
} from '../../lib/appointmentBookingUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

export default function BookAppointmentScreen() {
  const params = useLocalSearchParams();
  const dietitianId = useMemo(() => {
    const raw = params.dietitianId;
    return Array.isArray(raw) ? raw[0] : raw;
  }, [params.dietitianId]);

  const [mode, setMode] = useState('Online');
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
      const result = await listBookableAppointments(session.accessToken, {
        dietitianId,
        mode,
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
      setBookable(result);
    } catch (error) {
      setMessage({ kind: 'error', title: error?.message || 'Availability could not be loaded.' });
    } finally {
      setLoading(false);
    }
  }, [dietitianId, expired, mode]);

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
    try {
      const result = await createAppointmentBooking(token, {
        dietitianId,
        availabilityId: selectedId,
        mode,
        idempotencyKey: `${dietitianId}:${selectedId}:${mode}`,
      });
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setMessage({ kind: 'error', title: result.title || 'Booking could not be started.' });
        return;
      }
      router.push(`/appointments/pay?appointmentId=${result.booking.appointmentId}`);
    } finally {
      setSubmitting(false);
    }
  };

  const back = () =>
    router.canGoBack() ? router.back() : router.replace(`/dietitians/${dietitianId}`);

  return (
    <ScreenShell title="Book appointment" onBack={back}>
      <Text style={styles.lead}>
        Choose Online or In person, then pick an open time. Prices and the required deposit come from
        the dietitian profile — the server validates them again.
      </Text>

      <Text style={styles.label}>Appointment type</Text>
      <View style={styles.row}>
        {['Online', 'InPerson'].map((value) => {
          const selected = mode === value;
          return (
            <Pressable
              key={value}
              onPress={() => setMode(value)}
              style={[styles.chip, selected ? styles.chipSelected : null]}
            >
              <Text style={styles.chipText}>{modeLabel(value)}</Text>
            </Pressable>
          );
        })}
      </View>
      {fieldErrors.mode ? <Text style={styles.error}>{fieldErrors.mode}</Text> : null}

      {bookable?.depositLabel ? (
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
                onPress={() => setSelectedId(item.availabilityId)}
                style={[styles.card, selected ? styles.cardSelected : null]}
              >
                <Text style={styles.cardTitle}>{item.windowLabel}</Text>
                <Text style={styles.meta}>Window: {item.windowMode}</Text>
              </Pressable>
            );
          })
        : null}
      {fieldErrors.availabilityId ? (
        <Text style={styles.error}>{fieldErrors.availabilityId}</Text>
      ) : null}

      <PrimaryButton
        title={submitting ? 'Reserving…' : 'Continue to deposit'}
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
  error: { fontSize: 13, color: colors.focus, marginBottom: 8 },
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
