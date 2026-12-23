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
import { SoftNote, TopTitle } from '../../components/calmPage';
import { dietitianStyles as ds } from '../../components/dietitianCalm';
import { PillButton, PillToggle, TONES } from '../../components/modern';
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
import { font, ui } from '../../theme';

// Short labels so the three choices fit one toggle row.
const MODE_SHORT = { Online: 'Online', InPerson: 'In person', Either: 'Both' };

// FR-062. Add or edit one open window. Calm layout 2026-12-23: two cards (starts, ends),
// a summary line, the visit type toggle and the save button at the bottom.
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

  const field = (which, pickerMode, icon, value) => {
    const wide = pickerMode === 'date';
    const open = picker?.which === which && picker?.mode === pickerMode;
    return (
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={`${which === 'start' ? 'Start' : 'End'} ${pickerMode}: ${value}. Tap to change.`}
        onPress={() => setPicker(open && Platform.OS === 'ios' ? null : { which, mode: pickerMode })}
        disabled={submitting}
        style={({ pressed }) => [styles.field, wide && styles.fieldWide, open && styles.fieldOpen, pressed && ds.pressed]}
      >
        <Ionicons name={icon} size={16} color={TONES.sage.ink} />
        <Text style={styles.fieldValue} numberOfLines={1}>{value}</Text>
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
        <Pressable accessibilityRole="button" onPress={() => setPicker(null)} style={ds.link}>
          <Text style={ds.linkText}>Done</Text>
        </Pressable>
      </View>
    );
  };

  const section = (which, title, iconName) => {
    const parts = which === 'start' ? start : end;
    const error = which === 'start' ? fieldErrors.startsAt : fieldErrors.endsAt;
    return (
      <View style={[styles.card, error && styles.cardError]}>
        <View style={styles.cardHead}>
          <Ionicons name={iconName} size={16} color={ui.inkSoft} />
          <Text style={styles.cardTitle}>{title}</Text>
        </View>
        <View style={styles.fieldRow}>
          {field(which, 'date', 'calendar-outline', formatDateLabel(parts))}
          {field(which, 'time', 'time-outline', formatTimeLabel(parts))}
        </View>
        {pickerFor(which)}
        {error ? <Text style={ds.error}>{error}</Text> : null}
      </View>
    );
  };

  return (
    <ScreenShell
      variant="modern"
      topTitle={<TopTitle>{isEdit ? 'Edit availability' : 'Add availability'}</TopTitle>}
      onBack={back}
      footer={
        !loading ? (
          <PillButton
            title={submitting ? 'Saving…' : isEdit ? 'Save changes' : 'Create availability'}
            onPress={submit}
            disabled={submitting || loading}
          />
        ) : null
      }
    >
      {message ? (
        <SoftNote iconName="alert-circle-outline" tone={message.kind === 'error' ? 'blush' : 'sand'}>
          {message.title}
        </SoftNote>
      ) : null}
      {loading ? <Text style={ds.muted}>Loading…</Text> : null}

      {!loading ? (
        <>
          {section('start', 'Starts', 'play-circle-outline')}
          {section('end', 'Ends', 'stop-circle-outline')}

          {summary ? (
            <View style={styles.summary}>
              <Ionicons name="hourglass-outline" size={16} color={TONES.lavender.ink} />
              <Text style={styles.summaryText}>
                {formatTimeLabel(start)} – {formatTimeLabel(end)} · {summary}
              </Text>
            </View>
          ) : null}

          <Text style={ds.section}>Visit type</Text>
          <PillToggle
            options={availabilityModes().map((option) => ({ value: option.value, label: MODE_SHORT[option.value] || option.label }))}
            value={mode}
            onChange={setMode}
            green
          />
          {fieldErrors.mode ? <Text style={ds.error}>{fieldErrors.mode}</Text> : null}

          <Text style={[ds.tiny, styles.centerText]}>
            Times use this phone's time zone{timeZone ? ` (${timeZone})` : ''}. Open times appear on your public profile.
          </Text>
        </>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  card: { backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, padding: 14, gap: 10 },
  cardError: { borderColor: '#E3A5A5' },
  cardHead: { flexDirection: 'row', alignItems: 'center', gap: 6 },
  cardTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  fieldRow: { flexDirection: 'row', gap: 10 },
  field: { flex: 1, flexDirection: 'row', alignItems: 'center', gap: 8, backgroundColor: ui.sage, borderRadius: 999, paddingVertical: 11, paddingHorizontal: 14 },
  fieldWide: { flex: 1.55 },
  fieldOpen: { borderWidth: 1, borderColor: TONES.sage.ink },
  fieldValue: { flex: 1, fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  inlinePicker: { gap: 4 },
  summary: { flexDirection: 'row', alignItems: 'center', gap: 8, backgroundColor: ui.lavender, borderRadius: 16, paddingVertical: 10, paddingHorizontal: 14 },
  summaryText: { flex: 1, fontFamily: font.medium, fontSize: 13, color: ui.ink },
  centerText: { textAlign: 'center' },
});
