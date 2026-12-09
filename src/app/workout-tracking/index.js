import DateTimePicker from '@react-native-community/datetimepicker';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useMemo, useState } from 'react';
import { ActivityIndicator, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import {
  createWorkout,
  deleteWorkout,
  getWorkoutHistory,
  updateWorkout,
} from '../../api/workouts';
import { ChoiceChips } from '../../components/form';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  WORKOUT_DISCLAIMER,
  WORKOUT_TYPES,
  canSubmitWorkout,
  clampWorkoutIsoDate,
  formatWorkoutDateLabel,
  isoDateLocal,
  parseIsoDateLocal,
  validateWorkoutForm,
  workoutDateBounds,
} from '../../lib/workoutTracking';
import { loadSession } from '../../session';
import { calmColors as colors, calmRadius as radius } from '../../theme';
import { calmSheet } from '../../components/calm';

export default function WorkoutTrackingScreen() {
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [notice, setNotice] = useState(null);
  const [token, setToken] = useState(null);
  const [history, setHistory] = useState({ workouts: [], today: isoDateLocal(), timeZoneId: 'UTC' });
  const [workoutDate, setWorkoutDate] = useState(isoDateLocal());
  const [workoutType, setWorkoutType] = useState('Cardio');
  const [editingId, setEditingId] = useState(null);
  const [showDatePicker, setShowDatePicker] = useState(false);

  const todayIso = history.today || isoDateLocal();
  const dateBounds = useMemo(() => workoutDateBounds(todayIso), [todayIso]);
  const selectedDate = useMemo(
    () => parseIsoDateLocal(workoutDate) || parseIsoDateLocal(todayIso) || new Date(),
    [workoutDate, todayIso],
  );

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
    if (!editingId) {
      setWorkoutDate(remote.history.today || isoDateLocal());
    }
    setLoading(false);
  }, [editingId]);

  useFocusEffect(
    useCallback(() => {
      refresh();
    }, [refresh]),
  );

  const resetForm = (today = history.today || isoDateLocal()) => {
    setEditingId(null);
    setWorkoutDate(today);
    setWorkoutType('Cardio');
    setShowDatePicker(false);
  };

  const onDateChange = (_event, date) => {
    if (Platform.OS === 'android') {
      setShowDatePicker(false);
    }
    if (!date) return;
    setWorkoutDate(clampWorkoutIsoDate(date, todayIso));
  };

  const onSave = async () => {
    setNotice(null);
    const today = history.today || isoDateLocal();
    const validated = validateWorkoutForm({ workoutDate, workoutType, today });
    if (!validated.ok) {
      setNotice({ kind: 'warning', title: validated.title });
      return;
    }
    if (!canSubmitWorkout({ saving, workoutDate, workoutType, today })) return;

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
        setNotice(result);
        return;
      }
      setNotice({
        kind: 'success',
        title: editingId
          ? `Updated ${result.workout.workoutTypeLabel} on ${result.workout.workoutDate}.`
          : `Saved ${result.workout.workoutTypeLabel} on ${result.workout.workoutDate}.`,
      });
      resetForm(today);
      const remote = await getWorkoutHistory(token, { days: 30 });
      if (remote.ok) setHistory(remote.history);
    } finally {
      setSaving(false);
    }
  };

  const onEdit = (item) => {
    setEditingId(item.activityId);
    setWorkoutDate(item.workoutDate);
    setWorkoutType(item.workoutType);
    setShowDatePicker(false);
    setNotice({ kind: 'info', title: `Editing ${item.workoutTypeLabel} on ${item.workoutDate}.` });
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
      if (editingId === item.activityId) resetForm();
      setNotice({ kind: 'success', title: `Removed ${item.workoutTypeLabel} on ${item.workoutDate}.` });
      const remote = await getWorkoutHistory(token, { days: 30 });
      if (remote.ok) setHistory(remote.history);
    } finally {
      setSaving(false);
    }
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/profile'));

  if (loading) {
    return (
      <ScreenShell variant="modern" title="Workout tracking" onBack={back}>
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
          <Text style={styles.muted}>Loading workout history…</Text>
        </View>
      </ScreenShell>
    );
  }

  return (
    <ScreenShell variant="modern" title="Workout tracking" onBack={back}>
      {notice ? <MessageBox {...notice} /> : null}

      <View style={styles.card}>
        <Text style={styles.cardTitle}>{editingId ? 'Edit workout' : 'Record a workout'}</Text>
        <Text style={styles.muted}>{WORKOUT_DISCLAIMER}</Text>

        <Text style={styles.label}>Workout date</Text>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Choose workout date"
          disabled={saving}
          onPress={() => setShowDatePicker((open) => (Platform.OS === 'ios' ? !open : true))}
          style={[styles.dateButton, saving ? styles.dateButtonDisabled : null]}
        >
          <Text style={styles.datePrimary}>{formatWorkoutDateLabel(workoutDate)}</Text>
          <Text style={styles.dateSecondary}>{workoutDate}</Text>
        </Pressable>
        {Platform.OS === 'ios' && showDatePicker ? (
          <View style={styles.pickerWrap}>
            <DateTimePicker
              value={selectedDate}
              mode="date"
              display="spinner"
              themeVariant="light"
              maximumDate={dateBounds.maximumDate}
              minimumDate={dateBounds.minimumDate}
              onChange={onDateChange}
            />
            <GhostButton title="Done" onPress={() => setShowDatePicker(false)} disabled={saving} />
          </View>
        ) : null}
        {Platform.OS === 'android' && showDatePicker ? (
          <DateTimePicker
            value={selectedDate}
            mode="date"
            display="default"
            maximumDate={dateBounds.maximumDate}
            minimumDate={dateBounds.minimumDate}
            onChange={onDateChange}
          />
        ) : null}

        <Text style={styles.label}>Workout type</Text>
        <ChoiceChips
          options={WORKOUT_TYPES}
          value={workoutType}
          onChange={setWorkoutType}
          tint={colors.lavender}
          disabled={saving}
        />
        <PrimaryButton
          title={saving ? 'Saving…' : editingId ? 'Update workout' : 'Save workout'}
          onPress={onSave}
          disabled={saving || !canSubmitWorkout({
            saving,
            workoutDate,
            workoutType,
            today: history.today || isoDateLocal(),
          })}
          showArrow={false}
        />
        {editingId ? (
          <GhostButton title="Cancel edit" onPress={() => resetForm()} disabled={saving} />
        ) : null}
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Activity history</Text>
        <Text style={styles.muted}>
          Last 30 days · {history.timeZoneId} · today {history.today}
        </Text>
        {history.workouts.length === 0 ? (
          <Text style={styles.muted}>No manual workouts recorded yet.</Text>
        ) : (
          history.workouts.map((item) => (
            <View key={item.activityId} style={styles.row}>
              <View style={styles.rowText}>
                <Text style={styles.budgetLine}>
                  {item.workoutDate}: {item.workoutTypeLabel}
                </Text>
                <Text style={styles.muted}>Source {item.source}</Text>
              </View>
              <View style={styles.rowActions}>
                <GhostButton title="Edit" onPress={() => onEdit(item)} disabled={saving} />
                <GhostButton title="Delete" onPress={() => onDelete(item)} disabled={saving} />
              </View>
            </View>
          ))
        )}
      </View>

      <PrimaryButton
        title="View progress analytics"
        onPress={() => router.push('/progress')}
        showArrow={false}
      />
      <GhostButton title="Activity tracking (steps)" onPress={() => router.push('/activity-tracking')} />
      <GhostButton title="Refresh" onPress={refresh} disabled={saving} />
    </ScreenShell>
  );
}

