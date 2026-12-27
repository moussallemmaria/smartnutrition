import Ionicons from '@expo/vector-icons/Ionicons';
import DateTimePicker from '@react-native-community/datetimepicker';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, Image, Modal, Platform, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import {
  createWorkout,
  deleteWorkout,
  getWorkoutHistory,
  updateWorkout,
} from '../../api/workouts';
import { PillButton, TONES } from '../../components/modern';
import { ScreenShell } from '../../components/ScreenShell';
import { MessageBox } from '../../components/ui';
import {
  WORKOUT_TYPES,
  canSubmitWorkout,
  clampWorkoutIsoDate,
  isoDateLocal,
  parseIsoDateLocal,
  validateWorkoutForm,
  workoutDateBounds,
} from '../../lib/workoutTracking';
import { addDays, friendlyDate, weekDots } from '../../lib/workoutUi';
import { loadSession } from '../../session';
import { font, ui } from '../../theme';

// A photo, icon and soft color for each workout type.
const TYPE_LOOK = {
  Cardio: { icon: 'heart-outline', tone: 'blush', photo: require('../../../assets/images/workouts/cardio.jpg') },
  Legs: { icon: 'walk-outline', tone: 'sand', photo: require('../../../assets/images/workouts/legs.jpg') },
  UpperBody: { icon: 'barbell-outline', tone: 'lavender', photo: require('../../../assets/images/workouts/upper-body.jpg') },
  FullBody: { icon: 'body-outline', tone: 'mist', photo: require('../../../assets/images/workouts/full-body.jpg') },
};
const lookFor = (type) => TYPE_LOOK[type] ?? TYPE_LOOK.FullBody;

