import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, ScrollView, StyleSheet, Text, useWindowDimensions, View } from 'react-native';
import Svg, { Circle } from 'react-native-svg';
import { getProgressAnalytics } from '../../api/progress';
import { PillButton, PillToggle, TONES } from '../../components/modern';
import { ScreenShell } from '../../components/ScreenShell';
import { CompareRow, compareLabels } from '../../components/WeekCompare';
import { BottomSheet, SoftNote, TopTitle } from '../../components/calmPage';
import { chartBars, heroLine, summaryTiles } from '../../lib/progressPageUi';
import { PROGRESS_WINDOW_OPTIONS, describeProgressState, normalizeWindowDays } from '../../lib/progressUi';
import { buildProgressVisualizations } from '../../lib/progressVisualization';
import { startTimer } from '../../lib/perf';
import { PROGRESS_PHOTOS_ROUTE } from '../../lib/progressPhotosUi';
import { goalTitle, periodRange, weightLine } from '../../lib/goalProgressUi';
import { weekComparison } from '../../lib/weekCompareUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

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
        <GoalHero analytics={analytics} compact={compact} />

        {(
          <>
            <PillToggle options={RANGE_OPTIONS} value={String(windowDays)} onChange={onChangeWindow} green />

            <View style={styles.grid}>
              {tiles.map((tile) => (
                <View key={tile.key} style={[styles.tile, { backgroundColor: TONES[tile.tone].bg }, compact && styles.tileCompact]}>
                  {/* Soft tone card with a white icon circle; the tone matches its chart tab. */}
                  <View style={styles.tileHead}>
                    <View style={styles.tileIcon}>
                      <Ionicons name={tile.icon} size={14} color={TONES[tile.tone].ink} />
                    </View>
                    <Text style={[styles.tileLabel, { color: TONES[tile.tone].ink }]} numberOfLines={1}>{tile.label}</Text>
                  </View>
                  <Text style={[styles.tileValue, compact && styles.tileValueCompact]} numberOfLines={1}>
                    {tile.value} {tile.unit ? <Text style={styles.tileUnit}>{tile.unit}</Text> : null}
                  </Text>
                  {compact ? null : <Text style={styles.tileMeta} numberOfLines={1}>{tile.meta}</Text>}
                </View>
              ))}
            </View>

            <View style={[styles.card, compact && styles.cardCompact]}>
              <View style={styles.cardHead}>
                <View style={[styles.cardHeadIcon, { backgroundColor: TONES[tab.tone].bg }]}>
                  <Ionicons name="trending-up-outline" size={14} color={TONES[tab.tone].ink} />
                </View>
                <Text style={styles.cardHeadTitle}>Trends</Text>
                <Text style={styles.cardHeadMeta}>Last {windowDays} days</Text>
              </View>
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
                      <View style={[styles.barTrack, { backgroundColor: TONES[tab.tone].bg, height: chartHeight }, bar.empty && styles.barTrackEmpty]}>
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
                <View style={[styles.chartEmpty, { height: chartHeight + 20, backgroundColor: `${TONES[tab.tone].bg}99` }]}>
                  <Ionicons name="leaf-outline" size={16} color={TONES[tab.tone].ink} />
                  <Text style={[styles.muted, styles.centerText]}>{series?.message || 'Nothing recorded in this window yet.'}</Text>
                </View>
              )}
            </View>
            <View style={styles.bottomRow}>
              <Pressable accessibilityRole="button" onPress={() => setPanel('compare')} style={({ pressed }) => [styles.bottomButton, { backgroundColor: TONES.lavender.bg }, pressed && { opacity: 0.7 }]}>
                <View style={styles.bottomIcon}>
                  <Ionicons name="git-compare-outline" size={14} color={TONES.lavender.ink} />
                </View>
                <Text style={[styles.bottomText, { color: TONES.lavender.ink }]}>Compare</Text>
              </Pressable>
              {/* FR-081: progress toward the current goal and earlier goals. */}
              <Pressable accessibilityRole="button" onPress={() => setPanel(GOAL_PANEL.value)} style={({ pressed }) => [styles.bottomButton, { backgroundColor: TONES.sage.bg }, pressed && { opacity: 0.7 }]}>
                <View style={styles.bottomIcon}>
                  <Ionicons name="flag-outline" size={14} color={TONES.sage.ink} />
                </View>
                <Text style={[styles.bottomText, { color: TONES.sage.ink }]}>{GOAL_PANEL.label}</Text>
              </Pressable>
              <Pressable
                accessibilityRole="button"
                onPress={() => router.push(`/progress/details?days=${windowDays}`)}
                style={({ pressed }) => [styles.bottomButton, { backgroundColor: TONES.blush.bg }, pressed && { opacity: 0.7 }]}
              >
                <View style={styles.bottomIcon}>
                  <Ionicons name="stats-chart-outline" size={14} color={TONES.blush.ink} />
                </View>
                <Text style={[styles.bottomText, { color: TONES.blush.ink }]}>Details</Text>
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

