import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useMemo, useRef, useState } from 'react';
import { ActivityIndicator, Image, Modal, Pressable, ScrollView, StyleSheet, Text, useWindowDimensions, View } from 'react-native';
import { getProgressAnalytics } from '../../api/progress';
import { PillButton, PillToggle, TONES } from '../../components/modern';
import {
  AdherenceStackChart,
  BarHistoryChart,
  WaterHistoryChart,
  WeightTrendChart,
} from '../../components/ProgressCharts';
import { ScreenShell } from '../../components/ScreenShell';
import { MessageBox } from '../../components/ui';
import { chartBars, heroLine, summaryTiles } from '../../lib/progressPageUi';
import {
  PROGRESS_WINDOW_OPTIONS,
  describeProgressState,
  formatKg,
  formatMl,
  formatPercent,
  formatShortDateTime,
  isArabicText,
  normalizeWindowDays,
  weightBarWidths,
} from '../../lib/progressUi';
import { buildProgressVisualizations } from '../../lib/progressVisualization';
import { startTimer } from '../../lib/perf';
import { clearSession, loadSession } from '../../session';
import { calmColors as colors, font, ui } from '../../theme';

const HERO_PHOTO = require('../../../assets/images/progress/hero.jpg');

// One chart at a time; each tab has its own soft color.
const CHART_TABS = [
  { value: 'weight', label: 'Weight', tone: 'sage', relative: true },
  { value: 'calories', label: 'Calories', tone: 'blush' },
  { value: 'water', label: 'Water', tone: 'mist' },
  { value: 'steps', label: 'Steps', tone: 'sand' },
];

const RANGE_OPTIONS = PROGRESS_WINDOW_OPTIONS.map((option) => ({ value: String(option.value), label: option.label }));

