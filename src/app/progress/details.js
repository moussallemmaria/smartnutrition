import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { ActivityIndicator, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import { getProgressAnalytics } from '../../api/progress';
import { FilterChips, SoftNote, TopTitle } from '../../components/calmPage';
import { IconBadge, PillButton, TONES } from '../../components/modern';
import {
  AdherenceStackChart,
  BarHistoryChart,
  WaterHistoryChart,
  WeightTrendChart,
} from '../../components/ProgressCharts';
import { ScreenShell } from '../../components/ScreenShell';
import {
  formatKg,
  formatMl,
  formatPercent,
  formatShortDateTime,
  isArabicText,
  normalizeWindowDays,
} from '../../lib/progressUi';
import { buildProgressVisualizations } from '../../lib/progressVisualization';
import { clearSession, loadSession } from '../../session';
import { calmColors as colors, font, ui } from '../../theme';

// Progress details (FR-049/FR-050): every chart and section of the progress API, on its own
// page so the main Progress page stays one screen. Opened from "See all details" on Progress.
export default function ProgressDetailsScreen() {
  const params = useLocalSearchParams();
  const days = normalizeWindowDays(params.days);
  const [state, setState] = useState({ status: 'loading' });

  const load = useCallback(async () => {
    setState({ status: 'loading' });
    const session = await loadSession();
    if (!session) {
      await clearSession();
      router.replace('/sign-in?expired=1');
      return;
    }
    const result = await getProgressAnalytics(session.accessToken, { days });
    if (result.unauthorized) {
      await clearSession();
      router.replace('/sign-in?expired=1');
      return;
    }
    if (!result.ok) {
      setState({ status: 'error', message: result });
      return;
    }
    setState({ status: 'ready', analytics: result.analytics });
  }, [days]);

  useEffect(() => {
    load();
  }, [load]);

  const viz = useMemo(
    () => (state.analytics ? buildProgressVisualizations(state.analytics) : null),
    [state.analytics],
  );
  const back = () => (router.canGoBack() ? router.back() : router.replace('/progress'));

  return (
    <ScreenShell variant="modern" topTitle={<TopTitle>Progress details</TopTitle>} onBack={back}>
      {state.status === 'loading' ? (
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} />
          <Text style={styles.muted}>Loading details…</Text>
        </View>
      ) : null}
      {state.status === 'error' ? (
        <View style={styles.page}>
          <SoftNote iconName="alert-circle-outline" tone="blush">
            {state.message?.title || 'Something went wrong.'}
          </SoftNote>
          <PillButton title="Try again" onPress={load} />
        </View>
      ) : null}
      {state.status === 'ready' ? (
        <View style={styles.page}>
          <ProgressDetails analytics={state.analytics} viz={viz} onNavigate={(href) => router.push(href)} />
        </View>
      ) : null}
    </ScreenShell>
  );
}

const DETAIL_TABS = [
  { value: 'body', label: 'Body' },
  { value: 'meals', label: 'Meals' },
  { value: 'food', label: 'Food' },
  { value: 'water', label: 'Water' },
  { value: 'activity', label: 'Activity' },
];

// "2026-12-17" -> "Dec 17". Falls back to the raw text.
function shortDate(value) {
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(String(value ?? ''));
  if (!match) return value || '';
  const months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
  return `${months[Number(match[2]) - 1]} ${Number(match[3])}`;
}

