import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { ActivityIndicator, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import { getProgressAnalytics } from '../../api/progress';
import { PillButton, TONES } from '../../components/modern';
import {
  AdherenceStackChart,
  BarHistoryChart,
  WaterHistoryChart,
  WeightTrendChart,
} from '../../components/ProgressCharts';
import { ScreenShell } from '../../components/ScreenShell';
import { MessageBox } from '../../components/ui';
import {
  formatKg,
  formatMl,
  formatPercent,
  formatShortDateTime,
  isArabicText,
  normalizeWindowDays,
  weightBarWidths,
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
    <ScreenShell variant="modern" title="Progress details" onBack={back}>
      {state.status === 'loading' ? (
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} />
          <Text style={styles.muted}>Loading details…</Text>
        </View>
      ) : null}
      {state.status === 'error' ? (
        <View style={styles.page}>
          <MessageBox {...(state.message || { title: 'Something went wrong.' })} />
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

function LinkPill({ icon, title, onPress }) {
  return (
    <Pressable accessibilityRole="button" onPress={onPress} style={({ pressed }) => [styles.linkPill, pressed && { opacity: 0.7 }]}>
      <Ionicons name={icon} size={16} color={ui.ink} />
      <Text style={styles.linkText}>{title}</Text>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  center: { paddingVertical: 80, alignItems: 'center', gap: 12 },
  page: { gap: 12, paddingBottom: 16 },
  muted: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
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
  linkText: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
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
});
