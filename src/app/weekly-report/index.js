import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { getWeeklyReportLatest } from '../../api/weeklyReport';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { PREMIUM_UPGRADE_ACTION } from '../../lib/premiumSubscriptionUi';
import { startTimer } from '../../lib/perf';
import {
  describeWeeklyReportState,
  formatKg,
  formatMl,
  formatPercent,
  isArabicText,
} from '../../lib/weeklyReportUi';
import { clearSession, loadSession } from '../../session';
import { calmColors as colors, calmRadius as radius } from '../../theme';
import { calmSheet } from '../../components/calm';

export default function WeeklyNutritionReportScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const hasReadyRef = useRef(false);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async ({ soft = false, force = false } = {}) => {
    const timer = startTimer('weekly-report.load');
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }

      if (!soft || !hasReadyRef.current) {
        setState({ status: 'loading' });
      }

      const result = await getWeeklyReportLatest(session.accessToken, { force });
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (result.premiumRequired) {
        hasReadyRef.current = true;
        setState({ status: 'premium', message: result });
        return;
      }
      if (!result.ok) {
        setState({ status: 'error', message: result });
        return;
      }

      hasReadyRef.current = true;
      setState({ status: 'ready', report: result.report });
    } catch (error) {
      setState({
        status: 'error',
        message: {
          kind: 'error',
          title: error?.message || 'Weekly nutrition report could not be loaded.',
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
  const view = describeWeeklyReportState({
    loading: state.status === 'loading',
    error: state.status === 'error' ? state.message : null,
    accessDenied: state.status === 'premium',
    report: state.report,
  });

  if (view === 'loading') {
    return (
      <ScreenShell variant="modern" title="Weekly Nutrition Report" onBack={back}>
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
          <Text style={styles.muted}>Loading weekly nutrition report…</Text>
        </View>
      </ScreenShell>
    );
  }

  if (view === 'error') {
    return (
      <ScreenShell variant="modern" title="Weekly Nutrition Report" onBack={back}>
        <MessageBox {...(state.message || { title: 'Something went wrong.' })} />
        <GhostButton title="Try again" onPress={() => load({ soft: false, force: true })} />
        <GhostButton title="Back to home" onPress={() => router.replace('/home')} />
      </ScreenShell>
    );
  }

  if (view === 'premium') {
    return (
      <ScreenShell variant="modern" title="Weekly Nutrition Report" onBack={back}>
        <View style={styles.card}>
          <Text style={styles.cardTitle}>Premium feature</Text>
          <Text style={styles.muted}>
            Weekly nutrition reports are included with Premium. They summarize nutrition intake, meal
            adherence, water, activity, and progress for the completed week using your recorded data.
          </Text>
          {state.message?.title ? <Text style={styles.missing}>{state.message.title}</Text> : null}
        </View>
        {/* FR-083: opens the existing Premium screen; the report stays locked until the server reports Premium. */}
        <PrimaryButton title={PREMIUM_UPGRADE_ACTION.title} onPress={() => router.push(PREMIUM_UPGRADE_ACTION.route)} showArrow={false} />
        <GhostButton title="Back to home" onPress={() => router.replace('/home')} />
      </ScreenShell>
    );
  }

  const report = state.report;
  const nutrition = report.nutrition;
  const adherence = report.mealAdherence;

  return (
    <ScreenShell variant="modern" title="Weekly Nutrition Report" onBack={back}>
      <View style={styles.card}>
        <Text style={styles.cardTitle}>Completed week</Text>
        <Text style={styles.budgetLine}>
          {report.weekStartDate} → {report.weekEndDate}
        </Text>
        <Text style={styles.muted}>
          {report.timeZone}
          {report.goalLabel ? ` · Goal: ${report.goalLabel}` : ''}
        </Text>
        {report.summary ? (
          <Text style={[styles.muted, isArabicText(report.summary) ? styles.rtl : null]}>
            {report.summary}
          </Text>
        ) : null}
      </View>

      {view === 'empty' ? (
        <View style={styles.card}>
          <Text style={styles.cardTitle}>No tracking data this week</Text>
          <Text style={styles.muted}>
            This completed week has no recorded food, water, activity, meal slots, or progress rows.
            Missing days are not treated as zero intake.
          </Text>
          <PrimaryButton title="Open progress analytics" onPress={() => router.push('/progress')} showArrow={false} />
        </View>
      ) : null}

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Nutrition intake</Text>
        <Text style={styles.muted}>
          {nutrition.foodLogCount} food log(s) across {nutrition.daysWithFoodLogs} day(s)
        </Text>
        <Text style={styles.budgetLine}>
          Total {nutrition.totalCalories ?? '—'} kcal · Avg/logged day {nutrition.averageCaloriesOnLoggedDays ?? '—'}{' '}
          kcal
        </Text>
        <Text style={styles.muted}>
          Avg macros: P {nutrition.averageProteinGOnLoggedDays ?? '—'}g · C{' '}
          {nutrition.averageCarbsGOnLoggedDays ?? '—'}g · F {nutrition.averageFatGOnLoggedDays ?? '—'}g
        </Text>
        {nutrition.calorieTarget != null ? (
          <Text style={styles.muted}>
            Targets: {nutrition.calorieTarget} kcal · P {nutrition.proteinTargetG ?? '—'}g · C{' '}
            {nutrition.carbTargetG ?? '—'}g · F {nutrition.fatTargetG ?? '—'}g
          </Text>
        ) : null}
        {nutrition.hasIncompleteNutritionData ? (
          <Text style={styles.missing}>
            Some nutrition fields are missing from logged meals. Totals use recorded values only.
          </Text>
        ) : null}
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Meal adherence</Text>
        <Text style={styles.budgetLine}>
          {adherence.completedSlots} completed · {adherence.skippedSlots} skipped · {adherence.plannedSlots} planned
          {adherence.completionRatePercent != null
            ? ` (${formatPercent(adherence.completionRatePercent)} completed)`
            : ''}
        </Text>
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Water</Text>
        <Text style={styles.budgetLine}>
          Total {formatMl(report.water.totalMl) || '0 ml'} · Avg/logged day{' '}
          {formatMl(report.water.averageMlOnLoggedDays) || '—'}
        </Text>
        <Text style={styles.muted}>Target {formatMl(report.water.waterTargetMl) || 'not set'}</Text>
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Activity</Text>
        <Text style={styles.muted}>
          {report.activity.activityDayCount} active day(s) · {report.activity.totalSteps} steps ·{' '}
          {report.activity.workoutCount} workout(s)
        </Text>
        {report.activity.activities.slice(0, 6).map((item) => (
          <Text key={`${item.activityDate}-${item.activityType}-${item.steps ?? 0}`} style={styles.muted}>
            {item.activityDate}: {item.activityType}
            {item.durationMinutes != null ? ` · ${item.durationMinutes} min` : ''}
            {item.steps != null ? ` · ${item.steps} steps` : ''}
          </Text>
        ))}
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Progress</Text>
        <Text style={styles.muted}>
          Start {formatKg(report.progress.startWeightKg) || '—'} → End{' '}
          {formatKg(report.progress.endWeightKg) || '—'}
          {report.progress.weightChangeKg != null
            ? ` · Change ${formatKg(report.progress.weightChangeKg)}`
            : ''}
        </Text>
        {report.progress.interpretation ? (
          <Text
            style={[styles.muted, isArabicText(report.progress.interpretation) ? styles.rtl : null]}
          >
            {report.progress.interpretation}
          </Text>
        ) : null}
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Daily breakdown</Text>
        {report.days.map((day) => (
          <Text key={day.date} style={styles.muted}>
            {day.date}:{' '}
            {day.hasFoodLogs ? `${day.calories ?? '—'} kcal` : 'no food logs'}
            {day.hasWaterLogs ? ` · ${formatMl(day.waterMl)}` : ''}
            {day.hasActivity && day.steps != null ? ` · ${day.steps} steps` : ''}
            {` · meals ${day.completedSlots}/${day.completedSlots + day.skippedSlots + day.plannedSlots}`}
          </Text>
        ))}
      </View>

      {report.notes.map((note) => (
        <Text key={note} style={[styles.footnote, isArabicText(note) ? styles.rtl : null]}>
          {note}
        </Text>
      ))}

      <GhostButton title="Refresh" onPress={() => load({ soft: false, force: true })} />
      <GhostButton title="Open progress analytics" onPress={() => router.push('/progress')} />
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
  rtl: {
    textAlign: 'right',
    writingDirection: 'rtl',
  },
});