// Everything the progress API returns, one group at a time (2026-12-23 redesign).
// Visualizations use recorded values in the selected window only; missing categories stay empty.
function ProgressDetails({ analytics, viz, onNavigate }) {
  const [tab, setTab] = useState('body');
  const basic = analytics.basic;
  const tracking = analytics.tracking;
  const detailed = analytics.detailed;
  const meals = tracking.mealAdherence;
  const nutrition = tracking.nutrition;
  const water = tracking.water;
  const activity = tracking.activity;
  const latestWeight = tracking.weightHistory?.length ? tracking.weightHistory[tracking.weightHistory.length - 1].weightKg : basic.latestWeightKg;
  const notes = [...(basic.notes || []), ...(tracking.notes || []), ...(analytics.notes || [])];

  return (
    <>
      <View style={styles.rangePill}>
        <Ionicons name="calendar-outline" size={14} color={ui.sageInk} />
        <Text style={styles.range}>
          {shortDate(analytics.windowStart)} – {shortDate(analytics.windowEnd)} · {analytics.windowDays} days
        </Text>
      </View>
      <FilterChips options={DETAIL_TABS} value={tab} onChange={setTab} />

      {tab === 'body' ? (
        <>
          <Summary iconName="scale-outline" tone="sage" label="Latest weight" value={formatKg(latestWeight) || '—'} />
          {viz ? <WeightTrendChart state={viz.weight} formatValue={(value) => formatKg(value) || `${value} kg`} /> : null}
          {viz
            ? viz.measurements.map((series) => (
                <BarHistoryChart
                  key={series.measurementName || 'measurements-empty'}
                  title={series.measurementName ? `${series.measurementName} (cm)` : 'Body measurements'}
                  subtitle="Each measurement uses its own scale"
                  state={series}
                  accent={colors.peach}
                  formatValue={(value) => `${value} cm`}
                />
              ))
            : null}
          <Section title="Body assessment history" iconName="scan-outline" tone="lavender" count={tracking.bodyAssessments.length}>
            {tracking.bodyAssessments.length === 0 ? (
              <EmptyLine tone="lavender">No body scans in this period.</EmptyLine>
            ) : (
              tracking.bodyAssessments.map((item, index) => (
                <TimelineItem key={item.bodyAssessmentId} tone="lavender" last={index === tracking.bodyAssessments.length - 1}>
                  <Text style={styles.detailStrong}>{formatShortDateTime(item.createdAt) || 'Body scan'}</Text>
                  {item.estimateSummary ? (
                    <Text style={[styles.detailBody, isArabicText(item.estimateSummary) ? styles.rtl : null]} numberOfLines={3}>
                      {item.estimateSummary}
                    </Text>
                  ) : null}
                </TimelineItem>
              ))
            )}
          </Section>
          <Section title="Nutrition assessments" iconName="nutrition-outline" tone="sand" count={tracking.nutritionAssessments.length}>
            {tracking.nutritionAssessments.length === 0 ? (
              <EmptyLine tone="sand">No new assessments in this period.</EmptyLine>
            ) : (
              tracking.nutritionAssessments.map((item, index) => (
                <TimelineItem key={item.assessmentId} tone="sand" last={index === tracking.nutritionAssessments.length - 1}>
                  <Text style={styles.detailStrong}>{formatShortDateTime(item.assessedAt) || 'Assessment'}</Text>
                  {item.estimatedBmi != null || item.calorieTarget != null ? (
                    <View style={styles.chips}>
                      {item.estimatedBmi != null ? <Chip tone="sand">{`BMI ${item.estimatedBmi}`}</Chip> : null}
                      {item.calorieTarget != null ? <Chip tone="blush">{`${item.calorieTarget} kcal`}</Chip> : null}
                    </View>
                  ) : null}
                </TimelineItem>
              ))
            )}
          </Section>
          {detailed?.goalProgress?.interpretation ? (
            <Section title="Goal progress" iconName="flag-outline" tone="sage">
              <Text style={[styles.muted, isArabicText(detailed.goalProgress.interpretation) ? styles.rtl : null]}>
                {detailed.goalProgress.interpretation}
              </Text>
            </Section>
          ) : null}
        </>
      ) : null}

      {tab === 'meals' ? (
        <>
          <Summary
            iconName="restaurant-outline"
            tone="sand"
            label="Meal adherence"
            value={meals.completionRatePercent != null ? formatPercent(meals.completionRatePercent) : '—'}
            detail={`${meals.completedSlots} done · ${meals.skippedSlots} skipped · ${meals.plannedSlots} planned`}
          />
          {viz ? <AdherenceStackChart state={viz.adherence} /> : null}
          <LinkRow iconName="restaurant-outline" title="Open my meal plan" onPress={() => onNavigate('/plan')} />
        </>
      ) : null}

      {tab === 'food' ? (
        <>
          <Summary
            iconName="flame-outline"
            tone="blush"
            label="Nutrition intake · a day"
            value={nutrition.foodLogCount === 0 || nutrition.averageCalories == null ? '—' : `${nutrition.averageCalories} kcal`}
            detail={
              nutrition.foodLogCount === 0
                ? 'No food logged in this period.'
                : `Protein ${nutrition.averageProteinG ?? '—'} g · Carbs ${nutrition.averageCarbsG ?? '—'} g · Fat ${nutrition.averageFatG ?? '—'} g`
            }
          />
          {nutrition.hasIncompleteNutritionData ? (
            <Text style={styles.muted}>Some logged meals are missing nutrition values.</Text>
          ) : null}
          {viz ? (
            <>
              <BarHistoryChart
                title="Daily calories"
                subtitle="Meals you ate or confirmed"
                state={viz.calories}
                accent={colors.focus}
                formatValue={(value) => `${value} kcal`}
              />
              {viz.macros.map((macro) => (
                <BarHistoryChart
                  key={macro.macroKey}
                  title={`Daily ${macro.title.toLowerCase()}`}
                  subtitle={`In ${macro.unit}`}
                  state={macro}
                  accent={macro.macroKey === 'proteinG' ? colors.green : macro.macroKey === 'carbsG' ? colors.peach : colors.pink}
                  formatValue={(value) => `${value} ${macro.unit}`}
                />
              ))}
            </>
          ) : null}
        </>
      ) : null}

      {tab === 'water' ? (
        <>
          <Summary
            iconName="water-outline"
            tone="mist"
            label="Water intake · a day"
            value={water.isEmpty ? '—' : formatMl(water.averageMl) || '—'}
            detail={water.isEmpty ? 'No water logged in this period.' : `Target ${formatMl(water.waterTargetMl) || 'not set'} · total ${formatMl(water.totalMl) || '0 ml'}`}
          />
          {viz ? <WaterHistoryChart state={viz.water} formatValue={(value) => formatMl(value) || `${value} ml`} /> : null}
        </>
      ) : null}

      {tab === 'activity' ? (
        <>
          <Summary
            iconName="walk-outline"
            tone="lavender"
            label="Activity and workouts"
            value={`${activity.totalSteps ?? 0} steps`}
            detail={`${activity.stepDayCount ?? 0} step day${activity.stepDayCount === 1 ? '' : 's'} · ${activity.workoutCount ?? 0} workout${activity.workoutCount === 1 ? '' : 's'}`}
          />
          {viz ? (
            <>
              <BarHistoryChart
                title="Daily steps"
                subtitle="Steps from your phone"
                state={viz.steps}
                accent={colors.green}
                formatValue={(value) => `${Math.round(value)} steps`}
              />
              <BarHistoryChart
                title="Workouts by day"
                subtitle="Workouts you logged"
                state={viz.workouts}
                accent={colors.lavender}
                formatValue={(value) => `${value} workout${value === 1 ? '' : 's'}`}
              />
            </>
          ) : null}
          <LinkRow iconName="walk-outline" title="Open Activity" onPress={() => onNavigate('/activity-tracking')} />
          <LinkRow iconName="barbell-outline" title="Open Workouts" onPress={() => onNavigate('/workout-tracking')} />
        </>
      ) : null}

      {notes.length ? (
        <View style={styles.notes}>
          {notes.map((note) => (
            <View key={note} style={styles.noteRow}>
              <Ionicons name="information-circle-outline" size={15} color={TONES.mist.ink} />
              <Text style={[styles.noteText, styles.grow]}>{note}</Text>
            </View>
          ))}
        </View>
      ) : null}
    </>
  );
}

