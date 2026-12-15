import Ionicons from '@expo/vector-icons/Ionicons';
import DateTimePicker from '@react-native-community/datetimepicker';
import { router, useLocalSearchParams } from 'expo-router';
import { useEffect, useMemo, useState } from 'react';
import { Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import { createClinicAvailability, listClinicAvailability, updateClinicAvailability } from '../../api/clinicAdmin';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { CLINIC_ADMIN_MESSAGES, expectedFromWindow, modesForDietitian } from '../../lib/clinicAdminUi';
import {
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

const single = (value) => (Array.isArray(value) ? value[0] || null : typeof value === 'string' && value ? value : null);

// FR-073: a clinic administrator adds or edits one availability window of a dietitian in their clinic. Same date and
// time controls and rules as the dietitian's own screen (FR-062). An edit sends the window as it was loaded; the server
// refuses it if someone changed the window in the meantime.
export default function ClinicAvailabilityEditScreen() {
  const params = useLocalSearchParams();
  const clinicId = single(params.clinicId);
  const availabilityId = single(params.availabilityId);
  const isEdit = Boolean(availabilityId);

  const initial = useMemo(() => defaultAvailabilityWindow(new Date()), []);
  const [start, setStart] = useState(initial.start);
  const [end, setEnd] = useState(initial.end);
  const [picker, setPicker] = useState(null); // { which: 'start' | 'end', mode: 'date' | 'time' }
  const [mode, setMode] = useState(null);
  const [dietitians, setDietitians] = useState([]);
  const [dietitianId, setDietitianId] = useState(single(params.dietitianId));
  const [loaded, setLoaded] = useState(null); // the window as loaded, for the expected-value check
  const [fieldErrors, setFieldErrors] = useState({});
  const [message, setMessage] = useState(null);
  const [loading, setLoading] = useState(true);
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
      if (!clinicId) {
        setMessage({ kind: 'error', title: CLINIC_ADMIN_MESSAGES.notFound });
        setLoading(false);
        return;
      }
      const result = await listClinicAvailability(session.accessToken, clinicId);
      if (cancelled) return;
      if (result.unauthorized) {
        await clearSession();
        router.replace('/sign-in?expired=1');
        return;
      }
      if (!result.ok) {
        setMessage(result);
        setLoading(false);
        return;
      }
      setDietitians(result.page.dietitians);
      if (isEdit) {
        const window = result.page.items.find((item) => item.availabilityId === availabilityId);
        if (!window || window.status !== 'Open') {
          setMessage({ kind: 'warning', title: 'That availability slot was not found.' });
        } else {
          if (!window.canEdit) {
            setMessage({ kind: 'warning', title: 'That slot has a pending or booked appointment and cannot be changed.' });
          }
          const loadedStart = partsFromInstant(window.startsAt);
          const loadedEnd = partsFromInstant(window.endsAt);
          if (loadedStart) setStart(loadedStart);
          if (loadedEnd) setEnd(loadedEnd);
          setDietitianId(window.dietitianId);
          setMode(window.mode);
          setLoaded(window);
        }
      } else if (!result.page.dietitians.some((item) => item.dietitianId === dietitianId)) {
        setDietitianId(result.page.dietitians.length === 1 ? result.page.dietitians[0].dietitianId : null);
      }
      setLoading(false);
    })();
    return () => {
      cancelled = true;
    };
    // Loads once per window being edited (the preselected dietitian is read only on the first load).
  }, [clinicId, availabilityId]);

  const dietitian = dietitians.find((item) => item.dietitianId === dietitianId) ?? null;
  const modes = useMemo(() => modesForDietitian(dietitian), [dietitian]);
  useEffect(() => {
    if (modes.length && !modes.some((option) => option.value === mode)) setMode(modes[0].value);
  }, [dietitianId, modes, mode]);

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
    if (Platform.OS !== 'ios') setPicker(null);
    if (!current || event?.type === 'dismissed' || !picked) return;
    applyPicked(current.which, current.mode, picked);
  };

  const backToList = () => router.replace({ pathname: '/clinic/availability', params: { clinicId } });

  const submit = async () => {
    if (!token || submitting || !clinicId) return;
    setPicker(null);
    const errors = validateAvailabilityWindow({ start, end, mode: mode || '', now: new Date() });
    if (!dietitian) errors.dietitian = 'Choose a dietitian.';
    setFieldErrors(errors);
    setMessage(null);
    if (Object.keys(errors).length > 0) return;

    setSubmitting(true);
    try {
      const payload = buildAvailabilityPayload({ start, end, mode });
      const result = isEdit
        ? await updateClinicAvailability(token, clinicId, availabilityId, { ...payload, expected: expectedFromWindow(loaded) })
        : await createClinicAvailability(token, clinicId, { ...payload, dietitianId });
      if (result.unauthorized) {
        await clearSession();
        router.replace('/sign-in?expired=1');
        return;
      }
      if (!result.ok) {
        setMessage(result);
        return;
      }
      backToList();
    } finally {
      setSubmitting(false);
    }
  };

  const back = () => (router.canGoBack() ? router.back() : backToList());
  const summary = describeAvailabilityWindow(start, end);
  const today = startOfLocalDay(new Date());
  const startDay = partsToDate(start) ? startOfLocalDay(partsToDate(start)) : today;
  const editable = !isEdit || Boolean(loaded?.canEdit);

  const field = (which, pickerMode, icon, label, value) => {
    const open = picker?.which === which && picker?.mode === pickerMode;
    return (
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={`${which === 'start' ? 'Start' : 'End'} ${pickerMode}: ${value}. Tap to change.`}
        onPress={() => setPicker(open && Platform.OS === 'ios' ? null : { which, mode: pickerMode })}
        disabled={submitting || !editable}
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

  const chip = (key, label, selected, onPress, disabled) => (
    <Pressable
      key={key}
      accessibilityRole="button"
      accessibilityState={{ selected, disabled }}
      onPress={onPress}
      disabled={disabled}
      style={[styles.chip, selected ? styles.chipSelected : null]}
    >
      <Text style={[styles.chipText, selected ? styles.chipTextSelected : null]}>{label}</Text>
    </Pressable>
  );

  return (
    <ScreenShell title={isEdit ? 'Edit clinic availability' : 'Add clinic availability'} onBack={back}>
      <Text style={styles.lead}>Choose when the dietitian is free. Open windows appear on their profile for clients to book.</Text>

      {message ? <MessageBox kind={message.kind} title={message.title} errors={message.errors} /> : null}
      {loading ? <Text style={styles.muted}>Loading…</Text> : null}

      {!loading && (!isEdit || loaded) ? (
        <View style={styles.form}>
          <Text style={styles.label}>Dietitian</Text>
          {dietitians.length === 0 ? <Text style={styles.muted}>{CLINIC_ADMIN_MESSAGES.noAvailabilityDietitians}</Text> : null}
          <View style={styles.chips}>
            {dietitians.map((item) =>
              chip(item.dietitianId, item.name, dietitianId === item.dietitianId, () => setDietitianId(item.dietitianId), isEdit || submitting),
            )}
          </View>
          {fieldErrors.dietitian ? <Text style={styles.error}>{fieldErrors.dietitian}</Text> : null}

          {section('start', 'Starts')}
          {section('end', 'Ends')}
          {summary ? (
            <Text style={styles.summary}>
              {formatTimeLabel(start)} – {formatTimeLabel(end)} · {summary}
            </Text>
          ) : null}
          <Text style={styles.muted}>Times use this phone&apos;s time zone{timeZone ? ` (${timeZone})` : ''}.</Text>

          <Text style={styles.label}>Appointment type</Text>
          {dietitian && modes.length === 0 ? (
            <Text style={styles.error}>This dietitian profile does not offer online or in-person appointments.</Text>
          ) : null}
          <View style={styles.chips}>
            {modes.map((option) => chip(option.value, option.label, mode === option.value, () => setMode(option.value), submitting || !editable))}
          </View>
          {fieldErrors.mode ? <Text style={styles.error}>{fieldErrors.mode}</Text> : null}

          <PrimaryButton
            title={submitting ? 'Saving…' : isEdit ? 'Save changes' : 'Add availability'}
            onPress={submit}
            showArrow={false}
            disabled={submitting || !editable || !dietitian || modes.length === 0}
          />
        </View>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 12 },
  muted: { fontSize: 14, color: colors.muted, marginTop: 8 },
  form: { gap: 8, marginTop: 8 },
  label: { fontSize: 14, fontWeight: '600', color: colors.text, marginTop: 8 },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  chip: {
    borderWidth: 1,
    borderColor: colors.border,
    borderRadius: radius.card,
    paddingHorizontal: 12,
    paddingVertical: 10,
    backgroundColor: colors.white,
  },
  chipSelected: { borderColor: colors.focus, backgroundColor: colors.green },
  chipText: { fontSize: 14, color: colors.text },
  chipTextSelected: { fontWeight: '600' },
  card: {
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.white,
    borderRadius: radius.card,
    padding: 14,
    gap: 10,
  },
  cardError: { borderColor: colors.danger },
  cardTitle: { fontSize: 15, fontWeight: '700', color: colors.text },
  fieldRow: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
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
  fieldOpen: { borderColor: colors.focus },
  fieldLabel: { fontSize: 12, color: colors.muted },
  fieldValue: { fontSize: 15, fontWeight: '600', color: colors.text },
  inlinePicker: { alignItems: 'stretch', gap: 8 },
  summary: { fontSize: 14, fontWeight: '600', color: colors.text, marginTop: 4 },
  error: { fontSize: 13, lineHeight: 18, color: colors.danger },
});
