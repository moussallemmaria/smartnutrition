import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Switch, Text, useWindowDimensions, View } from 'react-native';
import { getActivityTrackingSummary, syncActivitySteps } from '../../api/activityTracking';
import { TONES } from '../../components/modern';
import { ScreenShell } from '../../components/ScreenShell';
import { MessageBox } from '../../components/ui';
import {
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
import { connectionLine, formatNumber, weekBars, weekStats } from '../../lib/activityUi';
import { loadSession } from '../../session';
import { font, ui } from '../../theme';

export default function ActivityTrackingScreen() {
  const { height } = useWindowDimensions();
  const compact = height < 720;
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

  // The page fits one screen (no scrolling), like Home.
  if (loading) {
    return (
      <ScreenShell variant="modern" title="Activity" onBack={back} disableContentScroll>
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} />
          <Text style={styles.muted}>Loading activity…</Text>
        </View>
      </ScreenShell>
    );
  }

  const savedToday = summary.todaySteps?.steps ?? null;
  const liveToday = liveReading?.ok ? liveReading.steps : null;
  const todaySteps = savedToday ?? liveToday;
  const todayLine = savedToday != null
    ? 'Saved from your phone today'
    : liveToday != null
      ? 'Phone reading, not saved yet · tap Sync now'
      : connected
        ? 'No steps synced yet today'
        : 'Connect phone steps below to see today';
  const bars = weekBars(summary.today, summary.recentDays);
  const stats = weekStats(bars);
  const barHeight = compact ? 44 : 70;
  const canSync = connected && !busy;

  return (
    <ScreenShell variant="modern" title="Activity" onBack={back} disableContentScroll>
      <View style={[styles.page, compact && styles.pageCompact]}>
        {/* Today, like the "Today's plan" card on Home. */}
        <View style={[styles.hero, compact && styles.heroCompact]}>
          <View style={[styles.heroText, compact && styles.heroTextCompact]}>
            <Text style={styles.heroKicker}>Today</Text>
            <Text style={[styles.heroBig, compact && styles.heroBigCompact]}>
              {todaySteps != null ? formatNumber(todaySteps) : '—'} <Text style={styles.heroUnit}>steps</Text>
            </Text>
            <Text style={styles.heroMeta} numberOfLines={2}>{todayLine}</Text>
            <Pressable
              accessibilityRole="button"
              accessibilityState={{ disabled: !canSync }}
              disabled={!canSync}
              onPress={onSyncNow}
              style={({ pressed }) => [styles.syncButton, compact && styles.syncCompact, !canSync && styles.syncDisabled, pressed && { opacity: 0.8 }]}
            >
              {busy ? <ActivityIndicator size="small" color={ui.card} /> : <Ionicons name="sync" size={14} color={ui.card} />}
              <Text style={styles.syncText}>{busy ? 'Syncing…' : 'Sync now'}</Text>
            </Pressable>
          </View>
          <View style={[styles.heroIcon, compact && styles.heroIconCompact]}>
            <Ionicons name="walk" size={compact ? 34 : 44} color={TONES.sage.ink} />
          </View>
        </View>

        <View style={styles.tileRow}>
          <View style={[styles.tile, { backgroundColor: ui.sand }, compact && styles.tileCompact]}>
            <Text style={styles.tileLabel}>This week</Text>
            <Text style={styles.tileBig}>{stats.daysWithSteps ? formatNumber(stats.total) : '—'}</Text>
            <Text style={styles.tileMeta}>steps in 7 days</Text>
          </View>
          <View style={[styles.tile, { backgroundColor: ui.lavender }, compact && styles.tileCompact]}>
            <Text style={styles.tileLabel}>Daily average</Text>
            <Text style={styles.tileBig}>{formatNumber(stats.average)}</Text>
            <Text style={styles.tileMeta}>
              {stats.daysWithSteps ? `over ${stats.daysWithSteps} day${stats.daysWithSteps === 1 ? '' : 's'} with steps` : 'no steps saved yet'}
            </Text>
          </View>
        </View>

        <View style={[styles.card, compact && styles.cardCompact]}>
          <Text style={styles.cardTitle}>Last 7 days</Text>
          <View style={styles.bars}>
            {bars.map((bar) => (
              <View
                key={bar.date}
                style={styles.barCol}
                accessible
                accessibilityLabel={`${bar.label}: ${bar.steps == null ? 'no steps saved' : `${formatNumber(bar.steps)} steps`}`}
              >
                <View style={[styles.barTrack, { height: barHeight }]}>
                  {bar.steps != null ? (
                    <View
                      style={[
                        styles.barFill,
                        { height: Math.max(8, bar.fraction * barHeight) },
                        bar.isToday ? styles.barToday : styles.barPast,
                      ]}
                    />
                  ) : null}
                </View>
                <Text style={[styles.barLabel, bar.isToday && styles.barLabelToday]}>{bar.label}</Text>
              </View>
            ))}
          </View>
        </View>

        <View style={[styles.connectRow, compact && styles.cardCompact]}>
          <View style={styles.rowIcon}>
            <Ionicons name="phone-portrait-outline" size={18} color={TONES.mist.ink} />
          </View>
          <View style={styles.connectText}>
            <Text style={styles.rowTitle}>Phone steps</Text>
            <Text style={styles.rowMeta}>{connectionLine({ connected, availability, permissionStatus })}</Text>
            {permissionStatus === 'denied' ? (
              <Pressable accessibilityRole="button" onPress={openSystemMotionSettings} hitSlop={8}>
                <Text style={styles.link}>Open settings</Text>
              </Pressable>
            ) : null}
          </View>
          <Switch
            value={connected}
            onValueChange={onToggleConnect}
            disabled={busy}
            trackColor={{ false: ui.line, true: TONES.sage.ink }}
            thumbColor={ui.card}
            activeThumbColor={ui.card}
            accessibilityLabel="Connect phone steps"
          />
        </View>

        {notice ? <MessageBox {...notice} /> : null}

        <View style={styles.spacer} />
        <View style={styles.linkRow}>
          <LinkPill compact={compact} icon="barbell-outline" title="Workouts" onPress={() => router.push('/workout-tracking')} />
          <LinkPill compact={compact} icon="stats-chart-outline" title="Progress" onPress={() => router.push('/progress')} />
        </View>
      </View>
    </ScreenShell>
  );
}