export default function ProgressAnalyticsScreen() {
  const { height } = useWindowDimensions();
  const compact = height < 720;
  const [state, setState] = useState({ status: 'loading' });
  const [windowDays, setWindowDays] = useState(7);
  const [chartTab, setChartTab] = useState('weight');
  const [detailsOpen, setDetailsOpen] = useState(false);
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
      <ScreenShell variant="modern" title="Progress" onBack={back} disableContentScroll>
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} />
          <Text style={styles.muted}>Loading progress…</Text>
        </View>
      </ScreenShell>
    );
  }

  if (view === 'error') {
    return (
      <ScreenShell variant="modern" title="Progress" onBack={back} disableContentScroll>
        <View style={styles.page}>
          <MessageBox {...(state.message || { title: 'Something went wrong.' })} />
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
  const chartHeight = compact ? 52 : 96;

  return (
    <ScreenShell variant="modern" title="Progress" onBack={back} disableContentScroll>
      <View style={[styles.page, compact && styles.pageCompact]}>
        <View style={[styles.hero, compact && styles.heroCompact]}>
          <View style={styles.heroText}>
            <Text style={styles.kicker}>{analytics.goalLabel ? 'Your goal' : 'No goal set yet'}</Text>
            <Text style={[styles.heroTitle, compact && styles.heroTitleCompact]} numberOfLines={2}>
              {analytics.goalLabel || 'Set a goal on your profile'}
            </Text>
            <Text style={styles.heroMeta} numberOfLines={2}>{heroLine(analytics)}</Text>
          </View>
          <Image source={HERO_PHOTO} style={[styles.heroPhoto, compact && styles.heroPhotoCompact]} accessibilityIgnoresInvertColors />
        </View>

        <PillToggle options={RANGE_OPTIONS} value={String(windowDays)} onChange={onChangeWindow} green />

        <View style={styles.grid}>
          {tiles.map((tile) => (
            <View key={tile.key} style={[styles.tile, { backgroundColor: TONES[tile.tone].bg }, compact && styles.tileCompact]}>
              <View style={styles.tileHead}>
                <Ionicons name={tile.icon} size={15} color={TONES[tile.tone].ink} />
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

        <Pressable accessibilityRole="button" onPress={() => setDetailsOpen(true)} hitSlop={8} style={styles.detailsLink}>
          <Text style={styles.detailsText}>See all details</Text>
          <Ionicons name="chevron-forward" size={15} color={ui.sageInk} />
        </Pressable>

        {analytics.upgradePrompt ? (
          <Text style={[styles.muted, styles.centerText]} numberOfLines={2}>{analytics.upgradePrompt}</Text>
        ) : null}

        <View style={styles.spacer} />
        <View style={styles.linkRow}>
          <LinkPill icon="body-outline" title="Body scans" onPress={() => router.push('/assessment')} compact={compact} />
          <LinkPill icon="git-compare-outline" title="Compare" onPress={() => router.push('/comparison')} compact={compact} />
        </View>
      </View>

      <Modal visible={detailsOpen} transparent animationType="slide" onRequestClose={() => setDetailsOpen(false)}>
        <View style={styles.sheetWrap}>
          <Pressable style={styles.sheetBackdrop} onPress={() => setDetailsOpen(false)} accessibilityLabel="Close" />
          <View style={styles.sheet} accessibilityViewIsModal>
            <View style={styles.sheetHandle} />
            <Text style={styles.sheetTitle}>All details</Text>
            <ScrollView style={styles.sheetScroll} contentContainerStyle={styles.sheetContent} showsVerticalScrollIndicator={false}>
              <ProgressDetails analytics={analytics} viz={viz} onNavigate={(href) => { setDetailsOpen(false); router.push(href); }} />
            </ScrollView>
          </View>
        </View>
      </Modal>
    </ScreenShell>
  );
}

// Everything the progress API returns, for people who want the full picture.
// Charts use recorded values in the selected window only; missing categories stay empty.
function ProgressDetails({ analytics, viz, onNavigate }) {
  const basic = analytics.basic;
  const tracking = analytics.tracking;
  const detailed = analytics.detailed;
  const bars = weightBarWidths(tracking?.weightHistory ?? []);
  const meals = tracking.mealAdherence;

  return (
    <>
      <Text style={styles.muted}>
        {analytics.windowStart} → {analytics.windowEnd} · {analytics.windowDays} days
      </Text>

      <Section title="Visualizations">
        <Text style={styles.muted}>Charts use recorded values only. Missing days stay empty.</Text>
      </Section>
      {viz ? (
        <>
          <WeightTrendChart state={viz.weight} formatValue={(value) => formatKg(value) || `${value} kg`} />
          {viz.measurements.map((series) => (
            <BarHistoryChart
              key={series.measurementName || 'measurements-empty'}
              title={series.measurementName ? `${series.measurementName} (cm)` : 'Body measurements'}
              subtitle="Each measurement uses its own scale"
              state={series}
              accent={colors.peach}
              formatValue={(value) => `${value} cm`}
            />
          ))}
          <BarHistoryChart
            title="Daily steps"
            subtitle="Phone step days only — workouts are separate"
            state={viz.steps}
            accent={colors.green}
            formatValue={(value) => `${Math.round(value)} steps`}
          />
          <BarHistoryChart
            title="Workouts by day"
            subtitle="Manual workout counts"
            state={viz.workouts}
            accent={colors.lavender}
            formatValue={(value) => `${value} workout${value === 1 ? '' : 's'}`}
          />
          <AdherenceStackChart state={viz.adherence} />
          <BarHistoryChart
            title="Daily calories"
            subtitle="Completed or confirmed intake only"
            state={viz.calories}
            accent={colors.focus}
            formatValue={(value) => `${value} kcal`}
          />
          {viz.macros.map((macro) => (
            <BarHistoryChart
              key={macro.macroKey}
              title={`Daily ${macro.title.toLowerCase()}`}
              subtitle={`Recorded ${macro.title.toLowerCase()} totals (${macro.unit})`}
              state={macro}
              accent={macro.macroKey === 'proteinG' ? colors.green : macro.macroKey === 'carbsG' ? colors.peach : colors.pink}
              formatValue={(value) => `${value} ${macro.unit}`}
            />
          ))}
          <WaterHistoryChart state={viz.water} formatValue={(value) => formatMl(value) || `${value} ml`} />
        </>
      ) : null}

      <Section title="Weight and body measurements">
        {bars.length === 0 ? (
          <Text style={styles.muted}>No recorded progress weights.</Text>
        ) : (
          bars.map((bar) => (
            <View key={`${bar.recordedOn}-${bar.weightKg}`} style={styles.hBarRow}>
              <Text style={styles.hBarLabel}>{bar.recordedOn}</Text>
              <View style={styles.hBarTrack}>
                <View style={[styles.hBarFill, { width: `${bar.widthPercent}%` }]} />
              </View>
              <Text style={styles.hBarValue}>{formatKg(bar.weightKg)}</Text>
            </View>
          ))
        )}
        {tracking.measurements.slice(0, 12).map((item) => (
          <Text key={`${item.recordedOn}-${item.measurementName}`} style={styles.muted}>
            {item.recordedOn}: {item.measurementName} {item.valueCm} cm
          </Text>
        ))}
      </Section>

      <Section title="Body assessment history">
        {tracking.bodyAssessments.length === 0 ? (
          <Text style={styles.muted}>No body assessments in this window. Photos stay private in AI Assessment.</Text>
        ) : (
          tracking.bodyAssessments.map((item) => (
            <View key={item.bodyAssessmentId} style={styles.detailItem}>
              <Text style={styles.detailStrong}>{formatShortDateTime(item.createdAt) || 'Assessment'}</Text>
              <Text style={styles.muted}>
                {item.hasBodyPhotos ? `${item.photoCount} photo(s)` : 'No photos kept'}
                {item.isSimulated ? ' · simulated AI' : ''}
              </Text>
              {item.estimateSummary ? (
                <Text style={[styles.muted, isArabicText(item.estimateSummary) ? styles.rtl : null]} numberOfLines={3}>
                  {item.estimateSummary}
                </Text>
              ) : null}
            </View>
          ))
        )}
      </Section>

      <Section title="Nutrition assessments">
        {tracking.nutritionAssessments.length === 0 ? (
          <Text style={styles.muted}>No nutrition assessments in this window.</Text>
        ) : (
          tracking.nutritionAssessments.map((item) => (
            <Text key={item.assessmentId} style={styles.muted}>
              {formatShortDateTime(item.assessedAt) || 'Assessment'}
              {item.estimatedBmi != null ? ` · BMI ${item.estimatedBmi}` : ''}
              {item.calorieTarget != null ? ` · ${item.calorieTarget} kcal` : ''}
              {item.nutritionalDirection ? ` · ${item.nutritionalDirection}` : ''}
            </Text>
          ))
        )}
      </Section>

      <Section title="Meal adherence">
        <Text style={styles.detailStrong}>
          {meals.completedSlots} done · {meals.skippedSlots} skipped · {meals.plannedSlots} planned
          {meals.completionRatePercent != null ? ` (${formatPercent(meals.completionRatePercent)})` : ''}
        </Text>
        {tracking.mealAdherenceByDay.map((day) => (
          <Text key={day.planDate} style={styles.muted}>
            {day.planDate}: {day.completedSlots} done · {day.skippedSlots} skipped · {day.plannedSlots} planned
          </Text>
        ))}
      </Section>

      <Section title="Nutrition intake">
        {tracking.nutrition.foodLogCount === 0 ? (
          <Text style={styles.muted}>No countable food intake in this window.</Text>
        ) : (
          <>
            <Text style={styles.detailStrong}>
              Average a day: {tracking.nutrition.averageCalories ?? '—'} kcal · P {tracking.nutrition.averageProteinG ?? '—'} g · C{' '}
              {tracking.nutrition.averageCarbsG ?? '—'} g · F {tracking.nutrition.averageFatG ?? '—'} g
            </Text>
            <Text style={styles.muted}>
              {tracking.nutrition.foodLogCount} food log(s) across {tracking.nutrition.daysWithLogs} day(s)
            </Text>
          </>
        )}
        {tracking.nutrition.hasIncompleteNutritionData ? (
          <Text style={styles.muted}>Some nutrition fields are missing from logged meals.</Text>
        ) : null}
      </Section>

      <Section title="Water intake">
        {tracking.water.isEmpty ? (
          <Text style={styles.muted}>No completed water intake in this window.</Text>
        ) : (
          <Text style={styles.detailStrong}>
            Total {formatMl(tracking.water.totalMl) || '0 ml'} · average {formatMl(tracking.water.averageMl) || '—'} a day
          </Text>
        )}
        <Text style={styles.muted}>Your target: {formatMl(tracking.water.waterTargetMl) || 'not set'}</Text>
      </Section>

      <Section title="Activity and workouts">
        <Text style={styles.muted}>
          {tracking.activity.stepDayCount} step day(s) · {tracking.activity.totalSteps} steps · {tracking.activity.workoutCount} workout(s)
        </Text>
      </Section>

      {detailed?.goalProgress?.interpretation ? (
        <Section title="Goal progress">
          <Text style={[styles.muted, isArabicText(detailed.goalProgress.interpretation) ? styles.rtl : null]}>
            {detailed.goalProgress.interpretation}
          </Text>
        </Section>
      ) : null}

      {[...(basic.notes || []), ...(tracking.notes || []), ...(analytics.notes || [])].map((note) => (
        <Text key={note} style={styles.muted}>{note}</Text>
      ))}

      <View style={styles.linkRow}>
        <LinkPill icon="walk-outline" title="Activity" onPress={() => onNavigate('/activity-tracking')} />
        <LinkPill icon="barbell-outline" title="Workouts" onPress={() => onNavigate('/workout-tracking')} />
      </View>
      <LinkPill icon="restaurant-outline" title="Meal plan" onPress={() => onNavigate('/plan')} />
    </>
  );
}

function Section({ title, children }) {
  return (
    <View style={styles.section}>
      <Text style={styles.sectionTitle}>{title}</Text>
      {children}
    </View>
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
  centerText: { textAlign: 'center' },
  muted: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  page: { flex: 1, gap: 12, paddingBottom: 8 },
  pageCompact: { gap: 8 },
  hero: { flexDirection: 'row', alignItems: 'center', backgroundColor: ui.sage, borderRadius: 26, paddingVertical: 14, paddingHorizontal: 18, gap: 12 },
  heroCompact: { paddingVertical: 10 },
  heroText: { flex: 1, gap: 2 },
  kicker: { fontFamily: font.medium, fontSize: 13, color: ui.inkSoft },
  heroTitle: { fontFamily: font.bold, fontSize: 22, color: ui.ink, letterSpacing: -0.4 },
  heroTitleCompact: { fontSize: 18 },
  heroMeta: { fontFamily: font.regular, fontSize: 13, color: ui.inkSoft },
  heroPhoto: { width: 76, height: 76, borderRadius: 38 },
  heroPhotoCompact: { width: 60, height: 60, borderRadius: 30 },
  grid: { flexDirection: 'row', flexWrap: 'wrap', gap: 10 },
  tile: { width: '48%', flexGrow: 1, borderRadius: 20, padding: 12, gap: 2 },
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
  detailsLink: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 2 },
  detailsText: { fontFamily: font.semibold, fontSize: 13, color: ui.sageInk },
  sheetWrap: { flex: 1, justifyContent: 'flex-end' },
  sheetBackdrop: { position: 'absolute', top: 0, right: 0, bottom: 0, left: 0, backgroundColor: 'rgba(27,31,29,0.3)' },
  sheet: {
    gap: 10,
    backgroundColor: ui.page,
    borderTopLeftRadius: 24,
    borderTopRightRadius: 24,
    paddingHorizontal: 16,
    paddingTop: 8,
    paddingBottom: 20,
    height: '90%',
  },
  sheetHandle: { alignSelf: 'center', width: 36, height: 4, borderRadius: 2, backgroundColor: ui.lineStrong, marginBottom: 4 },
  sheetTitle: { fontFamily: font.bold, fontSize: 20, color: ui.ink },
  sheetScroll: { flex: 1 },
  sheetContent: { gap: 12, paddingBottom: 16 },
  section: { backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, padding: 14, gap: 6 },
  sectionTitle: { fontFamily: font.bold, fontSize: 15, color: ui.ink },
  detailItem: { gap: 2, paddingTop: 6, borderTopWidth: 1, borderTopColor: ui.line },
  detailStrong: { fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  rtl: { textAlign: 'right', writingDirection: 'rtl' },
  hBarRow: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  hBarLabel: { width: 84, fontFamily: font.regular, fontSize: 11, color: ui.muted },
  hBarTrack: { flex: 1, height: 8, borderRadius: 4, backgroundColor: ui.line, overflow: 'hidden' },
  hBarFill: { height: '100%', backgroundColor: TONES.sage.ink },
  hBarValue: { width: 56, fontFamily: font.semibold, fontSize: 11, color: ui.ink, textAlign: 'right' },
  linkText: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
});
