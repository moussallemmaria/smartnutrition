import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, ScrollView, StyleSheet, Text, useWindowDimensions, View } from 'react-native';
import { getProgressAnalytics } from '../../api/progress';
import { PillButton, PillToggle, TONES } from '../../components/modern';
import { ScreenShell } from '../../components/ScreenShell';
import { CompareRow, compareLabels } from '../../components/WeekCompare';
import { BottomSheet, PhotoHero, SoftNote, TopTitle } from '../../components/calmPage';
import { chartBars, heroLine, summaryTiles } from '../../lib/progressPageUi';
import { PROGRESS_WINDOW_OPTIONS, describeProgressState, normalizeWindowDays } from '../../lib/progressUi';
import { buildProgressVisualizations } from '../../lib/progressVisualization';
import { startTimer } from '../../lib/perf';
import { PROGRESS_PHOTOS_ROUTE } from '../../lib/progressPhotosUi';
import { goalTitle, periodRange, weightLine } from '../../lib/goalProgressUi';
import { weekComparison } from '../../lib/weekCompareUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

const HERO_PHOTO = require('../../../assets/images/progress/hero.jpg');

// One chart at a time; each tab has its own soft color.
const CHART_TABS = [
  { value: 'weight', label: 'Weight', tone: 'sage', relative: true },
  { value: 'calories', label: 'Calories', tone: 'blush' },
  { value: 'water', label: 'Water', tone: 'mist' },
  { value: 'steps', label: 'Steps', tone: 'sand' },
];

const RANGE_OPTIONS = PROGRESS_WINDOW_OPTIONS.map((option) => ({ value: String(option.value), label: option.label }));

// FR-081: the goal view opens as a sheet from the Goal button.
const GOAL_PANEL = { value: 'goal', label: 'Goal' };
const COMPARE_RANGES = [
  { value: '7', label: '7 days' },
  { value: '30', label: '30 days' },
];