export default function WorkoutTrackingScreen() {
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [notice, setNotice] = useState(null);
  const [sheetNotice, setSheetNotice] = useState(null);
  const [token, setToken] = useState(null);
  const [history, setHistory] = useState({ workouts: [], today: isoDateLocal(), timeZoneId: 'UTC' });
  const [sheetOpen, setSheetOpen] = useState(false);
  const [workoutDate, setWorkoutDate] = useState(isoDateLocal());
  const [workoutType, setWorkoutType] = useState('Cardio');
  const [editingId, setEditingId] = useState(null);
  const [showDatePicker, setShowDatePicker] = useState(false);

  const todayIso = history.today || isoDateLocal();

  const refresh = useCallback(async () => {
    setLoading(true);
    setNotice(null);
    const session = await loadSession();
    if (!session?.accessToken) {
      router.replace('/sign-in');
      return;
    }
    setToken(session.accessToken);
    const remote = await getWorkoutHistory(session.accessToken, { days: 30 });
    if (remote.unauthorized) {
      router.replace('/sign-in?expired=1');
      return;
    }
    if (!remote.ok) {
      setNotice(remote);
      setLoading(false);
      return;
    }
    setHistory(remote.history);
    setLoading(false);
  }, []);

  useFocusEffect(
    useCallback(() => {
      refresh();
    }, [refresh]),
  );

  const openAdd = () => {
    setEditingId(null);
    setWorkoutDate(todayIso);
    setWorkoutType('Cardio');
    setSheetNotice(null);
    setShowDatePicker(false);
    setSheetOpen(true);
  };

  const onEdit = (item) => {
    setEditingId(item.activityId);
    setWorkoutDate(item.workoutDate);
    setWorkoutType(item.workoutType);
    setSheetNotice(null);
    setShowDatePicker(false);
    setSheetOpen(true);
  };

  const closeSheet = () => {
    if (saving) return;
    setSheetOpen(false);
    setEditingId(null);
  };

  const onDateChange = (_event, date) => {
    if (Platform.OS === 'android') {
      setShowDatePicker(false);
    }
    if (!date) return;
    setWorkoutDate(clampWorkoutIsoDate(date, todayIso));
  };

  // The date moves one day at a time, from today back to the oldest day the API accepts.
  const bounds = workoutDateBounds(todayIso);
  const selectedDate = parseIsoDateLocal(workoutDate) || parseIsoDateLocal(todayIso) || new Date();
  const oldestIso = isoDateLocal(bounds.minimumDate);
  const canGoBack = workoutDate > oldestIso;
  const canGoForward = workoutDate < todayIso;

  // Saving shows no success message: the list updates and the sheet closes.
  const onSave = async () => {
    setSheetNotice(null);
    const validated = validateWorkoutForm({ workoutDate, workoutType, today: todayIso });
    if (!validated.ok) {
      setSheetNotice({ kind: 'warning', title: validated.title });
      return;
    }
    if (!canSubmitWorkout({ saving, workoutDate, workoutType, today: todayIso })) return;

    setSaving(true);
    try {
      const payload = { workoutDate, workoutType };
      const result = editingId
        ? await updateWorkout(token, editingId, payload)
        : await createWorkout(token, payload);
      if (result.unauthorized) {
        router.replace('/sign-in?expired=1');
        return;
      }
      if (!result.ok) {
        setSheetNotice(result);
        // The workout may have been stored even though no answer arrived: show the current list.
        if (result.connection) {
          const latest = await getWorkoutHistory(token, { days: 30 });
          if (latest.ok) setHistory(latest.history);
        }
        return;
      }
      setSheetOpen(false);
      setEditingId(null);
      const remote = await getWorkoutHistory(token, { days: 30 });
      if (remote.ok) setHistory(remote.history);
    } finally {
      setSaving(false);
    }
  };

  const onDelete = async (item) => {
    setNotice(null);
    setSaving(true);
    try {
      const result = await deleteWorkout(token, item.activityId);
      if (result.unauthorized) {
        router.replace('/sign-in?expired=1');
        return;
      }
      if (!result.ok) {
        setNotice(result);
        return;
      }
      const remote = await getWorkoutHistory(token, { days: 30 });
      if (remote.ok) setHistory(remote.history);
    } finally {
      setSaving(false);
    }
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/profile'));

  // The page fits one screen; only the list scrolls inside it.
  if (loading) {
    return (
      <ScreenShell variant="modern" title="Workouts" onBack={back} disableContentScroll>
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} />
          <Text style={styles.muted}>Loading workouts…</Text>
        </View>
      </ScreenShell>
    );
  }

  const week = weekDots(todayIso, history.workouts);
  const total = history.workouts.length;

  return (
    <ScreenShell variant="modern" title="Workouts" onBack={back} disableContentScroll>
      <View style={styles.page}>
        <View style={styles.hero}>
          <View style={styles.heroText}>
            <Text style={styles.kicker}>This week</Text>
            <Text style={styles.big}>
              {week.count} <Text style={styles.unit}>workout{week.count === 1 ? '' : 's'}</Text>
            </Text>
            <View style={styles.weekRow} accessibilityLabel={`${week.days.filter((d) => d.done).length} of 7 days with a workout this week`}>
              {week.days.map((day) => (
                <View key={day.date} style={styles.weekDay}>
                  <View style={[styles.weekDot, day.done && styles.weekDotDone, day.future && styles.weekDotFuture]} />
                  <Text style={[styles.tiny, day.isToday && styles.tinyToday]}>{day.letter}</Text>
                </View>
              ))}
            </View>
          </View>
          <Image source={TYPE_LOOK.UpperBody.photo} style={styles.heroPhoto} accessibilityIgnoresInvertColors />
        </View>

        <View style={styles.sectionRow}>
          <Text style={styles.section}>Last 30 days</Text>
          <Text style={styles.muted}>{total} workout{total === 1 ? '' : 's'}</Text>
        </View>

        {notice ? <MessageBox {...notice} /> : null}

        <ScrollView style={styles.listScroll} contentContainerStyle={styles.listContent} showsVerticalScrollIndicator={false}>
          {total === 0 ? (
            <View style={styles.empty}>
              <Ionicons name="barbell-outline" size={26} color={ui.muted} />
              <Text style={styles.muted}>No workouts yet. Add your first one below.</Text>
            </View>
          ) : (
            <View style={styles.group}>
              {history.workouts.map((item, index) => {
                const look = lookFor(item.workoutType);
                return (
                  <View key={item.activityId}>
                    {index ? <View style={styles.divider} /> : null}
                    <View style={styles.row}>
                      <View style={[styles.rowIcon, { backgroundColor: TONES[look.tone].bg }]}>
                        <Ionicons name={look.icon} size={20} color={TONES[look.tone].ink} />
                      </View>
                      <View style={styles.rowText}>
                        <Text style={styles.rowTitle}>{item.workoutTypeLabel}</Text>
                        <Text style={styles.muted}>{friendlyDate(item.workoutDate, todayIso)}</Text>
                      </View>
                      <IconButton icon="create-outline" label={`Edit ${item.workoutTypeLabel} on ${item.workoutDate}`} disabled={saving} onPress={() => onEdit(item)} />
                      <IconButton icon="trash-outline" label={`Delete ${item.workoutTypeLabel} on ${item.workoutDate}`} disabled={saving} onPress={() => onDelete(item)} />
                    </View>
                  </View>
                );
              })}
            </View>
          )}
        </ScrollView>

        <PillButton title="+ Add a workout" onPress={openAdd} disabled={saving} />
      </View>

      <Modal visible={sheetOpen} transparent statusBarTranslucent animationType="slide" onRequestClose={closeSheet}>
        <View style={styles.sheetWrap}>
          <Pressable style={styles.sheetBackdrop} onPress={closeSheet} accessibilityRole="button" accessibilityLabel="Close" />
          <View style={styles.sheet} accessibilityViewIsModal onAccessibilityEscape={closeSheet}>
            <View style={styles.sheetHandle} />
            <Text style={styles.sheetTitle}>{editingId ? 'Edit workout' : 'Add a workout'}</Text>

            <View style={styles.dateRow}>
              <IconButton icon="chevron-back" label="One day earlier" disabled={!canGoBack || saving} onPress={() => setWorkoutDate(addDays(workoutDate, -1))} round />
              {/* On a phone, tapping the date opens the system date picker. */}
              <Pressable
                accessibilityRole="button"
                accessibilityLabel="Choose workout date"
                disabled={saving}
                onPress={() => setShowDatePicker((open) => (Platform.OS === 'ios' ? !open : true))}
                style={styles.dateText}
              >
                <Text style={styles.dateMain}>{friendlyDate(workoutDate, todayIso)}</Text>
                <Text style={styles.muted}>{workoutDate}</Text>
              </Pressable>
              <IconButton icon="chevron-forward" label="One day later" disabled={!canGoForward || saving} onPress={() => setWorkoutDate(addDays(workoutDate, 1))} round />
            </View>
            {Platform.OS === 'ios' && showDatePicker ? (
              <DateTimePicker
                value={selectedDate}
                mode="date"
                display="spinner"
                themeVariant="light"
                maximumDate={bounds.maximumDate}
                minimumDate={bounds.minimumDate}
                onChange={onDateChange}
              />
            ) : null}
            {Platform.OS === 'android' && showDatePicker ? (
              <DateTimePicker
                value={selectedDate}
                mode="date"
                display="default"
                maximumDate={bounds.maximumDate}
                minimumDate={bounds.minimumDate}
                onChange={onDateChange}
              />
            ) : null}

            <View style={styles.grid}>
              {WORKOUT_TYPES.map((type) => {
                const look = lookFor(type.value);
                const on = type.value === workoutType;
                return (
                  <Pressable
                    key={type.value}
                    accessibilityRole="radio"
                    accessibilityState={{ checked: on, disabled: saving }}
                    accessibilityLabel={type.label}
                    disabled={saving}
                    onPress={() => setWorkoutType(type.value)}
                    style={[styles.typeTile, { backgroundColor: TONES[look.tone].bg }, on && styles.typeTileOn]}
                  >
                    {/* Color and icon lead; the photo is a small accent in the corner. */}
                    <Ionicons name={look.icon} size={22} color={TONES[look.tone].ink} />
                    <Text style={styles.typeText}>{type.label}</Text>
                    <Image source={look.photo} style={styles.typePhoto} accessibilityIgnoresInvertColors />
                    {on ? (
                      <View style={styles.tick}>
                        <Ionicons name="checkmark" size={13} color={ui.card} />
                      </View>
                    ) : null}
                  </Pressable>
                );
              })}
            </View>

            {sheetNotice ? <MessageBox {...sheetNotice} /> : null}
            <PillButton title={editingId ? 'Update workout' : 'Save workout'} onPress={onSave} loading={saving} disabled={saving} />
          </View>
        </View>
      </Modal>
    </ScreenShell>
  );
}

