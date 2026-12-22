import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, StyleSheet, Switch, Text, View } from 'react-native';
import { getNotificationPreferences, saveNotificationPreferences } from '../../api/notificationPreferences';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { syncPlanNotificationsForSession } from '../../lib/planNotificationScheduler';
import { CATEGORY_OPTIONS, describePermission } from '../../lib/planNotifications';
// FR-046 permission helpers, reused unchanged (the same ones FR-066 uses).
import {
  getWaterReminderPermissionStatus,
  openSystemNotificationSettings,
  requestWaterReminderPermission,
} from '../../lib/waterReminderScheduler';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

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

  return (
    <ScreenShell title="Meal & plan notifications" onBack={() => (router.canGoBack() ? router.back() : router.replace('/profile'))}>
      <Text style={styles.lead}>
        Choose which reminders and notices this phone shows for your meal plan and progress.
      </Text>
      {loading && !prefs ? <ActivityIndicator color={colors.focus} style={{ marginTop: 16 }} accessibilityLabel="Loading notification settings" /> : null}
      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
      {!loading && !prefs && !forbidden ? <GhostButton title="Try again" onPress={load} /> : null}
      {prefs ? (
        <View style={styles.card}>
          {CATEGORY_OPTIONS.map((option) => (
            <View key={option.key} style={styles.row}>
              <View style={styles.rowText}>
                <Text style={styles.rowLabel}>{option.label}</Text>
                <Text style={styles.muted}>{option.hint}</Text>
              </View>
              <Switch
                accessibilityLabel={option.label}
                value={prefs[option.key] === true}
                onValueChange={(value) => toggle(option.key, value)}
                disabled={saving}
              />
            </View>
          ))}
        </View>
      ) : null}
      {prefs ? (
        <View style={styles.card}>
          <Text style={styles.rowLabel}>{permissionView.title}</Text>
          <Text style={styles.muted}>{permissionView.hint}</Text>
          {permission === 'undetermined' ? <PrimaryButton title="Allow notifications" onPress={allow} showArrow={false} /> : null}
          {permission === 'denied' ? <GhostButton title="Open phone settings" onPress={openSystemNotificationSettings} /> : null}
        </View>
      ) : null}
      {prefs && permissionView.canSchedule && lastSync && typeof lastSync.scheduled === 'number' ? (
        <Text style={styles.muted}>
          {`${lastSync.scheduled} meal or drink reminder${lastSync.scheduled === 1 ? '' : 's'} scheduled on this phone for today and tomorrow.`}
          {lastSync.failed > 0 ? ` ${lastSync.failed} could not be scheduled by the phone.` : ''}
        </Text>
      ) : null}
      <Text style={styles.muted}>
        Notifications are scheduled on this phone from your current plan. Plan changes made elsewhere reach this phone
        the next time the app opens. Your phone's battery or notification settings can still delay or block one.
      </Text>
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 12 },
  card: {
    marginBottom: 12,
    padding: 16,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.white,
    gap: 10,
  },
  row: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 12 },
  rowText: { flex: 1 },
  rowLabel: { fontSize: 15, fontWeight: '600', color: colors.text },
  muted: { fontSize: 13, lineHeight: 18, color: colors.muted, marginBottom: 8 },
});