const styles = calmSheet({
  center: {
    paddingVertical: 80,
    alignItems: 'center',
    gap: 12,
  },
  card: {
    backgroundColor: colors.white,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 14,
    gap: 8,
  },
  cardTitle: {
    fontSize: 17,
    fontWeight: '800',
    color: colors.text,
  },
  muted: {
    fontSize: 14,
    lineHeight: 20,
    color: colors.muted,
  },
  label: {
    fontSize: 14,
    fontWeight: '700',
    color: colors.text,
  },
  dateButton: {
    borderWidth: 1,
    borderColor: colors.inputBorder,
    borderRadius: radius.input,
    backgroundColor: colors.lavender,
    paddingHorizontal: 14,
    paddingVertical: 12,
    gap: 2,
  },
  dateButtonDisabled: {
    opacity: 0.55,
  },
  datePrimary: {
    fontSize: 16,
    fontWeight: '700',
    color: colors.text,
  },
  dateSecondary: {
    fontSize: 13,
    color: colors.muted,
  },
  pickerWrap: {
    borderWidth: 1,
    borderColor: colors.border,
    borderRadius: radius.input,
    backgroundColor: colors.white,
    overflow: 'hidden',
    paddingBottom: 4,
  },
  budgetLine: {
    fontSize: 15,
    fontWeight: '700',
    color: colors.text,
  },
  row: {
    borderTopWidth: 1,
    borderTopColor: colors.border,
    paddingTop: 8,
    gap: 6,
  },
  rowText: {
    gap: 2,
  },
  rowActions: {
    flexDirection: 'row',
    flexWrap: 'wrap',
    gap: 8,
  },
});
