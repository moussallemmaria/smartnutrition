import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { getProgressAnalytics } from '../../api/progress';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  describeProgressState,
  formatKg,
  formatMl,
  formatPercent,
  isArabicText,
  weightBarWidths,
} from '../../lib/progressUi';
import { startTimer } from '../../lib/perf';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

export default function ProgressAnalyticsScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const hasReadyRef = useRef(false);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async ({ soft = false } = {}) => {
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

      const result = await getProgressAnalytics(session.accessToken, { days: 7 });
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
  }, [expired]);

  useFocusEffect(
    useCallback(() => {
      load({ soft: hasReadyRef.current });
    }, [load]),
  );

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const view = describeProgressState({
    loading: state.status === 'loading',
    error: state.status === 'error' ? state.message : null,
    analytics: state.analytics,
  });

  if (view === 'loading') {
    return (
      <ScreenShell title="Progress Analytics" onBack={back}>
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
          <Text style={styles.muted}>Loading progress analytics…</Text>
        </View>
      </ScreenShell>
    );
  }

  if (view === 'error') {
    return (
      <ScreenShell title="Progress Analytics" onBack={back}>
        <MessageBox {...(state.message || { title: 'Something went wrong.' })} />
        <GhostButton title="Try again" onPress={() => load({ soft: false })} />
        <GhostButton title="Back to home" onPress={() => router.replace('/home')} />
      </ScreenShell>
    );
  }

  const analytics = state.analytics;
  const basic = analytics.basic;
  const detailed = analytics.detailed;
  const bars = weightBarWidths(detailed?.weightHistory ?? []);

  return (
    <ScreenShell title="Progress Analytics" onBack={back}>
      <View style={styles.card}>
        <Text style={styles.cardTitle}>
          {analytics.access.isDetailed ? 'Detailed progress analytics' : 'Basic progress information'}
        </Text>
        <Text style={styles.muted}>
          {analytics.goalLabel
            ? `Goal: ${analytics.goalLabel}`
            : 'No nutrition goal is set on your profile yet.'}
        </Text>
        <Text style={styles.muted}>
          Window: {analytics.windowStart} → {analytics.windowEnd} ({analytics.windowDays} days, {analytics.timeZone})
        </Text>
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
            Progress analytics appear after you record weight, complete meals, log water or activity, or generate a
            nutrition assessment. Nothing is invented when those records are missing.
          </Text>
          <PrimaryButton title="Open profile" onPress={() => router.push('/profile')} showArrow={false} />
        </View>
      ) : null}

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Snapshot</Text>
        <Text style={styles.budgetLine}>Weight: {formatKg(basic.latestWeightKg) || 'Not recorded'}</Text>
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

      {detailed ? (
        <>
          <View style={styles.card}>
            <Text style={styles.cardTitle}>Weight history</Text>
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
          </View>

          <View style={styles.card}>
            <Text style={styles.cardTitle}>Nutrition intake</Text>
            <Text style={styles.muted}>
              {detailed.nutrition.foodLogCount} food log(s) across {detailed.nutrition.daysWithLogs} day(s)
            </Text>
            <Text style={styles.budgetLine}>
              Avg {detailed.nutrition.averageCalories ?? '—'} kcal · P {detailed.nutrition.averageProteinG ?? '—'}g · C{' '}
              {detailed.nutrition.averageCarbsG ?? '—'}g · F {detailed.nutrition.averageFatG ?? '—'}g
            </Text>
            {detailed.nutrition.hasIncompleteNutritionData ? (
              <Text style={styles.missing}>Some nutrition fields are missing from logged meals.</Text>
            ) : null}
          </View>

          <View style={styles.card}>
            <Text style={styles.cardTitle}>Water</Text>
            <Text style={styles.budgetLine}>
              Total {formatMl(detailed.water.totalMl) || '0 ml'} · Avg/day {formatMl(detailed.water.averageMl) || '—'}
            </Text>
            <Text style={styles.muted}>Target {formatMl(detailed.water.waterTargetMl) || 'not set'}</Text>
          </View>

          <View style={styles.card}>
            <Text style={styles.cardTitle}>Activity</Text>
            <Text style={styles.muted}>
              {detailed.activity.activityDayCount} active day(s) · {detailed.activity.totalSteps} steps ·{' '}
              {detailed.activity.workoutCount} workout(s)
            </Text>
            {detailed.activity.recentActivities.slice(0, 5).map((item) => (
              <Text key={`${item.activityDate}-${item.activityType}-${item.steps ?? 0}`} style={styles.muted}>
                {item.activityDate}: {item.activityType}
                {item.durationMinutes != null ? ` · ${item.durationMinutes} min` : ''}
                {item.steps != null ? ` · ${item.steps} steps` : ''}
              </Text>
            ))}
          </View>

          <View style={styles.card}>
            <Text style={styles.cardTitle}>Meal adherence by day</Text>
            {detailed.mealAdherenceByDay.length === 0 ? (
              <Text style={styles.muted}>No meal-plan slots in this window.</Text>
            ) : (
              detailed.mealAdherenceByDay.map((day) => (
                <Text key={day.planDate} style={styles.muted}>
                  {day.planDate}: {day.completedSlots} completed · {day.skippedSlots} skipped · {day.plannedSlots} planned
                </Text>
              ))
            )}
          </View>

          <View style={styles.card}>
            <Text style={styles.cardTitle}>Goal progress</Text>
            <Text style={[styles.muted, isArabicText(detailed.goalProgress.interpretation) ? styles.rtl : null]}>
              {detailed.goalProgress.interpretation || 'No goal-progress interpretation available.'}
            </Text>
            {detailed.measurements.length ? (
              <>
                <Text style={styles.budgetLine}>Measurements</Text>
                {detailed.measurements.slice(0, 8).map((item) => (
                  <Text key={`${item.recordedOn}-${item.measurementName}`} style={styles.muted}>
                    {item.recordedOn}: {item.measurementName} {item.valueCm} cm
                  </Text>
                ))}
              </>
            ) : null}
          </View>

          {detailed.notes.map((note) => (
            <Text key={note} style={styles.footnote}>
              {note}
            </Text>
          ))}
        </>
      ) : null}

      {analytics.notes.map((note) => (
        <Text key={note} style={styles.footnote}>
          {note}
        </Text>
      ))}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  center: {
    paddingVertical: 80,
    alignItems: 'center',
    gap: 12,
  },
  card: {
    backgroundColor: 'rgba(255,255,255,0.92)',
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