export default function ProgressAnalyticsScreen() {
  const { height } = useWindowDimensions();
  const compact = height < 720;
  const [state, setState] = useState({ status: 'loading' });
  const [windowDays, setWindowDays] = useState(7);
  const [chartTab, setChartTab] = useState('weight');
  const [panel, setPanel] = useState('overview');
  const [compareRange, setCompareRange] = useState('7');
  const [compareState, setCompareState] = useState({ status: 'idle' });
  const hasReadyRef = useRef(false);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async ({ soft = false, days = windowDays } = {}) => {
    const timer = startTimer('progress.load');
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }

      if (!soft || !hasReadyRef.current) {
        setState({ status: 'loading' });
      }

      const result = await getProgressAnalytics(session.accessToken, {
        days: normalizeWindowDays(days),
        force: !soft,
      });
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setState({ status: 'error', message: result });
        return;
      }

      hasReadyRef.current = true;
      setState({ status: 'ready', analytics: result.analytics });
    } catch (error) {
      setState({
        status: 'error',
        message: {
          kind: 'error',
          title: error?.message || 'Progress analytics could not be loaded.',
        },
      });
    } finally {
      timer.end();
    }
  }, [expired, windowDays]);

  useFocusEffect(
    useCallback(() => {
      load({ soft: hasReadyRef.current });
    }, [load]),
  );

  const onChangeWindow = (value) => {
    const next = normalizeWindowDays(value);
    setWindowDays(next);
    load({ soft: false, days: next });
  };

  const loadCompare = useCallback(async (days) => {
    setCompareState((current) => (current.status === 'ready' ? current : { status: 'loading' }));
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    const result = await getProgressAnalytics(session.accessToken, { days: Number(days) * 2 });
    if (result.unauthorized) {
      await expired();
      return;
    }
    setCompareState(result.ok ? { status: 'ready', analytics: result.analytics, days: Number(days) } : { status: 'error', message: result });
  }, [expired]);

  useEffect(() => {
    if (panel === 'compare') loadCompare(compareRange);
  }, [panel, compareRange, loadCompare]);

  const comparison = useMemo(
    () => (compareState.status === 'ready' ? weekComparison(compareState.analytics, compareState.days) : null),
    [compareState],
  );

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const view = describeProgressState({
    loading: state.status === 'loading',
    error: state.status === 'error' ? state.message : null,
    analytics: state.analytics,
  });
  const viz = useMemo(
    () => (state.analytics ? buildProgressVisualizations(state.analytics) : null),
    [state.analytics],
  );

  // The page fits one screen (no scrolling), like Home.
  if (view === 'loading') {
    return (
      <ScreenShell variant="modern" topTitle={<TopTitle>Progress</TopTitle>} onBack={back} disableContentScroll>
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} />
          <Text style={styles.muted}>Loading progress…</Text>
        </View>
      </ScreenShell>
    );
  }

  if (view === 'error') {
    return (
      <ScreenShell variant="modern" topTitle={<TopTitle>Progress</TopTitle>} onBack={back} disableContentScroll>
        <View style={styles.page}>
          <SoftNote iconName="alert-circle-outline" tone="blush">{state.message?.title || 'Something went wrong.'}</SoftNote>
          <PillButton title="Try again" onPress={() => load({ soft: false })} />
        </View>
      </ScreenShell>
    );
  }

  const analytics = state.analytics;
  const tiles = summaryTiles(analytics);
  const tab = CHART_TABS.find((item) => item.value === chartTab) ?? CHART_TABS[0];
  const series = viz?.[tab.value];
  const bars = chartBars(series, { relative: tab.relative });
  const chartHeight = compact ? 52 : 84;

  return (
    <ScreenShell
      variant="modern"
      topTitle={<TopTitle>Progress</TopTitle>}
      onBack={back}
      disableContentScroll
      right={
        // FR-080: private progress photos (save, view, compare, delete).
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Progress photos"
          onPress={() => router.push(PROGRESS_PHOTOS_ROUTE)}
          hitSlop={6}
          style={({ pressed }) => [styles.photosButton, pressed && { opacity: 0.8 }]}
        >
          <Ionicons name="images-outline" size={18} color={ui.ink} />
        </Pressable>
      }
    >
      <View style={[styles.page, compact && styles.pageCompact]}>
        <PhotoHero source={HERO_PHOTO} height={compact ? 100 : 124}>
          <View style={styles.heroLabel}>
            <Text style={styles.kicker}>{analytics.goalLabel ? 'Your goal' : 'No goal set yet'}</Text>
            <Text style={[styles.heroTitle, compact && styles.heroTitleCompact]} numberOfLines={1}>
              {analytics.goalLabel || 'Set a goal on your profile'}
            </Text>
            <Text style={styles.heroMeta} numberOfLines={1}>{heroLine(analytics)}</Text>
          </View>
        </PhotoHero>

        {(
          <>
            <PillToggle options={RANGE_OPTIONS} value={String(windowDays)} onChange={onChangeWindow} green />

            <View style={styles.grid}>
              {tiles.map((tile) => (
                <View key={tile.key} style={[styles.tile, compact && styles.tileCompact]}>
                  {/* White box; the color lives in the small icon circle, as on Nutrition. */}
                  <View style={styles.tileHead}>
                    <View style={[styles.tileIcon, { backgroundColor: TONES[tile.tone].bg }]}>
                      <Ionicons name={tile.icon} size={13} color={TONES[tile.tone].ink} />
                    </View>
                    <Text style={styles.kicker}>{tile.label}</Text>
                  </View>
                  <Text style={[styles.tileValue, compact && styles.tileValueCompact]}>
                    {tile.value} {tile.unit ? <Text style={styles.tileUnit}>{tile.unit}</Text> : null}
                  </Text>
                  {compact ? null : <Text style={styles.muted} numberOfLines={1}>{tile.meta}</Text>}
                </View>
              ))}
            </View>

            <View style={[styles.card, compact && styles.cardCompact]}>
              <View style={styles.tabs} accessibilityRole="tablist">
                {CHART_TABS.map((item) => {
                  const on = item.value === tab.value;
                  return (
                    <Pressable
                      key={item.value}
                      accessibilityRole="tab"
                      accessibilityState={{ selected: on }}
                      onPress={() => setChartTab(item.value)}
                      style={[styles.tab, on && { backgroundColor: TONES[item.tone].bg }]}
                    >
                      <Text style={[styles.tabText, on && { color: TONES[item.tone].ink, fontFamily: font.semibold }]}>{item.label}</Text>
                    </Pressable>
                  );
                })}
              </View>
              {bars.length ? (
                <View style={[styles.chart, bars.length > 31 && styles.chartDense, { height: chartHeight + 20 }]}>
                  {bars.map((bar) => (
                    <View
                      key={bar.key}
                      style={styles.barCol}
                      accessible
                      accessibilityLabel={bar.empty ? `${bar.label}: nothing recorded` : `${bar.label}: ${bar.value}`}
                    >
                      <View style={[styles.barTrack, bar.empty && styles.barTrackEmpty, { height: chartHeight }]}>
                        <View
                          style={[
                            styles.barFill,
                            { height: bar.fraction * chartHeight, backgroundColor: bar.isLast ? TONES[tab.tone].ink : `${TONES[tab.tone].ink}55` },
                          ]}
                        />
                      </View>
                      <Text style={[styles.barLabel, bar.isLast && styles.barLabelLast]} numberOfLines={1}>
                        {bar.showLabel ? bar.label : ''}
                      </Text>
                    </View>
                  ))}
                </View>
              ) : (
                <View style={[styles.chartEmpty, { height: chartHeight + 20 }]}>
                  <Text style={[styles.muted, styles.centerText]}>{series?.message || 'Nothing recorded in this window yet.'}</Text>
                </View>
              )}
            </View>
            <View style={styles.bottomRow}>
              <Pressable accessibilityRole="button" onPress={() => setPanel('compare')} style={({ pressed }) => [styles.bottomButton, pressed && { opacity: 0.7 }]}>
                <Ionicons name="git-compare-outline" size={16} color={ui.ink} />
                <Text style={styles.bottomText}>Compare</Text>
              </Pressable>
              {/* FR-081: progress toward the current goal and earlier goals. */}
              <Pressable accessibilityRole="button" onPress={() => setPanel(GOAL_PANEL.value)} style={({ pressed }) => [styles.bottomButton, pressed && { opacity: 0.7 }]}>
                <Ionicons name="flag-outline" size={16} color={ui.ink} />
                <Text style={styles.bottomText}>{GOAL_PANEL.label}</Text>
              </Pressable>
              <Pressable
                accessibilityRole="button"
                onPress={() => router.push(`/progress/details?days=${windowDays}`)}
                style={({ pressed }) => [styles.bottomButton, pressed && { opacity: 0.7 }]}
              >
                <Ionicons name="stats-chart-outline" size={16} color={ui.ink} />
                <Text style={styles.bottomText}>Details</Text>
              </Pressable>
            </View>
          </>
        )}
      </View>

      <BottomSheet visible={panel === 'goal'} title="Your goals" onClose={() => setPanel('overview')}>
        <ScrollView style={styles.compareList} contentContainerStyle={styles.compareListContent} showsVerticalScrollIndicator={false}>
          {analytics.goalProgress ? (
            <>
              <View style={styles.card}>
                <Text style={styles.compareTitle}>Current goal · {periodRange(analytics.goalProgress.current)}</Text>
                <Text style={styles.goalTitle}>{goalTitle(analytics.goalProgress.current)}</Text>
                <Text style={styles.goalWeight}>{weightLine(analytics.goalProgress.current)}</Text>
                {analytics.goalProgress.current.interpretation ? (
                  <Text style={styles.muted}>{analytics.goalProgress.current.interpretation}</Text>
                ) : null}
              </View>
              <Text style={styles.compareTitle}>Earlier goals</Text>
              {analytics.goalProgress.history.length ? (
                analytics.goalProgress.history.map((period, index) => (
                  <View key={`${period.goal}-${period.endedOn}-${index}`} style={styles.card}>
                    <Text style={styles.muted}>{periodRange(period)}</Text>
                    <Text style={styles.goalHistoryTitle}>{goalTitle(period)}</Text>
                    <Text style={styles.goalWeight}>{weightLine(period)}</Text>
                  </View>
                ))
              ) : (
                <Text style={styles.muted}>No earlier goals. Goals you change on your profile appear here.</Text>
              )}
            </>
          ) : (
            <Text style={[styles.muted, styles.centerText]}>Goal progress is not available yet.</Text>
          )}
        </ScrollView>
      </BottomSheet>
      <BottomSheet visible={panel === 'compare'} title="Compare" onClose={() => setPanel('overview')}>
          <View style={styles.compareHead}>
            <Text style={styles.compareTitle} numberOfLines={2}>{comparison?.title ?? ''}</Text>
            <View style={styles.compareToggle}>
              <PillToggle options={COMPARE_RANGES} value={compareRange} onChange={setCompareRange} green />
            </View>
          </View>
          {compareState.status === 'loading' ? (
            <View style={styles.compareLoading}>
              <ActivityIndicator color={ui.ink} />
            </View>
          ) : null}
          {compareState.status === 'error' ? (
            <>
              <SoftNote iconName="alert-circle-outline" tone="blush">{compareState.message?.title || 'Something went wrong.'}</SoftNote>
              <PillButton title="Try again" onPress={() => loadCompare(compareRange)} />
            </>
          ) : null}
          {comparison ? (
            // Small phones scroll just the four cards; the rest of the page stays put.
            <ScrollView style={styles.compareList} contentContainerStyle={styles.compareListContent} showsVerticalScrollIndicator={false}>
              {comparison.rows.map((row) => (
                <CompareRow key={row.key} row={row} compact {...compareLabels(compareState.days)} />
              ))}
            </ScrollView>
          ) : null}
      </BottomSheet>
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  center: { paddingVertical: 80, alignItems: 'center', gap: 12 },
  goalTitle: { fontFamily: font.bold, fontSize: 20, color: ui.ink },
  goalHistoryTitle: { fontFamily: font.semibold, fontSize: 15, color: ui.ink },
  goalWeight: { fontFamily: font.medium, fontSize: 14, color: ui.inkSoft },
  photosButton: { width: 40, height: 40, borderRadius: 20, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line, alignItems: 'center', justifyContent: 'center' },
  centerText: { textAlign: 'center' },
  compareHead: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 10 },
  compareTitle: { flex: 1, fontFamily: font.medium, fontSize: 12, color: ui.inkSoft },
  compareToggle: { width: 180 },
  compareLoading: { paddingVertical: 40, alignItems: 'center' },
  compareList: { maxHeight: 420 },
  compareListContent: { gap: 10, paddingBottom: 4 },
  muted: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  page: { flex: 1, gap: 12, paddingBottom: 8 },
  pageCompact: { gap: 8 },
  heroLabel: { position: 'absolute', left: 12, bottom: 12, right: 60, backgroundColor: ui.card, borderRadius: 16, paddingVertical: 8, paddingHorizontal: 12, gap: 1 },
  bottomRow: { flexDirection: 'row', gap: 8 },
  bottomButton: { flex: 1, flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 5, borderRadius: 999, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card, paddingVertical: 11 },
  bottomText: { fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  kicker: { fontFamily: font.medium, fontSize: 13, color: ui.inkSoft },
  heroTitle: { fontFamily: font.bold, fontSize: 22, color: ui.ink, letterSpacing: -0.4 },
  heroTitleCompact: { fontSize: 18 },
  heroMeta: { fontFamily: font.regular, fontSize: 13, color: ui.inkSoft },
  grid: { flexDirection: 'row', flexWrap: 'wrap', gap: 10 },
  tile: { width: '48%', flexGrow: 1, backgroundColor: ui.card, borderRadius: 18, borderWidth: 1, borderColor: ui.line, padding: 11, gap: 2 },
  tileIcon: { width: 22, height: 22, borderRadius: 11, alignItems: 'center', justifyContent: 'center' },
  tileCompact: { padding: 9 },
  tileHead: { flexDirection: 'row', alignItems: 'center', gap: 6 },
  tileValue: { fontFamily: font.bold, fontSize: 22, color: ui.ink },
  tileValueCompact: { fontSize: 19 },
  tileUnit: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  card: { backgroundColor: ui.card, borderRadius: 22, borderWidth: 1, borderColor: ui.line, padding: 14, gap: 10 },
  cardCompact: { padding: 10, gap: 6 },
  tabs: { flexDirection: 'row', gap: 4 },
  tab: { flex: 1, alignItems: 'center', paddingVertical: 7, borderRadius: 999 },
  tabText: { fontFamily: font.medium, fontSize: 12, color: ui.muted },
  chart: { flexDirection: 'row', alignItems: 'flex-end', gap: 2 },
  chartDense: { gap: 0 },
  chartEmpty: { alignItems: 'center', justifyContent: 'center', paddingHorizontal: 12 },
  barCol: { flex: 1, alignItems: 'center', gap: 4 },
  barTrack: { width: '100%', maxWidth: 18, borderRadius: 9, backgroundColor: ui.line, justifyContent: 'flex-end', overflow: 'hidden' },
  barTrackEmpty: { backgroundColor: 'transparent' },
  barFill: { width: '100%', borderRadius: 9 },
  // Wider than a 30/90-day column on purpose; the date axis spaces shown labels apart.
  barLabel: { width: 36, textAlign: 'center', fontFamily: font.regular, fontSize: 10, color: ui.muted },
  barLabelLast: { fontFamily: font.bold, color: ui.ink },
});