// Goal card: layered pastel shapes, the goal, its weight line and a ring for the real share of meals done.
// No goal percentage is invented: the ring shows meal completion only when the server reports it.
function GoalHero({ analytics, compact }) {
  const current = analytics.goalProgress?.current;
  const rate = analytics.basic?.mealAdherence?.completionRatePercent;
  const percent = rate == null ? null : Math.max(0, Math.min(100, Math.round(Number(rate))));
  const size = compact ? 64 : 78;
  const stroke = 7;
  const radius = (size - stroke) / 2;
  const circumference = 2 * Math.PI * radius;
  const meta = current ? weightLine(current) : heroLine(analytics);
  return (
    <View
      style={[styles.hero, compact && styles.heroCompact]}
      accessible
      accessibilityLabel={`${analytics.goalLabel || 'No goal set yet'}. ${meta}.${percent == null ? '' : ` ${percent}% of meals done.`}`}
    >
      <View style={[styles.blob, styles.blobLavender]} />
      <View style={[styles.blob, styles.blobBlush]} />
      <View style={[styles.blob, styles.blobWhite]} />
      <View style={styles.heroText}>
        <View style={styles.heroKicker}>
          <Ionicons name="flag" size={11} color={ui.sageInk} />
          <Text style={styles.heroKickerText}>{analytics.goalLabel ? 'Your goal' : 'No goal set yet'}</Text>
        </View>
        <Text style={[styles.heroTitle, compact && styles.heroTitleCompact]} numberOfLines={1}>
          {analytics.goalLabel || 'Set a goal on your profile'}
        </Text>
        <Text style={styles.heroMeta} numberOfLines={2}>{meta}</Text>
        {current && !compact ? <Text style={styles.heroPeriod} numberOfLines={1}>{periodRange(current)}</Text> : null}
      </View>
      <View style={styles.ringWrap}>
        <View style={{ width: size, height: size, alignItems: 'center', justifyContent: 'center' }}>
          <Svg width={size} height={size} style={StyleSheet.absoluteFill}>
            <Circle cx={size / 2} cy={size / 2} r={radius} stroke={ui.card} strokeWidth={stroke} fill="none" />
            {percent ? (
              <Circle
                cx={size / 2}
                cy={size / 2}
                r={radius}
                stroke={ui.sageInk}
                strokeWidth={stroke}
                fill="none"
                strokeLinecap="round"
                strokeDasharray={`${(circumference * percent) / 100} ${circumference}`}
                transform={`rotate(-90 ${size / 2} ${size / 2})`}
              />
            ) : null}
          </Svg>
          {percent == null ? (
            <Ionicons name="leaf" size={20} color={ui.sageInk} />
          ) : (
            <Text style={[styles.ringValue, compact && styles.ringValueCompact]}>{percent}%</Text>
          )}
        </View>
        <Text style={styles.ringLabel}>{percent == null ? 'track meals' : 'meals done'}</Text>
      </View>
    </View>
  );
}