// Big number card at the top of each tab: colored icon, label, value, one line of detail.
function Summary({ iconName, tone, label, value, detail }) {
  const colorsFor = TONES[tone] ?? TONES.sage;
  return (
    <View style={[styles.summary, { backgroundColor: colorsFor.bg }]}>
      <View style={[styles.blob, { backgroundColor: ui.card }]} />
      <View style={styles.summaryIcon}>
        <Ionicons name={iconName} size={22} color={colorsFor.ink} />
      </View>
      <View style={styles.summaryText}>
        <Text style={[styles.summaryLabel, { color: colorsFor.ink }]}>{label}</Text>
        <Text style={styles.summaryValue}>{value}</Text>
        {detail ? <Text style={styles.muted}>{detail}</Text> : null}
      </View>
    </View>
  );
}

function LinkRow({ iconName, title, onPress }) {
  return (
    <Pressable accessibilityRole="button" onPress={onPress} style={({ pressed }) => [styles.linkRowCard, pressed && { opacity: 0.7 }]}>
      <View style={styles.linkIcon}>
        <Ionicons name={iconName} size={16} color={ui.sageInk} />
      </View>
      <Text style={[styles.linkText, styles.grow]}>{title}</Text>
      <Ionicons name="chevron-forward" size={16} color={ui.muted} />
    </Pressable>
  );
}

function Section({ title, iconName, tone = 'sage', count, children }) {
  const colorsFor = TONES[tone] ?? TONES.sage;
  return (
    <View style={styles.section}>
      <View style={[styles.sectionHead, { backgroundColor: colorsFor.bg }]}>
        {iconName ? <IconBadge iconName={iconName} tone="white" size={30} /> : null}
        <Text style={[styles.sectionTitle, styles.grow, { color: colorsFor.ink }]}>{title}</Text>
        {count ? (
          <View style={styles.countBadge}>
            <Text style={[styles.countText, { color: colorsFor.ink }]}>{count}</Text>
          </View>
        ) : null}
      </View>
      <View style={styles.sectionBody}>{children}</View>
    </View>
  );
}

