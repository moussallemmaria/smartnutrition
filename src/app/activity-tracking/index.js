import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, StyleSheet, Switch, Text, View } from 'react-native';
import { getActivityTrackingSummary, syncActivitySteps } from '../../api/activityTracking';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  ACTIVITY_DISCLAIMER,
  buildSyncPayload,
  canSyncSteps,
  describePermissionStatus,
  describeProviderAvailability,
  formatSteps,
  pickSummary,
} from '../../lib/activityTracking';
import {
  getStepPermissionStatus,
  getStepSensorAvailability,
  openSystemMotionSettings,
  readTodayPhoneSteps,
  requestStepPermission,
} from '../../lib/activityStepsProvider';
import { loadActivityConnection, saveActivityConnection } from '../../lib/activityTrackingStore';
import { loadSession } from '../../session';
import { calmColors as colors, calmRadius as radius } from '../../theme';
import { calmSheet } from '../../components/calm';

export default function ActivityTrackingScreen() {
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState(null);
  const [userId, setUserId] = useState(null);
  const [token, setToken] = useState(null);
  const [connected, setConnected] = useState(false);
  const [permissionStatus, setPermissionStatus] = useState('undetermined');
  const [availability, setAvailability] = useState('unavailable');
  const [summary, setSummary] = useState(pickSummary(null));
  const [liveReading, setLiveReading] = useState(null);

  const refresh = useCallback(async () => {
    setLoading(true);
    setNotice(null);
    const session = await loadSession();
    if (!session?.accessToken) {
      router.replace('/sign-in');
      return;
    }
    const uid = session.user?.id || session.user?.userId || session.userId || null;
    setUserId(uid);
    setToken(session.accessToken);

    const connection = await loadActivityConnection(uid);
    setConnected(connection.connected === true);

    const nextAvailability = await getStepSensorAvailability();
    setAvailability(nextAvailability);
    const permission = await getStepPermissionStatus();
    setPermissionStatus(permission);

    const remote = await getActivityTrackingSummary(session.accessToken, { days: 7 });
    if (remote.unauthorized) {
      router.replace('/sign-in?expired=1');
      return;
    }
    if (!remote.ok) {
      setNotice(remote);
    } else {
      setSummary(remote.summary);
    }

    if (connection.connected && canSyncSteps({
      connected: true,
      permissionStatus: permission,
      availability: nextAvailability,
    })) {
      const reading = await readTodayPhoneSteps();
      setLiveReading(reading);
    } else {
      setLiveReading(null);
    }

    setLoading(false);
  }, []);

  useFocusEffect(
    useCallback(() => {
      refresh();
    }, [refresh]),
  );

  const onToggleConnect = async (nextConnected) => {
    setNotice(null);
    setBusy(true);
    try {
      if (nextConnected) {
        const nextAvailability = await getStepSensorAvailability();
        setAvailability(nextAvailability);
        if (nextAvailability !== 'available') {
          setNotice(describeProviderAvailability(nextAvailability));
          setConnected(false);
          await saveActivityConnection(userId, { connected: false });
          return;
        }

        let permission = await getStepPermissionStatus();
        if (permission !== 'granted') {
          permission = await requestStepPermission();
        }
        setPermissionStatus(permission);
        if (permission !== 'granted') {
          setNotice(describePermissionStatus(permission));
          setConnected(false);
          await saveActivityConnection(userId, { connected: false });
          return;
        }

        await saveActivityConnection(userId, { connected: true });
        setConnected(true);

        const reading = await readTodayPhoneSteps();
        setLiveReading(reading);
        if (!reading.ok) {
          setNotice({
            kind: 'warning',
            title: 'Connected, but steps could not be read yet.',
            detail: 'No invented totals were saved. Try Sync when the sensor has data.',
          });
          return;
        }

        const synced = await syncActivitySteps(
          token,
          buildSyncPayload({
            activityDate: reading.activityDate,
            steps: reading.steps,
            source: reading.source,
          }),
        );
        if (synced.unauthorized) {
          router.replace('/sign-in?expired=1');
          return;
        }
        if (!synced.ok) {
          setNotice(synced);
          return;
        }
        setNotice({ kind: 'success', title: `Synced ${formatSteps(synced.day.steps)} for ${synced.day.activityDate}.` });
        const remote = await getActivityTrackingSummary(token, { days: 7 });
        if (remote.ok) setSummary(remote.summary);
        return;
      }

      await saveActivityConnection(userId, { connected: false });
      setConnected(false);
      setLiveReading(null);
      setNotice({
        kind: 'info',
        title: 'Activity tracking disconnected.',
        detail: 'Existing saved step days remain in progress history. No further phone sync will run.',
      });
    } finally {
      setBusy(false);
    }
  };

  const onSyncNow = async () => {
    setNotice(null);
    setBusy(true);
    try {
      if (!canSyncSteps({ connected, permissionStatus, availability })) {
        setNotice({
          kind: 'warning',
          title: 'Connect activity tracking and allow motion access before syncing.',
        });
        return;
      }
      const reading = await readTodayPhoneSteps();
      setLiveReading(reading);
      if (!reading.ok) {
        setNotice({
          kind: 'warning',
          title: 'No supported step reading is available right now.',
          detail: 'SmartNutrition will not invent a zero or estimated total.',
        });
        return;
      }
      const synced = await syncActivitySteps(
        token,
        buildSyncPayload({
          activityDate: reading.activityDate,
          steps: reading.steps,
          source: reading.source,
        }),
      );
      if (synced.unauthorized) {
        router.replace('/sign-in?expired=1');
        return;
      }
      if (!synced.ok) {
        setNotice(synced);
        return;
      }
      setNotice({ kind: 'success', title: `Synced ${formatSteps(synced.day.steps)} for ${synced.day.activityDate}.` });
      const remote = await getActivityTrackingSummary(token, { days: 7 });
      if (remote.ok) setSummary(remote.summary);
    } finally {
      setBusy(false);
    }
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/profile'));

  if (loading) {
    return (
      <ScreenShell variant="modern" title="Activity tracking" onBack={back}>
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
          <Text style={styles.muted}>Loading activity tracking…</Text>
        </View>
      </ScreenShell>
    );
  }

  return (
    <ScreenShell variant="modern" title="Activity tracking" onBack={back}>
      {notice ? <MessageBox {...notice} /> : null}

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Daily steps</Text>
        <Text style={styles.muted}>{ACTIVITY_DISCLAIMER}</Text>
        <View style={styles.row}>
          <Text style={styles.label}>Connect phone steps</Text>
          <Switch
            value={connected}
            onValueChange={onToggleConnect}
            disabled={busy}
            trackColor={{ false: '#D7DEE7', true: colors.accent }}
            thumbColor="#FFFFFF"
          />
        </View>
        <Text style={styles.muted}>Sensor: {availability}</Text>
        <Text style={styles.muted}>Permission: {permissionStatus}</Text>
        {permissionStatus === 'denied' ? (
          <GhostButton title="Open system settings" onPress={openSystemMotionSettings} />
        ) : null}
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Today</Text>
        <Text style={styles.budgetLine}>
          Saved: {summary.todaySteps ? formatSteps(summary.todaySteps.steps) : 'No synced steps yet'}
        </Text>
        {summary.todaySteps ? (
          <Text style={styles.muted}>
            {summary.todaySteps.activityDate} · source {summary.todaySteps.source}
          </Text>
        ) : (
          <Text style={styles.muted}>Empty until a supported phone reading is synced.</Text>
        )}
        {liveReading?.ok ? (
          <Text style={styles.muted}>Live phone reading: {formatSteps(liveReading.steps)}</Text>
        ) : null}
        <PrimaryButton
          title={busy ? 'Working…' : 'Sync today from phone'}
          onPress={onSyncNow}
          disabled={busy || !connected}
          showArrow={false}
        />
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Recent days (progress window)</Text>
        <Text style={styles.muted}>
          {summary.dayCountInWindow} day(s) · {formatSteps(summary.totalStepsInWindow)} total · {summary.timeZoneId}
        </Text>
        {summary.recentDays.length === 0 ? (
          <Text style={styles.muted}>No supported activity days are associated yet.</Text>
        ) : (
          summary.recentDays.map((day) => (
            <Text key={`${day.activityDate}-${day.source}`} style={styles.muted}>
              {day.activityDate}: {formatSteps(day.steps)} · {day.source}
            </Text>
          ))
        )}
      </View>

      <PrimaryButton
        title="View progress analytics"
        onPress={() => router.push('/progress')}
        showArrow={false}
      />
      <GhostButton title="Refresh" onPress={refresh} disabled={busy} />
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
  budgetLine: {
    fontSize: 15,
    fontWeight: '700',
    color: colors.text,
  },
  row: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    gap: 12,
  },
  label: {
    flex: 1,
    fontSize: 15,
    fontWeight: '600',
    color: colors.text,
  },
});
