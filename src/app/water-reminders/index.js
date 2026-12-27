import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Switch, Text, useWindowDimensions, View } from 'react-native';
import { getCurrentMealPlan } from '../../api/mealPlan';
import { getWaterReminders, saveWaterReminders } from '../../api/waterReminders';
import { PillButton, PillToggle, Ring, TONES } from '../../components/modern';
import { ScreenShell } from '../../components/ScreenShell';
import { MessageBox } from '../../components/ui';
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
  canClaimRemindersActive,
  describeSchedule,
  normalizePreferences,
  permissionStatusLabel,
  validatePreferences,
} from '../../lib/waterReminders';
import {
  TIME_STEP_MINUTES,
  endBounds,
  intervalOptions,
  nextReminderLine,
  reminderDots,
  shiftTime,
  startBounds,
} from '../../lib/waterReminderUi';
import {
  loadLocalWaterReminders,
  mergeWaterReminderPreferences,
  saveLocalWaterReminders,
} from '../../lib/waterReminderStore';
import { loadSession } from '../../session';
import { font, ui } from '../../theme';

// More reminders than this would not fit as dots; a thin day bar is shown instead.
const MAX_DOTS = 16;

export default function WaterRemindersScreen() {
  const { height, fontScale } = useWindowDimensions();
  // NFR-010. With larger phone text the page no longer fits one screen, so it must scroll.
  const fitsOneScreen = fontScale <= 1;
  const compact = height < 720;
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
  const [todayWater, setTodayWater] = useState(null);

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
    let water = null;
    if (plan.ok && plan.plan) {
      const todayIso = isoDate();
      const day = plan.plan.days?.find((item) => item.date === todayIso) || null;
      skipToday = Boolean(day?.water && day.water.remainingMl === 0 && day.water.targetMl > 0);
      if (day?.water && day.water.totalCount > 0) {
        water = { done: day.water.completedCount ?? 0, total: day.water.totalCount };
      }
    }
    setSkipTodayComplete(skipToday);
    setTodayWater(water);

    if (next.enabled && permission === 'granted') {
      // NFR-001: some phones cannot set reminders (Expo Go on Android). The page must still open and say so.
      const sync = await syncWaterReminderSchedule(next, { skipTodayBecauseComplete: skipToday, daysAhead: 2 }).catch(() => null);
      if (!sync) {
        setNotice({ kind: 'warning', title: 'This phone could not set the reminders. Try saving again.' });
      }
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

    // NFR-008: a phone notification failure must not leave the page stuck on "saving".
    const sync = await syncWaterReminderSchedule(toStore, {
      skipTodayBecauseComplete: skipTodayComplete,
      daysAhead: 2,
    }).catch(() => ({ scheduled: 0, permissionStatus: permission }));

    setSaving(false);
    if (!remote.ok && !remote.networkError) {
      setNotice({ kind: 'danger', title: remote.message });
      return;
    }

    if (toStore.enabled && !canClaimRemindersActive(toStore, sync.permissionStatus)) {
      setNotice({ kind: 'warning', title: permissionStatusLabel(sync.permissionStatus) });
      return;
    }

    // NFR-008: never report success when the account did not receive the change, or the phone set no reminder.
    if (!remote.ok) {
      setNotice({
        kind: 'warning',
        title: 'Saved on this phone only. The server could not be reached, so save again when you are online, or your earlier settings may come back.',
      });
      return;
    }
    if (toStore.enabled && sync.scheduled === 0) {
      setNotice({ kind: 'warning', title: 'Your settings are saved, but this phone could not set the reminders. Try saving again.' });
      return;
    }

    setNotice({
      kind: 'success',
      title: toStore.enabled
        ? `${describeSchedule(toStore)} Scheduled ${sync.scheduled} upcoming reminder(s).`
        : 'Water reminders are off. Scheduled notifications were cleared.',
    });
  };

  // The page fits one screen (no scrolling), like Home.
  if (loading) {
    return (
      <ScreenShell variant="modern" title="Water reminders" onBack={() => router.back()} disableContentScroll={fitsOneScreen}>
        <ActivityIndicator color={ui.ink} />
      </ScreenShell>
    );
  }

  const setTime = (key, time) => {
    setNotice(null);
    setPrefs((current) => ({ ...current, [key]: time }));
  };
  const dots = reminderDots(prefs);
  const pastCount = dots.filter((dot) => dot.past).length;
  const waterPercent = todayWater ? (todayWater.done / todayWater.total) * 100 : 0;
  const ringSize = compact ? 64 : 78;

  return (
    <ScreenShell variant="modern" title="Water reminders" onBack={() => router.back()} disableContentScroll={fitsOneScreen && !notice}>
      <View style={[styles.page, compact && styles.pageCompact]}>
        {/* Today: glasses drunk, the next reminder, and the switch. */}
        <View style={[styles.today, compact && styles.todayCompact]}>
          <View style={styles.todayTop}>
            <View style={{ width: ringSize, height: ringSize }}>
              <Ring percent={waterPercent} size={ringSize} stroke={compact ? 8 : 9} color={TONES.mist.ink} track={ui.card} />
              <View style={styles.ringIcon} pointerEvents="none">
                <Ionicons name="water-outline" size={compact ? 20 : 24} color={TONES.mist.ink} />
              </View>
            </View>
            <View style={styles.todayText}>
              {todayWater ? (
                <Text style={[styles.big, compact && styles.bigCompact]}>
                  {todayWater.done} <Text style={styles.bigUnit}>/ {todayWater.total} glasses</Text>
                </Text>
              ) : (
                <Text style={[styles.big, styles.bigNoPlan]}>Stay hydrated</Text>
              )}
              <Text style={styles.todayMeta} numberOfLines={2}>
                {nextReminderLine(prefs, new Date(), { skipToday: skipTodayComplete })}
              </Text>
            </View>
            <Switch
              value={prefs.enabled}
              onValueChange={onToggle}
              trackColor={{ false: ui.line, true: TONES.mist.ink }}
              thumbColor={ui.card}
              activeThumbColor={ui.card}
              accessibilityLabel="Water reminders on or off"
            />
          </View>

          {dots.length ? (
            <View style={!prefs.enabled && styles.faded}>
              {dots.length <= MAX_DOTS ? (
                <View style={styles.dots} accessibilityLabel={`${pastCount} of ${dots.length} reminder times have passed today`}>
                  {dots.map((dot) => (
                    <View key={dot.time} style={[styles.dot, dot.past && styles.dotPast]} />
                  ))}
                </View>
              ) : (
                <View style={styles.dayBar}>
                  <View style={[styles.dayBarFill, { width: `${(pastCount / dots.length) * 100}%` }]} />
                </View>
              )}
              <View style={styles.dotsLegend}>
                <Text style={styles.small}>{prefs.startTime}</Text>
                <Text style={styles.small}>{dots.length} reminders a day</Text>
                <Text style={styles.small}>{prefs.endTime}</Text>
              </View>
            </View>
          ) : null}
        </View>

        {/* Settings: the window and how often. */}
        <View style={styles.group}>
          <TimeRow
            icon="sunny-outline"
            tone="sand"
            title="Start"
            value={prefs.startTime}
            bounds={startBounds(prefs.endTime)}
            onChange={(time) => setTime('startTime', time)}
            compact={compact}
          />
          <View style={styles.divider} />
          <TimeRow
            icon="moon-outline"
            tone="lavender"
            title="End"
            value={prefs.endTime}
            bounds={endBounds(prefs.startTime)}
            onChange={(time) => setTime('endTime', time)}
            compact={compact}
          />
          <View style={styles.divider} />
          <View style={[styles.everyBlock, compact && styles.rowCompact]}>
            <View style={styles.rowStart}>
              <RowIcon icon="repeat-outline" tone="sage" />
              <Text style={styles.rowTitle}>Remind me every</Text>
            </View>
            <PillToggle
              options={intervalOptions(prefs.intervalMinutes)}
              value={String(prefs.intervalMinutes)}
              onChange={(value) => {
                setNotice(null);
                setPrefs((current) => ({ ...current, intervalMinutes: Number(value) }));
              }}
              green
            />
          </View>
        </View>

        <View style={styles.status}>
          <Text style={styles.footnote}>
            {permissionStatusLabel(permissionStatus).replace(/\.$/, '')} · reminders never mark a glass as done
          </Text>
          {permissionStatus === 'denied' ? (
            <Pressable accessibilityRole="button" onPress={openSystemNotificationSettings} hitSlop={8}>
              <Text style={styles.link}>Open settings</Text>
            </Pressable>
          ) : null}
        </View>

        {notice ? <MessageBox {...notice} /> : null}

        <View style={styles.spacer} />
        <PillButton title="Save reminders" onPress={onSave} loading={saving} disabled={saving} />
      </View>
    </ScreenShell>
  );
}

