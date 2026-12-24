import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, StyleSheet, Switch, Text, View } from 'react-native';
import { getNotificationPreferences, saveNotificationPreferences } from '../../api/notificationPreferences';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox } from '../../components/ui';
import { Chip, IconBadge, PillButton, Tile, TileLabel } from '../../components/modern';
import { syncPlanNotificationsForSession } from '../../lib/planNotificationScheduler';
import { CATEGORY_OPTIONS, describePermission } from '../../lib/planNotifications';
// FR-046 permission helpers, reused unchanged (the same ones FR-066 uses).
import {
  getWaterReminderPermissionStatus,
  openSystemNotificationSettings,
  requestWaterReminderPermission,
} from '../../lib/waterReminderScheduler';
import { clearSession, loadSession } from '../../session';
import { colors, font, ui, uiRadius } from '../../theme';

// Display only: an icon and accent per existing option, and a tone per permission state.
const OPTION_STYLE = Object.freeze({
  mealReminders: { iconName: 'restaurant-outline', tone: 'sand' },
  drinkReminders: { iconName: 'water-outline', tone: 'mist' },
  newPlanNotices: { iconName: 'sparkles-outline', tone: 'lavender' },
  progressNotices: { iconName: 'stats-chart-outline', tone: 'sage' },
});
const PERMISSION_STYLE = Object.freeze({
  granted: { tone: 'sage', iconName: 'checkmark-circle-outline' },
  denied: { tone: 'blush', iconName: 'notifications-off-outline' },
});