// One history entry: a tone dot on a thin line, so long histories read as a timeline.
function TimelineItem({ tone, last, children }) {
  const colorsFor = TONES[tone] ?? TONES.sage;
  return (
    <View style={styles.timelineRow}>
      <View style={styles.timelineRail}>
        <View style={[styles.timelineDot, { backgroundColor: colorsFor.ink }]} />
        {last ? null : <View style={styles.timelineLine} />}
      </View>
      <View style={[styles.timelineContent, last ? null : styles.timelineGap]}>{children}</View>
    </View>
  );
}

function Chip({ tone, children }) {
  const colorsFor = TONES[tone] ?? TONES.sage;
  return (
    <View style={[styles.chip, { backgroundColor: colorsFor.bg }]}>
      <Text style={[styles.chipText, { color: colorsFor.ink }]}>{children}</Text>
    </View>
  );
}

function EmptyLine({ tone, children }) {
  const colorsFor = TONES[tone] ?? TONES.sage;
  return (
    <View style={styles.emptyLine}>
      <Ionicons name="leaf-outline" size={15} color={colorsFor.ink} />
      <Text style={[styles.muted, styles.grow]}>{children}</Text>
    </View>
  );
}

const styles = StyleSheet.create({
  rangePill: { alignSelf: 'flex-start', flexDirection: 'row', alignItems: 'center', gap: 6, paddingVertical: 6, paddingHorizontal: 12, borderRadius: 999, backgroundColor: ui.sage, marginTop: -4 },
  range: { fontFamily: font.medium, fontSize: 12, color: ui.sageInk },
  summary: { flexDirection: 'row', alignItems: 'center', gap: 14, borderRadius: 24, padding: 16, overflow: 'hidden' },
  blob: { position: 'absolute', width: 120, height: 120, borderRadius: 60, right: -40, top: -50, opacity: 0.5 },
  summaryIcon: { width: 46, height: 46, borderRadius: 23, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.card },
  linkIcon: { width: 30, height: 30, borderRadius: 15, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.sage },
  countBadge: { minWidth: 26, height: 22, paddingHorizontal: 7, borderRadius: 11, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.card },
  countText: { fontFamily: font.bold, fontSize: 12 },
  sectionBody: { paddingHorizontal: 14, paddingTop: 12, paddingBottom: 14, gap: 0 },
  timelineRow: { flexDirection: 'row', gap: 10 },
  timelineRail: { width: 10, alignItems: 'center' },
  timelineDot: { width: 9, height: 9, borderRadius: 5, marginTop: 5 },
  timelineLine: { flex: 1, width: 2, marginTop: 3, borderRadius: 1, backgroundColor: ui.line },
  timelineContent: { flex: 1, gap: 4 },
  timelineGap: { paddingBottom: 14 },
  detailBody: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.inkSoft },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 6 },
  chip: { paddingVertical: 3, paddingHorizontal: 9, borderRadius: 10 },
  chipText: { fontFamily: font.semibold, fontSize: 11 },
  emptyLine: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  notes: { gap: 8, padding: 12, borderRadius: 18, backgroundColor: ui.mist },
  noteRow: { flexDirection: 'row', alignItems: 'flex-start', gap: 8 },
  noteText: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.inkSoft },
  summaryText: { flex: 1, gap: 1 },
  summaryLabel: { fontFamily: font.semibold, fontSize: 12 },
  summaryValue: { fontFamily: font.heavy, fontSize: 24, color: ui.ink },
  linkRowCard: { flexDirection: 'row', alignItems: 'center', gap: 12, backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, paddingHorizontal: 14, paddingVertical: 11 },
  grow: { flex: 1 },
  sectionHead: { flexDirection: 'row', alignItems: 'center', gap: 10, paddingHorizontal: 12, paddingVertical: 10 },
  center: { paddingVertical: 80, alignItems: 'center', gap: 12 },
  page: { gap: 12, paddingBottom: 16 },
  muted: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  linkText: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  section: { backgroundColor: ui.card, borderRadius: 22, borderWidth: 1, borderColor: ui.line, overflow: 'hidden' },
  sectionTitle: { fontFamily: font.bold, fontSize: 15, color: ui.ink },
  detailStrong: { fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  rtl: { textAlign: 'right', writingDirection: 'rtl' },
});
