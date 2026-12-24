import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, StyleSheet, Switch, Text, View } from 'react-native';
import { getAppointmentReminders, saveAppointmentReminders } from '../../api/appointmentReminders';
import { ScreenShell } from '../../components/ScreenShell';
import { MessageBox } from '../../components/ui';
import { Chip, IconBadge, PillButton, Tile, TileLabel } from '../../components/modern';
import {
  getAppointmentReminderPermissionStatus,
  openAppointmentReminderSettings,
  requestAppointmentReminderPermission,
  syncAppointmentReminders,
} from '../../lib/appointmentReminderScheduler';
import { LEAD_OPTIONS, describeReminderPermission } from '../../lib/appointmentReminders';
import { clearSession, loadSession } from '../../session';
import { font, ui, uiRadius } from '../../theme';

// Display only: an icon and accent per existing reminder, and a tone per permission state.
const OPTION_STYLE = Object.freeze({
  remind24Hours: { iconName: 'calendar-outline', tone: 'lavender' },
  remind1Hour: { iconName: 'time-outline', tone: 'sand' },
});
const PERMISSION_STYLE = Object.freeze({
  granted: { tone: 'sage', iconName: 'checkmark-circle-outline' },
  denied: { tone: 'blush', iconName: 'notifications-off-outline' },
});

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

  const permissionStyle = PERMISSION_STYLE[permission] ?? { tone: 'mist', iconName: 'notifications-outline' };
  const onCount = prefs ? LEAD_OPTIONS.filter((option) => prefs[option.key] === true).length : 0;

  return (
    <ScreenShell title="Appointment reminders" onBack={() => (router.canGoBack() ? router.back() : router.replace('/appointments'))}>
      <Tile tone="mist" style={styles.hero}>
        <View style={styles.heroTop}>
          <IconBadge iconName="notifications-outline" tone="white" size={44} />
          <View style={{ flex: 1, gap: 2 }}>
            <TileLabel tone="mist">REMINDERS ON THIS PHONE</TileLabel>
            <Text style={styles.heroText}>
              Get a reminder on this phone before each confirmed appointment. Turn each reminder on or off
              separately.
            </Text>
          </View>
        </View>
        {prefs ? <Chip label={`${onCount} of ${LEAD_OPTIONS.length} on`} tone="white" /> : null}
      </Tile>

      {loading && !prefs ? <ActivityIndicator color={ui.sageInk} style={{ marginTop: 16 }} /> : null}
      {message ? <View style={{ marginTop: 12 }}><MessageBox kind={message.kind} title={message.title} /></View> : null}

      {prefs ? (
        <View style={styles.card}>
          {LEAD_OPTIONS.map((option, index) => {
            const look = OPTION_STYLE[option.key] ?? { iconName: 'alarm-outline', tone: 'sage' };
            const on = prefs[option.key] === true;
            return (
              <View key={option.key} style={[styles.row, index < LEAD_OPTIONS.length - 1 && styles.rowLine]}>
                <IconBadge iconName={look.iconName} tone={on ? look.tone : 'white'} size={38} />
                <Text style={[styles.rowLabel, { flex: 1 }]}>{option.label}</Text>
                <Switch
                  accessibilityLabel={`Reminder ${option.label}`}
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

      <Tile tone={permissionStyle.tone} style={styles.permission}>
        <View style={styles.permissionTop}>
          <IconBadge iconName={permissionStyle.iconName} tone="white" size={34} />
          <View style={{ flex: 1, gap: 2 }}>
            <Text style={styles.rowLabel}>{permissionView.title}</Text>
            <Text style={styles.permissionHint}>{permissionView.hint}</Text>
          </View>
        </View>
        {permission === 'undetermined' ? <PillButton title="Allow notifications" onPress={allow} /> : null}
        {permission === 'denied' ? <PillButton title="Open phone settings" onPress={openAppointmentReminderSettings} light /> : null}
      </Tile>

      {prefs && permissionView.canSchedule && lastSync?.status === 'synced' ? (
        <View style={styles.syncPill}>
          <Ionicons name="calendar-outline" size={14} color={ui.sageInk} />
          <Text style={styles.syncText}>
            {anyEnabled
              ? `${lastSync.scheduled} reminder${lastSync.scheduled === 1 ? '' : 's'} scheduled on this phone.`
              : 'Both reminders are off. No appointment reminders are scheduled.'}
            {lastSync.failed > 0 ? ` ${lastSync.failed} could not be scheduled by the phone.` : ''}
          </Text>
        </View>
      ) : null}

      <View style={styles.footNote}>
        <Ionicons name="information-circle-outline" size={16} color={ui.muted} />
        <Text style={styles.footText}>
          Reminders are only for confirmed appointments. If the other person cancels or reschedules,
          this phone updates its reminders the next time the app opens or syncs. Your phone's battery
          or notification settings can still delay or block a reminder.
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
  rowLabel: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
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