// FR-079. Meal, drink, new-plan and progress notification settings for Regular Users. Water reminders (FR-046) and
// appointment reminders (FR-066) keep their own screens; the planning-period reminder (FR-052) is unchanged.
export default function NotificationSettingsScreen() {
  const [prefs, setPrefs] = useState(null);
  const [permission, setPermission] = useState('undetermined');
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [message, setMessage] = useState(null);
  const [forbidden, setForbidden] = useState(false);
  const [lastSync, setLastSync] = useState(null);
  const savingRef = useRef(false);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const resync = useCallback(async () => {
    const session = await loadSession();
    if (session) setLastSync(await syncPlanNotificationsForSession(session).catch(() => null));
  }, []);

  const load = useCallback(async () => {
    setLoading(true);
    setMessage(null);
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }
      const [result, status] = await Promise.all([
        getNotificationPreferences(session.accessToken),
        getWaterReminderPermissionStatus(),
      ]);
      setPermission(status);
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setForbidden(Boolean(result.forbidden));
        setMessage({ kind: result.kind || 'error', title: result.title });
        return;
      }
      setForbidden(false);
      setPrefs(result.preferences);
      setLastSync(await syncPlanNotificationsForSession(session).catch(() => null));
    } finally {
      setLoading(false);
    }
  }, [expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const toggle = async (key, value) => {
    // One save at a time; switches are disabled while saving.
    if (!prefs || savingRef.current) return;
    const previous = prefs;
    const next = { ...prefs, [key]: value };
    savingRef.current = true;
    setPrefs(next);
    setSaving(true);
    setMessage(null);
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }
      const result = await saveNotificationPreferences(session.accessToken, next);
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setPrefs(previous);
        setMessage({ kind: result.kind || 'error', title: result.title });
        return;
      }
      setPrefs(result.preferences);
      setMessage({ kind: 'success', title: 'Notification settings saved.' });
      await resync();
    } finally {
      savingRef.current = false;
      setSaving(false);
    }
  };

  const allow = async () => {
    const status = await requestWaterReminderPermission();
    setPermission(status);
    if (status === 'granted') await resync();
  };

  const permissionView = describePermission(permission);

  const permissionStyle = PERMISSION_STYLE[permission] ?? { tone: 'mist', iconName: 'notifications-outline' };
  const onCount = prefs ? CATEGORY_OPTIONS.filter((option) => prefs[option.key] === true).length : 0;

  return (
    <ScreenShell title="Meal & plan notifications" onBack={() => (router.canGoBack() ? router.back() : router.replace('/profile'))}>
      <Tile tone="sand" style={styles.hero}>
        <View style={styles.heroTop}>
          <IconBadge iconName="alarm-outline" tone="white" size={44} />
          <View style={{ flex: 1, gap: 2 }}>
            <TileLabel tone="sand">NOTIFICATIONS ON THIS PHONE</TileLabel>
            <Text style={styles.heroText}>
              Choose which reminders and notices this phone shows for your meal plan and progress.
            </Text>
          </View>
        </View>
        {prefs ? <Chip label={`${onCount} of ${CATEGORY_OPTIONS.length} on`} tone="white" /> : null}
      </Tile>

      {loading && !prefs ? <ActivityIndicator color={ui.sageInk} style={{ marginTop: 16 }} accessibilityLabel="Loading notification settings" /> : null}
      {message ? <View style={{ marginTop: 12 }}><MessageBox kind={message.kind} title={message.title} /></View> : null}
      {!loading && !prefs && !forbidden ? <View style={{ marginTop: 12 }}><GhostButton title="Try again" onPress={load} /></View> : null}

      {prefs ? (
        <View style={styles.card}>
          {CATEGORY_OPTIONS.map((option, index) => {
            const look = OPTION_STYLE[option.key] ?? { iconName: 'notifications-outline', tone: 'sage' };
            const on = prefs[option.key] === true;
            return (
              <View key={option.key} style={[styles.row, index < CATEGORY_OPTIONS.length - 1 && styles.rowLine]}>
                <IconBadge iconName={look.iconName} tone={on ? look.tone : 'white'} size={38} />
                <View style={styles.rowText}>
                  <Text style={styles.rowLabel}>{option.label}</Text>
                  <Text style={styles.rowHint}>{option.hint}</Text>
                </View>
                <Switch
                  accessibilityLabel={option.label}
                  value={on}
                  onValueChange={(value) => toggle(option.key, value)}
                  disabled={saving}
                  trackColor={{ false: ui.line, true: ui.sageInk }}
                />
              </View>
            );
          })}
        </View>
      ) : null}

      {prefs ? (
        <Tile tone={permissionStyle.tone} style={styles.permission}>
          <View style={styles.permissionTop}>
            <IconBadge iconName={permissionStyle.iconName} tone="white" size={34} />
            <View style={{ flex: 1, gap: 2 }}>
              <Text style={styles.rowLabel}>{permissionView.title}</Text>
              <Text style={styles.permissionHint}>{permissionView.hint}</Text>
            </View>
          </View>
          {permission === 'undetermined' ? <PillButton title="Allow notifications" onPress={allow} /> : null}
          {permission === 'denied' ? <PillButton title="Open phone settings" onPress={openSystemNotificationSettings} light /> : null}
        </Tile>
      ) : null}

      {prefs && permissionView.canSchedule && lastSync && typeof lastSync.scheduled === 'number' ? (
        <View style={styles.syncPill}>
          <Ionicons name="calendar-outline" size={14} color={ui.sageInk} />
          <Text style={styles.syncText}>
            {`${lastSync.scheduled} meal or drink reminder${lastSync.scheduled === 1 ? '' : 's'} scheduled on this phone for today and tomorrow.`}
            {lastSync.failed > 0 ? ` ${lastSync.failed} could not be scheduled by the phone.` : ''}
          </Text>
        </View>
      ) : null}

      <View style={styles.footNote}>
        <Ionicons name="information-circle-outline" size={16} color={ui.muted} />
        <Text style={styles.footText}>
          Notifications are scheduled on this phone from your current plan. Plan changes made elsewhere reach this phone
          the next time the app opens. Your phone's battery or notification settings can still delay or block one.
        </Text>
      </View>
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  hero: { padding: 16, gap: 12 },
  heroTop: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  heroText: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.ink },
  card: {
    marginTop: 12,
    paddingHorizontal: 14,
    borderRadius: uiRadius.tile,
    borderWidth: 1,
    borderColor: ui.line,
    backgroundColor: ui.card,
  },
  row: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 14 },
  rowLine: { borderBottomWidth: 1, borderBottomColor: ui.line },
  rowText: { flex: 1, gap: 2 },
  rowLabel: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  rowHint: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  permission: { marginTop: 12, padding: 14, gap: 12 },
  permissionTop: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  permissionHint: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.ink },
  syncPill: {
    marginTop: 12,
    flexDirection: 'row',
    alignItems: 'flex-start',
    gap: 8,
    paddingHorizontal: 12,
    paddingVertical: 10,
    borderRadius: uiRadius.row,
    backgroundColor: ui.sage,
  },
  syncText: { flex: 1, fontFamily: font.medium, fontSize: 12, lineHeight: 17, color: ui.sageInk },
  footNote: { flexDirection: 'row', alignItems: 'flex-start', gap: 6, marginTop: 14 },
  footText: { flex: 1, fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
});
