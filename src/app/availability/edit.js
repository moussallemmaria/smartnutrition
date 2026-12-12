import Ionicons from '@expo/vector-icons/Ionicons';
import DateTimePicker from '@react-native-community/datetimepicker';
import { router, useLocalSearchParams } from 'expo-router';
import { useEffect, useMemo, useState } from 'react';
import { Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import {
  createDietitianAvailability,
  listDietitianAvailability,
  updateDietitianAvailability,
} from '../../api/dietitianAvailability';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  availabilityModes,
  buildAvailabilityPayload,
  defaultAvailabilityWindow,
  describeAvailabilityWindow,
  deviceTimeZone,
  formatDateLabel,
  formatTimeLabel,
  partsFromInstant,
  partsToDate,
  pickerValue,
  shiftEndWithStart,
  startOfLocalDay,
  validateAvailabilityWindow,
  withDate,
  withTime,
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

  // Local wall-clock selection on this device; converted to UTC instants only when saving.
  const initial = useMemo(() => defaultAvailabilityWindow(new Date()), []);
  const [start, setStart] = useState(initial.start);
  const [end, setEnd] = useState(initial.end);
  const [picker, setPicker] = useState(null); // { which: 'start' | 'end', mode: 'date' | 'time' }
  const [mode, setMode] = useState('Online');
  const [fieldErrors, setFieldErrors] = useState({});
  const [message, setMessage] = useState(null);
  const [loading, setLoading] = useState(isEdit);
  const [submitting, setSubmitting] = useState(false);
  const [token, setToken] = useState(null);
  const timeZone = useMemo(() => deviceTimeZone(), []);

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
      const loadedStart = partsFromInstant(slot.startsAt);
      const loadedEnd = partsFromInstant(slot.endsAt);
      if (loadedStart) setStart(loadedStart);
      if (loadedEnd) setEnd(loadedEnd);
      setMode(slot.mode || 'Online');
      setLoading(false);
    })();
    return () => {
      cancelled = true;
    };
  }, [availabilityId, isEdit]);

  const applyPicked = (target, pickerMode, picked) => {
    setFieldErrors({});
    if (target === 'start') {
      const next = pickerMode === 'date' ? withDate(start, picked) : withTime(start, picked);
      setEnd((currentEnd) => shiftEndWithStart(start, next, currentEnd));
      setStart(next);
    } else {
      setEnd(pickerMode === 'date' ? withDate(end, picked) : withTime(end, picked));
    }
  };

  const onPickerChange = (event, picked) => {
    const current = picker;
    // Android shows a dialog: close it on every answer. iOS shows an inline picker that stays open.
    if (Platform.OS !== 'ios') setPicker(null);
    if (!current || event?.type === 'dismissed' || !picked) return;
    applyPicked(current.which, current.mode, picked);
  };

  const submit = async () => {
    if (!token || submitting) return;
    setPicker(null);
    const errors = validateAvailabilityWindow({ start, end, mode, now: new Date() });
    setFieldErrors(errors);
    setMessage(null);
    if (Object.keys(errors).length > 0) return;

    setSubmitting(true);
    try {
      const payload = buildAvailabilityPayload({ start, end, mode });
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
  const summary = describeAvailabilityWindow(start, end);
  const today = startOfLocalDay(new Date());
  const startDay = partsToDate(start) ? startOfLocalDay(partsToDate(start)) : today;

  const field = (which, pickerMode, icon, label, value) => {
    const open = picker?.which === which && picker?.mode === pickerMode;
    return (
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={`${which === 'start' ? 'Start' : 'End'} ${pickerMode}: ${value}. Tap to change.`}
        onPress={() => setPicker(open && Platform.OS === 'ios' ? null : { which, mode: pickerMode })}
        disabled={submitting}
        style={[styles.field, open ? styles.fieldOpen : null]}
      >
        <Ionicons name={icon} size={18} color={colors.focus} />
        <View style={{ flex: 1 }}>
          <Text style={styles.fieldLabel}>{label}</Text>
          <Text style={styles.fieldValue}>{value}</Text>
        </View>
        <Ionicons name="chevron-down" size={16} color={colors.muted} />
      </Pressable>
    );
  };

  const pickerFor = (which) => {
    if (!picker || picker.which !== which) return null;
    const parts = which === 'start' ? start : end;
    const element = (
      <DateTimePicker
        value={pickerValue(parts)}
        mode={picker.mode}
        display={Platform.OS === 'ios' ? (picker.mode === 'date' ? 'inline' : 'spinner') : 'default'}
        is24Hour={false}
        minimumDate={picker.mode === 'date' ? (which === 'start' ? today : startDay) : undefined}
        minuteInterval={Platform.OS === 'ios' ? 5 : undefined}
        themeVariant="light"
        onChange={onPickerChange}
      />
    );
    if (Platform.OS !== 'ios') return element;
    return (
      <View style={styles.inlinePicker}>
        {element}
        <GhostButton title="Done" onPress={() => setPicker(null)} />
      </View>
    );
  };

  const section = (which, title) => {
    const parts = which === 'start' ? start : end;
    const error = which === 'start' ? fieldErrors.startsAt : fieldErrors.endsAt;
    return (
      <View style={[styles.card, error ? styles.cardError : null]}>
        <Text style={styles.cardTitle}>{title}</Text>
        <View style={styles.fieldRow}>
          {field(which, 'date', 'calendar-outline', 'Date', formatDateLabel(parts))}
          {field(which, 'time', 'time-outline', 'Time', formatTimeLabel(parts))}
        </View>
        {pickerFor(which)}
        {error ? <Text style={styles.error}>{error}</Text> : null}
      </View>
    );
  };

  return (
    <ScreenShell title={isEdit ? 'Edit availability' : 'Add availability'} onBack={back}>
      <Text style={styles.lead}>
        Choose when you are free. Open windows appear on your public dietitian profile for Regular
        Users.
      </Text>

      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}

      {loading ? <Text style={styles.muted}>Loading…</Text> : null}

      {!loading ? (
        <View style={styles.form}>
          {section('start', 'Starts')}
          {section('end', 'Ends')}

          {summary ? (
            <Text style={styles.summary}>
              {formatTimeLabel(start)} – {formatTimeLabel(end)} · {summary}
            </Text>
          ) : null}
          <Text style={styles.muted}>
            Times use this phone's time zone{timeZone ? ` (${timeZone})` : ''}.
          </Text>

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
  card: {
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.white,
    borderRadius: radius.card,
    padding: 14,
    gap: 10,
  },
  cardError: {
    borderColor: colors.danger,
  },
  cardTitle: {
    fontSize: 15,
    fontWeight: '700',
    color: colors.text,
  },
  fieldRow: {
    flexDirection: 'row',
    flexWrap: 'wrap',
    gap: 8,
  },
  field: {
    flexGrow: 1,
    flexBasis: 140,
    flexDirection: 'row',
    alignItems: 'center',
    gap: 10,
    borderWidth: 1,
    borderColor: colors.border,
    borderRadius: radius.card,
    paddingHorizontal: 12,
    paddingVertical: 10,
    backgroundColor: colors.background,
  },
  fieldOpen: {
    borderColor: colors.focus,
  },
  fieldLabel: {
    fontSize: 12,
    color: colors.muted,
  },
  fieldValue: {
    fontSize: 15,
    fontWeight: '600',
    color: colors.text,
  },
  inlinePicker: {
    alignItems: 'stretch',
    gap: 8,
  },
  summary: {
    fontSize: 14,
    fontWeight: '600',
    color: colors.text,
    marginTop: 4,
  },
  error: {
    fontSize: 13,
    lineHeight: 18,
    color: colors.danger,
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