function RowIcon({ icon, tone }) {
  return (
    <View style={[styles.rowIcon, { backgroundColor: TONES[tone].bg }]}>
      <Ionicons name={icon} size={18} color={TONES[tone].ink} />
    </View>
  );
}

// A time with − and + buttons that move it by 30 minutes.
function TimeRow({ icon, tone, title, value, bounds, onChange, compact }) {
  const earlier = shiftTime(value, -TIME_STEP_MINUTES, bounds);
  const later = shiftTime(value, TIME_STEP_MINUTES, bounds);
  return (
    <View style={[styles.row, compact && styles.rowCompact]}>
      <RowIcon icon={icon} tone={tone} />
      <Text style={styles.rowTitle}>{title}</Text>
      <StepButton icon="remove" label={`${title} 30 minutes earlier`} disabled={earlier === value} onPress={() => onChange(earlier)} />
      <Text style={styles.time} accessibilityLabel={`${title} time ${value}`}>
        {value}
      </Text>
      <StepButton icon="add" label={`${title} 30 minutes later`} disabled={later === value} onPress={() => onChange(later)} />
    </View>
  );
}

function StepButton({ icon, label, disabled, onPress }) {
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={label}
      accessibilityState={{ disabled }}
      disabled={disabled}
      onPress={onPress}
      hitSlop={8}
      style={({ pressed }) => [styles.stepButton, disabled && styles.stepDisabled, pressed && { opacity: 0.6 }]}
    >
      <Ionicons name={icon} size={18} color={ui.ink} />
    </Pressable>
  );
}

