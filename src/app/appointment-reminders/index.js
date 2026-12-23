import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, StyleSheet, Switch, Text, View } from 'react-native';
import { getAppointmentReminders, saveAppointmentReminders } from '../../api/appointmentReminders';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  getAppointmentReminderPermissionStatus,
  openAppointmentReminderSettings,
  requestAppointmentReminderPermission,
  syncAppointmentReminders,
} from '../../lib/appointmentReminderScheduler';
import { LEAD_OPTIONS, describeReminderPermission } from '../../lib/appointmentReminders';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

// FR-066. Appointment reminder settings for Regular Users and Dietitians.
export default function AppointmentRemindersScreen() {
  const [token, setToken] = useState(null);
  const [prefs, setPrefs] = useState(null);
  const [permission, setPermission] = useState('undetermined');
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [message, setMessage] = useState(null);
  const [lastSync, setLastSync] = useState(null);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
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
      setToken(session.accessToken);
      const [result, status] = await Promise.all([
        getAppointmentReminders(session.accessToken),
        getAppointmentReminderPermissionStatus(),
      ]);
      setPermission(status);
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setMessage({ kind: result.kind || 'error', title: result.title });
        return;
      }
      setPrefs(result.preferences);
      setLastSync(await syncAppointmentReminders({ token: session.accessToken, preferences: result.preferences }));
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
    if (!token || !prefs || saving) return;
    const previous = prefs;
    const next = { ...prefs, [key]: value };
    setPrefs(next);
    setSaving(true);
    setMessage(null);
    try {
      const result = await saveAppointmentReminders(token, next);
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
      setLastSync(await syncAppointmentReminders({ token, preferences: result.preferences }));
    } finally {
      setSaving(false);
    }
  };

  const allow = async () => {
    const status = await requestAppointmentReminderPermission();
    setPermission(status);
    if (status === 'granted' && token && prefs) {
      setLastSync(await syncAppointmentReminders({ token, preferences: prefs }));
    }
  };

  const permissionView = describeReminderPermission(permission);
  const anyEnabled = Boolean(prefs?.remind24Hours || prefs?.remind1Hour);

  return (
    <ScreenShell title="Appointment reminders" onBack={() => (router.canGoBack() ? router.back() : router.replace('/appointments'))}>
      <Text style={styles.lead}>
        Get a reminder on this phone before each confirmed appointment. Turn each reminder on or off
        separately.
      </Text>

      {loading && !prefs ? <ActivityIndicator color={colors.focus} style={{ marginTop: 16 }} /> : null}
      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}

      {prefs ? (
        <View style={styles.card}>
          {LEAD_OPTIONS.map((option) => (
            <View key={option.key} style={styles.row}>
              <Text style={styles.rowLabel}>{option.label}</Text>
              <Switch
                accessibilityLabel={`Reminder ${option.label}`}
                value={prefs[option.key] === true}
                onValueChange={(value) => toggle(option.key, value)}
                disabled={saving}
              />
            </View>
          ))}
        </View>
      ) : null}

      <View style={styles.card}>
        <Text style={styles.rowLabel}>{permissionView.title}</Text>
        <Text style={styles.muted}>{permissionView.hint}</Text>
        {permission === 'undetermined' ? (
          <PrimaryButton title="Allow notifications" onPress={allow} showArrow={false} />
        ) : null}
        {permission === 'denied' ? (
          <GhostButton title="Open phone settings" onPress={openAppointmentReminderSettings} />
        ) : null}
      </View>

      {prefs && permissionView.canSchedule && lastSync?.status === 'synced' ? (
        <Text style={styles.muted}>
          {anyEnabled
            ? `${lastSync.scheduled} reminder${lastSync.scheduled === 1 ? '' : 's'} scheduled on this phone.`
            : 'Both reminders are off. No appointment reminders are scheduled.'}
          {lastSync.failed > 0 ? ` ${lastSync.failed} could not be scheduled by the phone.` : ''}
        </Text>
      ) : null}

      <Text style={styles.muted}>
        Reminders are only for confirmed appointments. If the other person cancels or reschedules,
        this phone updates its reminders the next time the app opens or syncs. Your phone's battery
        or notification settings can still delay or block a reminder.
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
  row: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between' },
  rowLabel: { fontSize: 15, fontWeight: '600', color: colors.text },
  muted: { fontSize: 13, lineHeight: 18, color: colors.muted, marginBottom: 8 },
});
