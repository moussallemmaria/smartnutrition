import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Switch, Text, View } from 'react-native';
import { getCurrentMealPlan } from '../../api/mealPlan';
import { getWaterReminders, saveWaterReminders } from '../../api/waterReminders';
import { ChoiceChips } from '../../components/form';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  cancelScheduledWaterReminders,
  getWaterReminderPermissionStatus,
  openSystemNotificationSettings,
  requestWaterReminderPermission,
  syncWaterReminderSchedule,
} from '../../lib/waterReminderScheduler';
import { isoDate } from '../../lib/mealPlanUi';
import {
  DEFAULT_END,
  DEFAULT_INTERVAL_MINUTES,
  DEFAULT_START,
  SUGGESTED_INTERVALS,
  canClaimRemindersActive,
  describeSchedule,
  normalizePreferences,
  permissionStatusLabel,
  validatePreferences,
} from '../../lib/waterReminders';
import {
  loadLocalWaterReminders,
  mergeWaterReminderPreferences,
  saveLocalWaterReminders,
} from '../../lib/waterReminderStore';
import { loadSession } from '../../session';
import { calmColors as colors, calmRadius as radius } from '../../theme';
import { calmSheet } from '../../components/calm';

export default function WaterRemindersScreen() {
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [notice, setNotice] = useState(null);
  const [permissionStatus, setPermissionStatus] = useState('undetermined');
  const [prefs, setPrefs] = useState(
    normalizePreferences({
      enabled: false,
      startTime: DEFAULT_START,
      endTime: DEFAULT_END,
      intervalMinutes: DEFAULT_INTERVAL_MINUTES,
    }),
  );
  const [userId, setUserId] = useState(null);
  const [skipTodayComplete, setSkipTodayComplete] = useState(false);

  const refresh = useCallback(async () => {
    setLoading(true);
    setNotice(null);
    const session = await loadSession();
    if (!session?.accessToken) {
      router.replace('/sign-in');
      return;
    }
    const uid = session.user?.id || session.user?.userId || null;
    setUserId(uid);

    const permission = await getWaterReminderPermissionStatus();
    setPermissionStatus(permission);

    const local = await loadLocalWaterReminders(uid);
    const remote = await getWaterReminders(session.accessToken);
    let next = local || normalizePreferences({ enabled: false });
    if (remote.ok && remote.preference) {
      next = mergeWaterReminderPreferences(remote.preference, local);
    } else if (remote.networkError) {
      setNotice({ kind: 'warning', title: 'Using saved on-device preferences — server unreachable.' });
    }

    setPrefs(next);

    const plan = await getCurrentMealPlan(session.accessToken);
    let skipToday = false;
    if (plan.ok && plan.plan) {
      const todayIso = isoDate();
      const day = plan.plan.days?.find((item) => item.date === todayIso) || null;
      skipToday = Boolean(day?.water && day.water.remainingMl === 0 && day.water.targetMl > 0);
    }
    setSkipTodayComplete(skipToday);

    if (next.enabled && permission === 'granted') {
      await syncWaterReminderSchedule(next, { skipTodayBecauseComplete: skipToday, daysAhead: 2 });
    }

    setLoading(false);
  }, []);

  useFocusEffect(
    useCallback(() => {
      refresh();
    }, [refresh]),
  );

  const onToggle = async (enabled) => {
    setNotice(null);
    if (enabled) {
      setNotice({
        kind: 'warning',
        title: 'SmartNutrition uses notifications only for water reminders in your chosen window. You can turn them off anytime.',
      });
      const status = await requestWaterReminderPermission();
      setPermissionStatus(status);
      if (status !== 'granted') {
        setPrefs((current) => ({ ...current, enabled: false }));
        setNotice({
          kind: 'warning',
          title: permissionStatusLabel(status),
        });
        return;
      }
    }
    setPrefs((current) => ({ ...current, enabled }));
  };

  const onSave = async () => {
    const validated = validatePreferences(prefs);
    if (!validated.ok) {
      setNotice({ kind: 'danger', title: validated.message });
      return;
    }

    setSaving(true);
    setNotice(null);
    const session = await loadSession();
    if (!session?.accessToken) {
      router.replace('/sign-in');
      return;
    }

    let permission = permissionStatus;
    if (validated.value.enabled) {
      permission = await requestWaterReminderPermission();
      setPermissionStatus(permission);
      if (permission !== 'granted') {
        setSaving(false);
        setNotice({ kind: 'warning', title: permissionStatusLabel(permission) });
        await cancelScheduledWaterReminders();
        return;
      }
    }

    const remote = await saveWaterReminders(session.accessToken, validated.value);
    const toStore = remote.ok && remote.preference
      ? mergeWaterReminderPreferences(remote.preference, validated.value)
      : validated.value;
    await saveLocalWaterReminders(userId || session.user?.id, toStore);
    setPrefs(toStore);

    const sync = await syncWaterReminderSchedule(toStore, {
      skipTodayBecauseComplete: skipTodayComplete,
      daysAhead: 2,
    });

    setSaving(false);
    if (!remote.ok && !remote.networkError) {
      setNotice({ kind: 'danger', title: remote.message });
      return;
    }

    if (toStore.enabled && !canClaimRemindersActive(toStore, sync.permissionStatus)) {
      setNotice({ kind: 'warning', title: permissionStatusLabel(sync.permissionStatus) });
      return;
    }

    setNotice({
      kind: 'success',
      title: toStore.enabled
        ? `${describeSchedule(toStore)} Scheduled ${sync.scheduled} upcoming reminder(s).`
        : 'Water reminders are off. Scheduled notifications were cleared.',
    });
  };

  if (loading) {
    return (
      <ScreenShell variant="modern" title="Water reminders" onBack={() => router.back()}>
        <ActivityIndicator color={colors.text} />
      </ScreenShell>
    );
  }

  return (
    <ScreenShell variant="modern" title="Water reminders" onBack={() => router.back()}>
      <Text style={styles.lead}>
        Get gentle prompts to drink water during the hours you choose. Reminders never mark a glass as
        completed.
      </Text>

      <View style={styles.card}>
        <View style={styles.row}>
          <View style={{ flex: 1 }}>
            <Text style={styles.cardTitle}>Enable water reminders</Text>
            <Text style={styles.muted}>{describeSchedule(prefs)}</Text>
          </View>
          <Switch
            value={prefs.enabled}
            onValueChange={onToggle}
            trackColor={{ false: '#E5E0D8', true: colors.green }}
            accessibilityLabel="Enable water reminders"
          />
        </View>
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Reminder window</Text>
        <Field
          label="Start time (HH:mm)"
          value={prefs.startTime}
          onChangeText={(startTime) => setPrefs((current) => ({ ...current, startTime }))}
          autoCapitalize="none"
          placeholder={DEFAULT_START}
        />
        <Field
          label="End time (HH:mm)"
          value={prefs.endTime}
          onChangeText={(endTime) => setPrefs((current) => ({ ...current, endTime }))}
          autoCapitalize="none"
          placeholder={DEFAULT_END}
        />
        <Text style={styles.label}>Interval</Text>
        <ChoiceChips
          options={SUGGESTED_INTERVALS.map((minutes) => ({
            value: String(minutes),
            label: `${minutes} min`,
          }))}
          value={String(prefs.intervalMinutes)}
          onChange={(value) =>
            setPrefs((current) => ({ ...current, intervalMinutes: Number(value) }))
          }
        />
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Notification permission</Text>
        <Text style={styles.muted}>{permissionStatusLabel(permissionStatus)}</Text>
        {permissionStatus === 'denied' ? (
          <GhostButton title="Open system settings" onPress={openSystemNotificationSettings} />
        ) : null}
        {skipTodayComplete ? (
          <Text style={[styles.muted, { marginTop: 8 }]}>
            Today’s water target is already met — remaining today reminders are skipped until tomorrow.
          </Text>
        ) : null}
      </View>

      {notice ? <MessageBox {...notice} /> : null}

      <PrimaryButton
        title={saving ? 'Saving…' : 'Save reminder preferences'}
        onPress={onSave}
        loading={saving}
        disabled={saving}
        showArrow={false}
      />
      <Pressable onPress={() => router.back()} accessibilityRole="button">
        <Text style={styles.backLink}>Back to profile</Text>
      </Pressable>
    </ScreenShell>
  );
}

const styles = calmSheet({
  lead: {
    fontFamily: 'Poppins_400Regular',
    fontSize: 14,
    color: colors.muted,
    marginBottom: 16,
    lineHeight: 22,
  },
  card: {
    backgroundColor: colors.white,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 16,
    marginBottom: 14,
  },
  cardTitle: {
    fontFamily: 'Poppins_600SemiBold',
    fontSize: 16,
    color: colors.text,
    marginBottom: 6,
  },
  muted: {
    fontFamily: 'Poppins_400Regular',
    fontSize: 13,
    color: colors.muted,
    lineHeight: 20,
  },
  row: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
  },
  label: {
    fontFamily: 'Poppins_500Medium',
    fontSize: 13,
    color: colors.text,
    marginBottom: 8,
    marginTop: 4,
  },
  backLink: {
    fontFamily: 'Poppins_500Medium',
    fontSize: 14,
    color: colors.muted,
    textAlign: 'center',
    marginTop: 16,
    marginBottom: 24,
  },
});
