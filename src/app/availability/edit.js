import { router, useLocalSearchParams } from 'expo-router';
import { useEffect, useMemo, useState } from 'react';
import { Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import {
  createDietitianAvailability,
  listDietitianAvailability,
  updateDietitianAvailability,
} from '../../api/dietitianAvailability';
import { ScreenShell } from '../../components/ScreenShell';
import { MessageBox, PrimaryButton } from '../../components/ui';
import {
  availabilityModes,
  fromLocalInputToIso,
  toIsoLocalInput,
  validateAvailabilityForm,
} from '../../lib/dietitianAvailabilityUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

export default function DietitianAvailabilityEditScreen() {
  const params = useLocalSearchParams();
  const availabilityId = useMemo(() => {
    const raw = params.availabilityId;
    if (Array.isArray(raw)) return raw[0] || null;
    return raw || null;
  }, [params.availabilityId]);
  const isEdit = Boolean(availabilityId);

  const [startsLocal, setStartsLocal] = useState('');
  const [endsLocal, setEndsLocal] = useState('');
  const [mode, setMode] = useState('Online');
  const [fieldErrors, setFieldErrors] = useState({});
  const [message, setMessage] = useState(null);
  const [loading, setLoading] = useState(isEdit);
  const [submitting, setSubmitting] = useState(false);
  const [token, setToken] = useState(null);

  useEffect(() => {
    let cancelled = false;
    (async () => {
      const session = await loadSession();
      if (!session) {
        await clearSession();
        router.replace('/sign-in?expired=1');
        return;
      }
      if (cancelled) return;
      setToken(session.accessToken);
      if (!isEdit) {
        setLoading(false);
        return;
      }
      const result = await listDietitianAvailability(session.accessToken, { force: true });
      if (cancelled) return;
      if (result.unauthorized) {
        await clearSession();
        router.replace('/sign-in?expired=1');
        return;
      }
      if (!result.ok) {
        setMessage({ kind: 'error', title: result.title || 'Availability could not be loaded.' });
        setLoading(false);
        return;
      }
      const slot = result.items.find((item) => item.availabilityId === availabilityId);
      if (!slot) {
        setMessage({ kind: 'warning', title: 'That availability slot was not found.' });
        setLoading(false);
        return;
      }
      if (!slot.canEdit) {
        setMessage({
          kind: 'warning',
          title: 'That slot cannot be edited because it has a pending or booked appointment.',
        });
      }
      setStartsLocal(toIsoLocalInput(slot.startsAt));
      setEndsLocal(toIsoLocalInput(slot.endsAt));
      setMode(slot.mode || 'Online');
      setLoading(false);
    })();
    return () => {
      cancelled = true;
    };
  }, [availabilityId, isEdit]);

  const submit = async () => {
    if (!token || submitting) return;
    const startsAt = fromLocalInputToIso(startsLocal);
    const endsAt = fromLocalInputToIso(endsLocal);
    const errors = validateAvailabilityForm({ startsAt, endsAt, mode });
    setFieldErrors(errors);
    setMessage(null);
    if (Object.keys(errors).length > 0) return;

    setSubmitting(true);
    try {
      const payload = { startsAt, endsAt, mode };
      const result = isEdit
        ? await updateDietitianAvailability(token, availabilityId, payload)
        : await createDietitianAvailability(token, payload);
      if (result.unauthorized) {
        await clearSession();
        router.replace('/sign-in?expired=1');
        return;
      }
      if (!result.ok) {
        setMessage({
          kind: 'error',
          title: result.title || (isEdit ? 'Update failed.' : 'Create failed.'),
        });
        return;
      }
      router.replace('/availability');
    } finally {
      setSubmitting(false);
    }
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/availability'));

  return (
    <ScreenShell title={isEdit ? 'Edit availability' : 'Add availability'} onBack={back}>
      <Text style={styles.lead}>
        Times are interpreted in this device’s local timezone and stored as absolute instants. Open
        windows appear on your public dietitian profile for Regular Users.
      </Text>

      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}

      {loading ? <Text style={styles.muted}>Loading…</Text> : null}

      {!loading ? (
        <View style={styles.form}>
          <Text style={styles.label}>Start</Text>
          <TextInput
            value={startsLocal}
            onChangeText={setStartsLocal}
            placeholder="YYYY-MM-DDTHH:MM"
            placeholderTextColor={colors.muted}
            autoCapitalize="none"
            autoCorrect={false}
            style={styles.input}
          />
          {fieldErrors.startsAt ? <Text style={styles.error}>{fieldErrors.startsAt}</Text> : null}

          <Text style={styles.label}>End</Text>
          <TextInput
            value={endsLocal}
            onChangeText={setEndsLocal}
            placeholder="YYYY-MM-DDTHH:MM"
            placeholderTextColor={colors.muted}
            autoCapitalize="none"
            autoCorrect={false}
            style={styles.input}
          />
          {fieldErrors.endsAt ? <Text style={styles.error}>{fieldErrors.endsAt}</Text> : null}

          <Text style={styles.label}>Appointment type</Text>
          <View style={styles.modes}>
            {availabilityModes().map((option) => {
              const selected = mode === option.value;
              return (
                <Pressable
                  key={option.value}
                  accessibilityRole="button"
                  onPress={() => setMode(option.value)}
                  style={[styles.modeChip, selected ? styles.modeChipSelected : null]}
                >
                  <Text style={[styles.modeText, selected ? styles.modeTextSelected : null]}>
                    {option.label}
                  </Text>
                </Pressable>
              );
            })}
          </View>
          {fieldErrors.mode ? <Text style={styles.error}>{fieldErrors.mode}</Text> : null}

          <PrimaryButton
            title={submitting ? 'Saving…' : isEdit ? 'Save changes' : 'Create availability'}
            onPress={submit}
            showArrow={false}
            disabled={submitting || loading}
          />
        </View>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: {
    fontSize: 14,
    lineHeight: 20,
    color: colors.muted,
    marginBottom: 12,
  },
  muted: {
    fontSize: 14,
    color: colors.muted,
    marginTop: 12,
  },
  form: {
    gap: 8,
    marginTop: 8,
  },
  label: {
    fontSize: 14,
    fontWeight: '600',
    color: colors.text,
    marginTop: 8,
  },
  input: {
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.white,
    borderRadius: radius.card,
    paddingHorizontal: 14,
    paddingVertical: 12,
    fontSize: 15,
    color: colors.text,
  },
  error: {
    fontSize: 13,
    color: colors.focus,
  },
  modes: {
    flexDirection: 'row',
    flexWrap: 'wrap',
    gap: 8,
  },
  modeChip: {
    borderWidth: 1,
    borderColor: colors.border,
    borderRadius: radius.card,
    paddingHorizontal: 12,
    paddingVertical: 10,
    backgroundColor: colors.white,
  },
  modeChipSelected: {
    borderColor: colors.focus,
    backgroundColor: colors.green,
  },
  modeText: {
    fontSize: 14,
    color: colors.text,
  },
  modeTextSelected: {
    fontWeight: '600',
  },
});