function LinkPill({ icon, title, onPress, compact }) {
  return (
    <Pressable
      accessibilityRole="button"
      onPress={onPress}
      style={({ pressed }) => [styles.linkPill, compact && styles.linkPillCompact, pressed && { opacity: 0.7 }]}
    >
      <Ionicons name={icon} size={16} color={ui.ink} />
      <Text style={styles.linkText}>{title}</Text>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  center: { paddingVertical: 80, alignItems: 'center', gap: 12 },
  muted: { fontFamily: font.regular, fontSize: 14, color: ui.muted },
  page: { flex: 1, gap: 12, paddingBottom: 8 },
  pageCompact: { gap: 8 },
  hero: { flexDirection: 'row', alignItems: 'center', backgroundColor: ui.sage, borderRadius: 26, padding: 18, gap: 10 },
  heroCompact: { padding: 14 },
  heroText: { flex: 1, gap: 4 },
  heroTextCompact: { gap: 1 },
  heroKicker: { fontFamily: font.medium, fontSize: 13, color: ui.inkSoft },
  heroBig: { fontFamily: font.bold, fontSize: 28, color: ui.ink, letterSpacing: -0.5 },
  heroBigCompact: { fontSize: 24 },
  heroUnit: { fontFamily: font.regular, fontSize: 15, color: ui.inkSoft, letterSpacing: 0 },
  heroMeta: { fontFamily: font.regular, fontSize: 13, color: ui.inkSoft },
  syncButton: {
    marginTop: 8,
    alignSelf: 'flex-start',
    flexDirection: 'row',
    alignItems: 'center',
    gap: 6,
    backgroundColor: ui.ink,
    borderRadius: 999,
    paddingVertical: 9,
    paddingHorizontal: 14,
  },
  syncCompact: { marginTop: 4, paddingVertical: 7 },
  syncDisabled: { opacity: 0.35 },
  syncText: { fontFamily: font.semibold, fontSize: 13, color: ui.card },
  heroIcon: { width: 88, height: 88, borderRadius: 44, backgroundColor: ui.card, alignItems: 'center', justifyContent: 'center' },
  heroIconCompact: { width: 68, height: 68, borderRadius: 34 },
  tileRow: { flexDirection: 'row', gap: 10 },
  tile: { flex: 1, borderRadius: 22, padding: 14, gap: 2 },
  tileCompact: { padding: 10 },
  tileLabel: { fontFamily: font.medium, fontSize: 12, color: ui.inkSoft },
  tileBig: { fontFamily: font.bold, fontSize: 22, color: ui.ink },
  tileMeta: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  card: { backgroundColor: ui.card, borderRadius: 22, borderWidth: 1, borderColor: ui.line, padding: 14, gap: 8 },
  cardCompact: { padding: 10 },
  cardTitle: { fontFamily: font.bold, fontSize: 15, color: ui.ink },
  bars: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'flex-end' },
  barCol: { flex: 1, alignItems: 'center', gap: 4 },
  barTrack: { width: 22, borderRadius: 11, backgroundColor: ui.line, justifyContent: 'flex-end', overflow: 'hidden' },
  barFill: { width: 22, borderRadius: 11 },
  barPast: { backgroundColor: ui.sageTrack },
  barToday: { backgroundColor: TONES.sage.ink },
  barLabel: { fontFamily: font.regular, fontSize: 11, color: ui.muted },
  barLabelToday: { fontFamily: font.bold, color: ui.ink },
  connectRow: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
    backgroundColor: ui.card,
    borderRadius: 22,
    borderWidth: 1,
    borderColor: ui.line,
    padding: 14,
  },
  rowIcon: { width: 36, height: 36, borderRadius: 18, backgroundColor: ui.mist, alignItems: 'center', justifyContent: 'center' },
  connectText: { flex: 1, gap: 1 },
  rowTitle: { fontFamily: font.semibold, fontSize: 15, color: ui.ink },
  rowMeta: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  link: { fontFamily: font.semibold, fontSize: 13, color: ui.sageInk, marginTop: 2 },
  spacer: { flex: 1, minHeight: 4 },
  linkRow: { flexDirection: 'row', gap: 10 },
  linkPill: {
    flex: 1,
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'center',
    gap: 6,
    borderRadius: 999,
    borderWidth: 1,
    borderColor: ui.line,
    backgroundColor: ui.card,
    paddingVertical: 14,
  },
  linkPillCompact: { paddingVertical: 10 },
  linkText: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
});