const styles = StyleSheet.create({
  hero: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
    padding: 16,
    minHeight: 124,
    borderRadius: 26,
    backgroundColor: ui.sage,
    overflow: 'hidden',
  },
  heroCompact: { minHeight: 100, padding: 12 },
  blob: { position: 'absolute', borderRadius: 999 },
  blobLavender: { width: 150, height: 150, right: -46, top: -60, backgroundColor: ui.lavender, opacity: 0.85 },
  blobBlush: { width: 90, height: 90, right: 70, bottom: -52, backgroundColor: ui.blush, opacity: 0.9 },
  blobWhite: { width: 54, height: 54, left: -18, top: -20, backgroundColor: ui.card, opacity: 0.45 },
  heroText: { flex: 1, minWidth: 0, gap: 3 },
  heroKicker: {
    alignSelf: 'flex-start',
    flexDirection: 'row',
    alignItems: 'center',
    gap: 4,
    paddingVertical: 3,
    paddingHorizontal: 8,
    borderRadius: 10,
    backgroundColor: ui.card,
  },
  heroKickerText: { fontFamily: font.semibold, fontSize: 11, color: ui.sageInk },
  heroPeriod: { fontFamily: font.regular, fontSize: 11, color: ui.inkSoft, opacity: 0.85 },
  ringWrap: { alignItems: 'center', gap: 3 },
  ringValue: { fontFamily: font.bold, fontSize: 17, color: ui.sageInk },
  ringValueCompact: { fontSize: 15 },
  ringLabel: { fontFamily: font.medium, fontSize: 10, color: ui.sageInk },
  tileLabel: { flexShrink: 1, fontFamily: font.semibold, fontSize: 12 },
  tileMeta: { fontFamily: font.regular, fontSize: 11, color: ui.inkSoft },
  cardHead: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  cardHeadIcon: { width: 26, height: 26, borderRadius: 13, alignItems: 'center', justifyContent: 'center' },
  cardHeadTitle: { flex: 1, fontFamily: font.bold, fontSize: 15, color: ui.ink },
  cardHeadMeta: { fontFamily: font.medium, fontSize: 11, color: ui.muted },
  bottomIcon: { width: 22, height: 22, borderRadius: 11, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.card },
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
  bottomRow: { flexDirection: 'row', gap: 8 },
  bottomButton: { flex: 1, flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 6, borderRadius: 999, paddingVertical: 9, paddingHorizontal: 6 },
  bottomText: { fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  kicker: { fontFamily: font.medium, fontSize: 13, color: ui.inkSoft },
  heroTitle: { fontFamily: font.bold, fontSize: 22, color: ui.ink, letterSpacing: -0.4 },
  heroTitleCompact: { fontSize: 18 },
  heroMeta: { fontFamily: font.regular, fontSize: 13, color: ui.inkSoft },
  grid: { flexDirection: 'row', flexWrap: 'wrap', gap: 10 },
  tile: { width: '48%', flexGrow: 1, borderRadius: 20, padding: 12, gap: 3 },
  tileIcon: { width: 24, height: 24, borderRadius: 12, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.card },
  tileCompact: { padding: 9 },
  tileHead: { flexDirection: 'row', alignItems: 'center', gap: 6 },
  tileValue: { fontFamily: font.bold, fontSize: 22, color: ui.ink },
  tileValueCompact: { fontSize: 19 },
  tileUnit: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  card: { backgroundColor: ui.card, borderRadius: 24, borderWidth: 1, borderColor: ui.line, padding: 14, gap: 10, shadowColor: ui.ink, shadowOpacity: 0.06, shadowRadius: 10, shadowOffset: { width: 0, height: 3 }, elevation: 1 },
  cardCompact: { padding: 10, gap: 6 },
  tabs: { flexDirection: 'row', gap: 4, padding: 3, borderRadius: 999, backgroundColor: ui.line },
  tab: { flex: 1, alignItems: 'center', paddingVertical: 6, borderRadius: 999 },
  tabText: { fontFamily: font.medium, fontSize: 12, color: ui.muted },
  chart: { flexDirection: 'row', alignItems: 'flex-end', gap: 2 },
  chartDense: { gap: 0 },
  chartEmpty: { alignItems: 'center', justifyContent: 'center', gap: 4, paddingHorizontal: 12, borderRadius: 16 },
  barCol: { flex: 1, alignItems: 'center', gap: 4 },
  barTrack: { width: '100%', maxWidth: 18, borderRadius: 9, backgroundColor: ui.line, justifyContent: 'flex-end', overflow: 'hidden' },
  barTrackEmpty: { backgroundColor: 'transparent' },
  barFill: { width: '100%', borderRadius: 9 },
  // Wider than a 30/90-day column on purpose; the date axis spaces shown labels apart.
  barLabel: { width: 36, textAlign: 'center', fontFamily: font.regular, fontSize: 10, color: ui.muted },
  barLabelLast: { fontFamily: font.bold, color: ui.ink },
});