function IconButton({ icon, label, onPress, disabled, round = false }) {
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={label}
      accessibilityState={{ disabled }}
      disabled={disabled}
      onPress={onPress}
      hitSlop={8}
      style={({ pressed }) => [styles.iconButton, round && styles.iconRound, disabled && styles.disabled, pressed && { opacity: 0.6 }]}
    >
      <Ionicons name={icon} size={19} color={round ? ui.ink : ui.muted} />
    </Pressable>
  );
}

const styles = StyleSheet.create({
  center: { paddingVertical: 80, alignItems: 'center', gap: 12 },
  muted: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  page: { flex: 1, gap: 12, paddingBottom: 8 },
  hero: { flexDirection: 'row', alignItems: 'center', backgroundColor: ui.lavender, borderRadius: 26, padding: 18, gap: 12 },
  heroText: { flex: 1, gap: 4 },
  kicker: { fontFamily: font.medium, fontSize: 13, color: ui.inkSoft },
  big: { fontFamily: font.bold, fontSize: 28, color: ui.ink, letterSpacing: -0.5 },
  unit: { fontFamily: font.regular, fontSize: 15, color: ui.inkSoft, letterSpacing: 0 },
  weekRow: { flexDirection: 'row', gap: 8, marginTop: 6 },
  weekDay: { alignItems: 'center', gap: 3 },
  weekDot: { width: 16, height: 16, borderRadius: 8, backgroundColor: ui.card },
  weekDotDone: { backgroundColor: TONES.lavender.ink },
  weekDotFuture: { opacity: 0.55 },
  tiny: { fontFamily: font.regular, fontSize: 11, color: ui.muted },
  tinyToday: { fontFamily: font.bold, color: ui.ink },
  heroPhoto: { width: 92, height: 92, borderRadius: 46 },
  sectionRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between' },
  section: { fontFamily: font.bold, fontSize: 17, color: ui.ink },
  listScroll: { flex: 1 },
  listContent: { paddingBottom: 4 },
  empty: { alignItems: 'center', gap: 8, paddingVertical: 28 },
  group: { backgroundColor: ui.card, borderRadius: 22, borderWidth: 1, borderColor: ui.line, paddingHorizontal: 14 },
  row: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 10 },
  rowIcon: { width: 42, height: 42, borderRadius: 21, alignItems: 'center', justifyContent: 'center' },
  rowText: { flex: 1, gap: 1 },
  rowTitle: { fontFamily: font.semibold, fontSize: 15, color: ui.ink },
  divider: { height: 1, backgroundColor: ui.line },
  iconButton: { width: 34, height: 34, alignItems: 'center', justifyContent: 'center' },
  iconRound: { borderRadius: 17, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  disabled: { opacity: 0.35 },
  sheetWrap: { flex: 1, justifyContent: 'flex-end' },
  sheetBackdrop: { position: 'absolute', top: 0, right: 0, bottom: 0, left: 0, backgroundColor: 'rgba(27,31,29,0.3)' },
  sheet: {
    gap: 14,
    backgroundColor: ui.page,
    borderTopLeftRadius: 24,
    borderTopRightRadius: 24,
    paddingHorizontal: 16,
    paddingTop: 8,
    paddingBottom: 28,
  },
  sheetHandle: { alignSelf: 'center', width: 36, height: 4, borderRadius: 2, backgroundColor: ui.lineStrong, marginBottom: 4 },
  sheetTitle: { fontFamily: font.bold, fontSize: 20, color: ui.ink },
  dateRow: { flexDirection: 'row', alignItems: 'center', gap: 12, backgroundColor: ui.card, borderRadius: 18, borderWidth: 1, borderColor: ui.line, padding: 10 },
  dateText: { flex: 1, alignItems: 'center' },
  dateMain: { fontFamily: font.semibold, fontSize: 16, color: ui.ink },
  grid: { flexDirection: 'row', flexWrap: 'wrap', gap: 10 },
  typeTile: {
    width: '48%',
    flexGrow: 1,
    minHeight: 96,
    borderRadius: 20,
    padding: 14,
    gap: 8,
    borderWidth: 2,
    borderColor: 'transparent',
  },
  typeTileOn: { borderColor: ui.ink },
  typeText: { fontFamily: font.semibold, fontSize: 15, color: ui.ink },
  typePhoto: { position: 'absolute', right: 12, bottom: 12, width: 40, height: 40, borderRadius: 20, borderWidth: 2, borderColor: ui.card },
  tick: { position: 'absolute', top: 10, right: 10, width: 22, height: 22, borderRadius: 11, backgroundColor: ui.ink, alignItems: 'center', justifyContent: 'center' },
});