const styles = StyleSheet.create({
  page: { flex: 1, gap: 12, paddingBottom: 8 },
  pageCompact: { gap: 8 },
  today: { backgroundColor: ui.mist, borderRadius: 26, padding: 16, gap: 12 },
  todayCompact: { padding: 12, gap: 8 },
  todayTop: { flexDirection: 'row', alignItems: 'center', gap: 14 },
  ringIcon: { ...StyleSheet.absoluteFillObject, alignItems: 'center', justifyContent: 'center' },
  todayText: { flex: 1, gap: 2 },
  big: { fontFamily: font.bold, fontSize: 26, color: ui.ink },
  bigCompact: { fontSize: 22 },
  bigNoPlan: { fontSize: 18 },
  bigUnit: { fontFamily: font.regular, fontSize: 14, color: ui.inkSoft },
  todayMeta: { fontFamily: font.regular, fontSize: 13, color: ui.inkSoft },
  faded: { opacity: 0.45 },
  dots: { flexDirection: 'row', justifyContent: 'space-between', paddingHorizontal: 4 },
  dot: { width: 12, height: 12, borderRadius: 6, backgroundColor: ui.card },
  dotPast: { backgroundColor: TONES.mist.ink },
  dayBar: { height: 8, borderRadius: 4, backgroundColor: ui.card, overflow: 'hidden' },
  dayBarFill: { height: 8, backgroundColor: TONES.mist.ink },
  dotsLegend: { flexDirection: 'row', justifyContent: 'space-between', marginTop: 8 },
  small: { fontFamily: font.regular, fontSize: 11, color: ui.inkSoft },
  group: { backgroundColor: ui.card, borderRadius: 22, borderWidth: 1, borderColor: ui.line, paddingHorizontal: 14 },
  row: { flexDirection: 'row', alignItems: 'center', gap: 10, paddingVertical: 12 },
  rowCompact: { paddingVertical: 8 },
  rowStart: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  everyBlock: { gap: 10, paddingVertical: 12 },
  rowIcon: { width: 34, height: 34, borderRadius: 17, alignItems: 'center', justifyContent: 'center' },
  rowTitle: { flex: 1, fontFamily: font.semibold, fontSize: 15, color: ui.ink },
  time: { fontFamily: font.bold, fontSize: 18, color: ui.ink, minWidth: 58, textAlign: 'center' },
  stepButton: {
    width: 32,
    height: 32,
    borderRadius: 16,
    borderWidth: 1,
    borderColor: ui.line,
    alignItems: 'center',
    justifyContent: 'center',
  },
  stepDisabled: { opacity: 0.35 },
  divider: { height: 1, backgroundColor: ui.line },
  status: { alignItems: 'center', gap: 4 },
  footnote: { fontFamily: font.regular, fontSize: 12, color: ui.muted, textAlign: 'center' },
  link: { fontFamily: font.semibold, fontSize: 13, color: ui.sageInk },
  spacer: { flex: 1, minHeight: 4 },
});
