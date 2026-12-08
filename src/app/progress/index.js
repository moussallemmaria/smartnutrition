import { router, useFocusEffect } from 'expo-router';
import { useCallback, useMemo, useRef, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { getProgressAnalytics } from '../../api/progress';
import {
  AdherenceStackChart,
  BarHistoryChart,
  WaterHistoryChart,
  WeightTrendChart,
} from '../../components/ProgressCharts';
import { ChoiceChips } from '../../components/form';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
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
import { calmColors as colors, calmRadius as radius } from '../../theme';
import { calmSheet } from '../../components/calm';

export default function ProgressAnalyticsScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [windowDays, setWindowDays] = useState(7);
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

  if (view === 'loading') {
    return (
      <ScreenShell variant="modern" title="Progress Analytics" onBack={back}>
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
          <Text style={styles.muted}>Loading progress…</Text>
        </View>
      </ScreenShell>
    );
  }

  if (view === 'error') {
    return (
      <ScreenShell variant="modern" title="Progress Analytics" onBack={back}>
        <MessageBox {...(state.message || { title: 'Something went wrong.' })} />
        <GhostButton title="Try again" onPress={() => load({ soft: false })} />
        <GhostButton title="Back to home" onPress={() => router.replace('/home')} />
      </ScreenShell>
    );
  }

  const analytics = state.analytics;
  const basic = analytics.basic;
  const tracking = analytics.tracking;
  const detailed = analytics.detailed;
  const bars = weightBarWidths(tracking?.weightHistory ?? []);

  return (
    <ScreenShell variant="modern" title="Progress Analytics" onBack={back}>
      <View style={styles.card}>
        <Text style={styles.cardTitle}>Progress overview</Text>
        <Text style={styles.muted}>
          {analytics.goalLabel
            ? `Goal: ${analytics.goalLabel}`
            : 'No nutrition goal is set on your profile yet.'}
        </Text>
        <Text style={styles.muted}>
          Window: {analytics.windowStart} → {analytics.windowEnd} ({analytics.windowDays} days · {analytics.timeZone})
        </Text>
        <Text style={styles.label}>Date range</Text>
        <ChoiceChips
          options={PROGRESS_WINDOW_OPTIONS}
          value={windowDays}
          onChange={onChangeWindow}
          tint={colors.lavender}
        />
        {analytics.upgradePrompt ? (
          <View style={styles.hintBox}>
            <Text style={styles.hintTitle}>Premium Detailed</Text>
            <Text style={styles.hintText}>{analytics.upgradePrompt}</Text>
          </View>
        ) : null}
      </View>

      {view === 'empty' ? (
        <View style={styles.card}>
          <Text style={styles.cardTitle}>No progress data yet</Text>
          <Text style={styles.muted}>
            Progress appears after you record weight, complete meals, log water or activity, or generate a nutrition
            assessment. Nothing is invented when those records are missing.
          </Text>
          <PrimaryButton title="Open profile" onPress={() => router.push('/profile')} showArrow={false} />
        </View>
      ) : null}

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Snapshot</Text>
        <Text style={styles.budgetLine}>Latest weight: {formatKg(basic.latestWeightKg) || 'Not recorded'}</Text>
        {basic.weightRecordedOn ? (
          <Text style={styles.muted}>Recorded {basic.weightRecordedOn} ({basic.weightSource})</Text>
        ) : null}
        {basic.weightChangeKg != null ? (
          <Text style={styles.muted}>Change vs earliest progress weight: {formatKg(basic.weightChangeKg)}</Text>
        ) : null}
        <Text style={styles.muted}>
          Tracking totals: {basic.trackingCounts.foodLogCount} food, {basic.trackingCounts.waterLogCount} water,{' '}
          {basic.trackingCounts.activityLogCount} activity, {basic.trackingCounts.progressRecordCount} progress
        </Text>
        <Text style={styles.muted}>
          Meal adherence in window: {basic.mealAdherence.completedSlots} completed, {basic.mealAdherence.skippedSlots}{' '}
          skipped, {basic.mealAdherence.plannedSlots} planned
          {basic.mealAdherence.completionRatePercent != null
            ? ` (${formatPercent(basic.mealAdherence.completionRatePercent)} completed)`
            : ''}
        </Text>
        {basic.latestAssessment ? (
          <Text style={styles.muted}>
            Targets: {basic.latestAssessment.calorieTarget ?? '—'} kcal · P {basic.latestAssessment.proteinTargetG ?? '—'}g · C{' '}
            {basic.latestAssessment.carbTargetG ?? '—'}g · F {basic.latestAssessment.fatTargetG ?? '—'}g · Water{' '}
            {formatMl(basic.latestAssessment.waterTargetMl) || '—'}
          </Text>
        ) : null}
        {basic.notes.map((note) => (
          <Text key={note} style={styles.missing}>
            {note}
          </Text>
        ))}
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Visualizations</Text>
        <Text style={styles.muted}>
          Charts use recorded values in the selected window only. Missing categories stay empty — nothing is invented.
        </Text>
      </View>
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
            subtitle="Manual workout counts (multiple same-day workouts stay counted)"
            state={viz.workouts}
            accent={colors.lavender}
            formatValue={(value) => `${value} workout${value === 1 ? '' : 's'}`}
          />
          <AdherenceStackChart state={viz.adherence} />
          <BarHistoryChart
            title="Daily calories"
            subtitle="Countable completed / confirmed intake only"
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

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Weight and body measurements</Text>
        {bars.length === 0 ? (
          <Text style={styles.muted}>No recorded progress weights.</Text>
        ) : (
          bars.map((bar) => (
            <View key={`${bar.recordedOn}-${bar.weightKg}`} style={styles.barRow}>
              <Text style={styles.barLabel}>{bar.recordedOn}</Text>
              <View style={styles.barTrack}>
                <View style={[styles.barFill, { width: `${bar.widthPercent}%` }]} />
              </View>
              <Text style={styles.barValue}>{formatKg(bar.weightKg)}</Text>
            </View>
          ))
        )}
        {tracking.measurements.length === 0 ? (
          <Text style={styles.muted}>No body measurements recorded.</Text>
        ) : (
          tracking.measurements.slice(0, 12).map((item) => (
            <Text key={`${item.recordedOn}-${item.measurementName}`} style={styles.muted}>
              {item.recordedOn}: {item.measurementName} {item.valueCm} cm
            </Text>
          ))
        )}
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Body assessment history</Text>
        {tracking.bodyAssessments.length === 0 ? (
          <Text style={styles.muted}>No body assessments in this window. Photos stay private in AI Assessment.</Text>
        ) : (
          tracking.bodyAssessments.map((item) => (
            <View key={item.bodyAssessmentId} style={styles.listBlock}>
              <Text style={styles.budgetLine}>{formatShortDateTime(item.createdAt) || 'Assessment'}</Text>
              <Text style={styles.muted}>
                Status {item.photoRetentionStatus}
                {item.hasBodyPhotos ? ` · ${item.photoCount} photo(s)` : ' · no photos retained'}
                {item.isSimulated ? ' · simulated AI' : ''}
              </Text>
              {item.estimateSummary ? (
                <Text style={[styles.muted, isArabicText(item.estimateSummary) ? styles.rtl : null]} numberOfLines={3}>
                  {item.estimateSummary}
                </Text>
              ) : (
                <Text style={styles.muted}>No assessment summary stored yet.</Text>
              )}
            </View>
          ))
        )}
        <GhostButton title="Open body assessment" onPress={() => router.push('/assessment')} />
        <GhostButton title="Compare assessments" onPress={() => router.push('/comparison')} />
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Nutrition assessments</Text>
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
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Activity and workouts</Text>
        <Text style={styles.muted}>
          {tracking.activity.stepDayCount} step day(s) · {tracking.activity.totalSteps} steps ·{' '}
          {tracking.activity.workoutCount} workout(s)
        </Text>
        {tracking.activity.recentSteps.length === 0 ? (
          <Text style={styles.muted}>No phone step days in this window.</Text>
        ) : (
          tracking.activity.recentSteps.slice(0, 6).map((item) => (
            <Text key={`step-${item.activityDate}-${item.source ?? ''}-${item.steps ?? 0}`} style={styles.muted}>
              {item.activityDate}: {item.steps ?? 0} steps
              {item.source ? ` · ${item.source}` : ''}
            </Text>
          ))
        )}
        {tracking.activity.recentWorkouts.length === 0 ? (
          <Text style={styles.muted}>No manual workouts in this window.</Text>
        ) : (
          tracking.activity.recentWorkouts.slice(0, 8).map((item, index) => (
            <Text key={`wo-${item.activityDate}-${item.activityType}-${index}`} style={styles.muted}>
              {item.activityDate}: {item.activityType}
              {item.source ? ` · ${item.source}` : ''}
              {item.durationMinutes != null ? ` · ${item.durationMinutes} min` : ''}
            </Text>
          ))
        )}
        <GhostButton title="Manage activity tracking" onPress={() => router.push('/activity-tracking')} />
        <GhostButton title="Record workouts" onPress={() => router.push('/workout-tracking')} />
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Meal adherence</Text>
        <Text style={styles.budgetLine}>
          {tracking.mealAdherence.completedSlots} completed · {tracking.mealAdherence.skippedSlots} skipped ·{' '}
          {tracking.mealAdherence.plannedSlots} planned
          {tracking.mealAdherence.completionRatePercent != null
            ? ` (${formatPercent(tracking.mealAdherence.completionRatePercent)})`
            : ''}
        </Text>
        {tracking.mealAdherenceByDay.length === 0 ? (
          <Text style={styles.muted}>No meal-plan slots in this window.</Text>
        ) : (
          tracking.mealAdherenceByDay.map((day) => (
            <Text key={day.planDate} style={styles.muted}>
              {day.planDate}: {day.completedSlots} completed · {day.skippedSlots} skipped · {day.plannedSlots} planned
            </Text>
          ))
        )}
        <GhostButton title="Open meal plan" onPress={() => router.push('/plan')} />
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Nutrition intake</Text>
        {tracking.nutrition.foodLogCount === 0 ? (
          <Text style={styles.muted}>No countable food intake in this window.</Text>
        ) : (
          <>
            <Text style={styles.muted}>
              {tracking.nutrition.foodLogCount} food log(s) across {tracking.nutrition.daysWithLogs} day(s)
            </Text>
            <Text style={styles.budgetLine}>
              Total {tracking.nutrition.totalCalories ?? '—'} kcal · P {tracking.nutrition.totalProteinG ?? '—'}g · C{' '}
              {tracking.nutrition.totalCarbsG ?? '—'}g · F {tracking.nutrition.totalFatG ?? '—'}g
            </Text>
            <Text style={styles.muted}>
              Avg/day {tracking.nutrition.averageCalories ?? '—'} kcal · P {tracking.nutrition.averageProteinG ?? '—'}g · C{' '}
              {tracking.nutrition.averageCarbsG ?? '—'}g · F {tracking.nutrition.averageFatG ?? '—'}g
            </Text>
          </>
        )}
        {tracking.nutrition.hasIncompleteNutritionData ? (
          <Text style={styles.missing}>Some nutrition fields are missing from logged meals.</Text>
        ) : null}
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Water intake</Text>
        {tracking.water.isEmpty ? (
          <Text style={styles.muted}>No completed water intake in this window.</Text>
        ) : (
          <Text style={styles.budgetLine}>
            Total {formatMl(tracking.water.totalMl) || '0 ml'} · Avg/day {formatMl(tracking.water.averageMl) || '—'}
          </Text>
        )}
        <Text style={styles.muted}>
          Personalized target {formatMl(tracking.water.waterTargetMl) || 'not set'}
        </Text>
        {tracking.waterByDay.length === 0 ? null : (
          tracking.waterByDay.slice(-10).map((day) => (
            <Text key={day.date} style={styles.muted}>
              {day.date}: {formatMl(day.consumedMl) || '0 ml'}
              {day.targetMl != null ? ` / ${formatMl(day.targetMl)}` : ''}
              {day.remainingMl != null ? ` · remaining ${formatMl(day.remainingMl)}` : ''}
            </Text>
          ))
        )}
      </View>

      {detailed?.goalProgress ? (
        <View style={styles.card}>
          <Text style={styles.cardTitle}>Goal progress</Text>
          <Text style={[styles.muted, isArabicText(detailed.goalProgress.interpretation) ? styles.rtl : null]}>
            {detailed.goalProgress.interpretation || 'No goal-progress interpretation available.'}
          </Text>
        </View>
      ) : null}

      {(tracking.notes || []).map((note) => (
        <Text key={note} style={styles.footnote}>
          {note}
        </Text>
      ))}
      {analytics.notes.map((note) => (
        <Text key={`top-${note}`} style={styles.footnote}>
          {note}
        </Text>
      ))}

      <GhostButton title="Refresh" onPress={() => load({ soft: false })} />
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
  label: {
    fontSize: 14,
    fontWeight: '700',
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
  hintBox: {
    backgroundColor: colors.lavender,
    borderRadius: radius.pill,
    paddingHorizontal: 12,
    paddingVertical: 8,
    gap: 4,
  },
  hintTitle: {
    fontSize: 13,
    fontWeight: '700',
    color: colors.text,
  },
  hintText: {
    fontSize: 13,
    lineHeight: 18,
    color: colors.muted,
  },
  missing: {
    fontSize: 12,
    lineHeight: 17,
    color: colors.muted,
  },
  footnote: {
    fontSize: 12,
    lineHeight: 17,
    color: colors.muted,
  },
  listBlock: {
    gap: 2,
    paddingTop: 4,
    borderTopWidth: 1,
    borderTopColor: colors.border,
  },
  barRow: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 8,
  },
  barLabel: {
    width: 92,
    fontSize: 12,
    color: colors.muted,
  },
  barTrack: {
    flex: 1,
    height: 10,
    borderRadius: 999,
    backgroundColor: colors.border,
    overflow: 'hidden',
  },
  barFill: {
    height: '100%',
    backgroundColor: colors.focus,
  },
  barValue: {
    width: 56,
    fontSize: 12,
    fontWeight: '700',
    color: colors.text,
    textAlign: 'right',
  },
  rtl: {
    textAlign: 'right',
    writingDirection: 'rtl',
  },
});
