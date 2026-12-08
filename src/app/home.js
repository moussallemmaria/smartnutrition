import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { getPlanningReviewStatus } from '../api/adaptivePlan';
import { listDietitianClients } from '../api/dietitianClients';
import { getCurrentMealPlan } from '../api/mealPlan';
import { getNutritionAssessmentReadiness } from '../api/nutritionAssessment';
import { getSync } from '../api/sync';
import { ScreenShell } from '../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../components/ui';
import { shouldLockMainApp } from '../lib/adaptivePlanUi';
import { buildProgressSnapshot, buildTargets, formatToday, pickNextStep } from '../lib/homeToday';
import { selectedOption, slotIcon, slotLabel, todayIndex } from '../lib/mealPlanUi';
import { formatNumber } from '../lib/nutritionAssessmentUi';
import { startTimer } from '../lib/perf';
import { clearSession, loadSession } from '../session';
import { colors, radius } from '../theme';

// Signed-in "Today" overview. It summarizes the caller's own data only; the
// bottom tab bar is how the user moves between features.
export default function Home() {
  const [state, setState] = useState({ status: 'loading' });
  const readyRef = useRef(false);

  const load = useCallback(async () => {
    const timer = startTimer('home.load');
    const session = await loadSession();
    if (!session) {
      router.replace('/sign-in?expired=1');
      return;
    }

    // Keep the last Home paint visible while cached/soft refreshes complete.
    const keepVisible = readyRef.current;

    // FR-003: warm cache for instant paint when possible, then one forced refresh.
    // http.js already retries once on connection failures — avoid stacking 3× timeouts.
    let syncResult = keepVisible
      ? await getSync(session.accessToken, { force: false })
      : { ok: false };
    const fresh = await getSync(session.accessToken, { force: true });
    if (fresh.unauthorized) {
      await clearSession();
      router.replace('/sign-in?expired=1');
      return;
    }
    if (fresh.ok) {
      syncResult = fresh;
    } else if (!syncResult.ok) {
      syncResult = fresh;
    }
    if (syncResult.unauthorized) {
      await clearSession();
      router.replace('/sign-in?expired=1');
      return;
    }
    if (!syncResult.ok) {
      // Sync is Regular-User only. Dietitian JWTs fail here — detect via FR-061 clients API
      // and stay on Home with a dietitian hub (do not force-replace to /clients; that hid
      // bottom-nav Profile and blocked FR-062 My availability).
      const clientsResult = await listDietitianClients(session.accessToken, { force: true });
      if (clientsResult.unauthorized) {
        await clearSession();
        router.replace('/sign-in?expired=1');
        return;
      }
      if (clientsResult.ok) {
        readyRef.current = true;
        setState({
          status: 'dietitian',
          session,
          clientCount: Array.isArray(clientsResult.items) ? clientsResult.items.length : 0,
        });
        timer.end({ sync: 'dietitian-hub' });
        return;
      }
      if (!keepVisible) {
        setState({
          status: 'error',
          message: {
            ...syncResult,
            title:
              syncResult.title ||
              'Home could not load. Confirm the API proxy is running (port 5228), then try again.',
          },
        });
      }
      timer.end({ sync: 'failed' });
      return;
    }

    if (!keepVisible) {
      readyRef.current = true;
      setState({
        status: 'ready',
        session,
        sync: syncResult.sync,
        readiness: null,
        plan: null,
        refreshing: true,
      });
    }

    const [readinessResult, planResult, reviewResult] = await Promise.all([
      getNutritionAssessmentReadiness(session.accessToken),
      getCurrentMealPlan(session.accessToken),
      getPlanningReviewStatus(session.accessToken),
    ]);
    if (
      readinessResult.unauthorized
      || planResult.unauthorized
      || reviewResult.unauthorized
    ) {
      await clearSession();
      router.replace('/sign-in?expired=1');
      return;
    }
    if (reviewResult.ok && shouldLockMainApp(reviewResult.review)) {
      router.replace('/planning-review');
      return;
    }

    readyRef.current = true;
    setState({
      status: 'ready',
      session,
      sync: syncResult.sync,
      readiness: readinessResult.ok ? readinessResult.readiness : null,
      plan: planResult.ok ? planResult.plan : null,
      refreshing: false,
    });
    timer.end({ soft: keepVisible });
  }, []);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  if (state.status === 'loading') {
    return (
      <ScreenShell>
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'error') {
    return (
      <ScreenShell title="Today">
        <MessageBox {...state.message} />
        <GhostButton title="Try again" onPress={load} />
      </ScreenShell>
    );
  }

  if (state.status === 'dietitian') {
    const name =
      state.session?.user?.fullName || state.session?.user?.FullName || null;
    const firstName = name?.trim()?.split(' ')[0];
    return (
      <ScreenShell>
        <View style={styles.hero}>
          <Text style={styles.date}>{formatToday()}</Text>
          <Text style={styles.greeting} accessibilityRole="header">
            {firstName ? `Hi ${firstName}!` : 'Welcome back!'}
          </Text>
          <Text style={styles.footnote}>
            Dietitian workspace. Use Profile for account settings, or open clients and availability
            below. Regular-user Today summaries are not shown on this account.
          </Text>
        </View>

        <View style={styles.card}>
          <Text style={styles.cardTitle}>My clients</Text>
          <Text style={styles.footnote}>
            View assigned clients, assessments, plans, appointments, and progress
            {typeof state.clientCount === 'number' ? ` · ${state.clientCount} active` : ''}.
          </Text>
          <PrimaryButton
            title="Open My clients"
            onPress={() => router.push('/clients')}
            showArrow
          />
        </View>

        <View style={styles.card}>
          <Text style={styles.cardTitle}>My availability</Text>
          <Text style={styles.footnote}>
            Create, update, and remove open appointment windows shown on your public profile.
          </Text>
          <PrimaryButton
            title="Open My availability"
            onPress={() => router.push('/availability')}
            showArrow
          />
        </View>

        <View style={styles.card}>
          <Text style={styles.cardTitle}>Profile</Text>
          <Text style={styles.footnote}>
            Account details and sign-in methods. You can also open Profile from the tab bar.
          </Text>
          <PrimaryButton title="Open Profile" onPress={() => router.push('/profile')} showArrow />
        </View>
      </ScreenShell>
    );
  }

  const { sync, session, readiness, plan } = state;
  const name = sync.profile?.fullName || sync.account?.fullName || session.user?.fullName;
  const firstName = name?.trim().split(' ')[0];
  const hasProfile = Boolean(sync.profile);
  const assessment = readiness?.latestAssessment ?? null;
  const targets = buildTargets(assessment);
  const nextStep = pickNextStep({ hasProfile, readiness, hasPlan: Boolean(plan) });
  const today = plan ? plan.days[todayIndex(plan)] : null;
  const progress = buildProgressSnapshot(sync);

  return (
    <ScreenShell>
      <View style={styles.hero}>
        <Text style={styles.date}>{formatToday()}</Text>
        <Text style={styles.greeting} accessibilityRole="header">
          {firstName ? `Hi ${firstName}!` : 'Welcome back!'}
        </Text>
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>AI nutrition assistant</Text>
        <Text style={styles.footnote}>
          Ask nutrition questions about food, calories, meals, water, and your plan.
        </Text>
        <PrimaryButton
          title="Open assistant"
          onPress={() => router.push('/assistant')}
          showArrow
        />
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Food photo analysis</Text>
        <Text style={styles.footnote}>
          Photograph a meal for estimated foods and nutrition. Separate from body photo assessment.
        </Text>
        <PrimaryButton
          title="Analyze a food photo"
          onPress={() => router.push('/food-photo')}
          showArrow
        />
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Grocery list</Text>
        <Text style={styles.footnote}>
          Build a shopping list from the meals you confirmed on your plan. Premium adds optimized ordering.
        </Text>
        <PrimaryButton title="Open grocery list" onPress={() => router.push('/grocery')} showArrow />
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Restaurant recommendations</Text>
        <Text style={styles.footnote}>
          Find catalog restaurants and dishes that fit your allergens, dislikes, and nutrition targets. Premium adds
          Advanced dish ranking and budget checks when prices are recorded.
        </Text>
        <PrimaryButton title="Open restaurants" onPress={() => router.push('/restaurants')} showArrow />
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Budget Optimization</Text>
        <Text style={styles.footnote}>
          Find restaurant dishes and meal combinations that fit your daily budget and nutritional plan using real menu
          prices. Premium adds advanced nutritional ranking.
        </Text>
        <PrimaryButton title="Open Budget Optimization" onPress={() => router.push('/budget')} showArrow />
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Favorite meals</Text>
        <Text style={styles.footnote}>
          Save meals you love from your plan. View them anytime, and future plans can prefer them when they still fit
          your nutrition and restrictions.
        </Text>
        <PrimaryButton title="Open Favorites" onPress={() => router.push('/favorites')} showArrow />
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Progress Analytics</Text>
        <Text style={styles.footnote}>
          Review weight, meal adherence, and tracking totals. Premium adds detailed nutrition, water, activity, and goal
          analytics from recorded data.
        </Text>
        <PrimaryButton title="Open Progress Analytics" onPress={() => router.push('/progress')} showArrow />
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Weekly Nutrition Report</Text>
        <Text style={styles.footnote}>
          Premium weekly summary of nutrition intake, meal adherence, water, activity, and progress for the completed
          week. Free accounts see an upgrade prompt.
        </Text>
        <PrimaryButton title="Open Weekly Report" onPress={() => router.push('/weekly-report')} showArrow />
      </View>

      {targets?.length ? (
        <View style={styles.card}>
          <View style={styles.cardHeader}>
            <Text style={styles.cardTitle}>Today's targets</Text>
            {assessment?.isOutdated ? (
              <View style={styles.badge}>
                <Text style={styles.badgeText}>Needs update</Text>
              </View>
            ) : null}
          </View>
          <View style={styles.targetGrid}>
            {targets.map((tile) => (
              <View
                key={tile.key}
                style={[styles.target, tile.key === 'calories' && styles.targetWide, { backgroundColor: colors[tile.tint] }]}
              >
                <Text style={styles.targetLabel}>{tile.label}</Text>
                <Text style={[styles.targetValue, tile.key === 'calories' && styles.targetValueLarge]}>
                  {formatNumber(tile.value, tile.digits)}
                  <Text style={styles.targetUnit}> {tile.unit}</Text>
                </Text>
              </View>
            ))}
          </View>
          <Text style={styles.footnote}>Estimates from your latest nutrition assessment.</Text>
        </View>
      ) : null}

      {nextStep ? (
        <View style={[styles.nextStep, { backgroundColor: colors[nextStep.tint] }]}>
          <Text style={styles.nextStepEyebrow}>Your next step</Text>
          <View style={styles.nextStepRow}>
            <Text style={styles.nextStepIcon}>{nextStep.icon}</Text>
            <View style={styles.nextStepText}>
              <Text style={styles.nextStepTitle}>{nextStep.title}</Text>
              <Text style={styles.body}>{nextStep.body}</Text>
            </View>
          </View>
          {nextStep.href ? (
            <PrimaryButton title={nextStep.actionLabel} onPress={() => router.push(nextStep.href)} />
          ) : null}
        </View>
      ) : null}

      {today ? (
        <View style={styles.card}>
          <Text style={styles.cardTitle}>Today's meals</Text>
          {today.slots.map((slot) => {
            const chosen = selectedOption(slot);
            return (
              <View key={slot.slotId} style={styles.mealRow}>
                <Text style={styles.mealIcon}>{slotIcon(slot.slotType)}</Text>
                <View style={styles.mealText}>
                  <Text style={styles.targetLabel}>{slotLabel(slot.slotType)}</Text>
                  <Text style={chosen ? styles.mealName : styles.mealPending}>
                    {chosen ? chosen.name : `${slot.options.length} options to choose from`}
                  </Text>
                </View>
              </View>
            );
          })}
          <GhostButton title="Open my plan" onPress={() => router.push('/plan')} tint={colors.green} />
        </View>
      ) : null}

      {hasProfile ? (
        <View style={styles.card}>
          <Text style={styles.cardTitle}>Progress</Text>
          <View style={styles.progressRow}>
            <View style={styles.progressItem}>
              <Text style={styles.targetLabel}>Weight</Text>
              <Text style={styles.progressValue}>
                {progress.weightKg !== null ? `${formatNumber(progress.weightKg, progress.weightKg % 1 ? 1 : 0)} kg` : '—'}
              </Text>
              <Text style={styles.footnote}>
                {progress.weightSource === 'progress' && progress.recordedOn
                  ? `Recorded ${progress.recordedOn}`
                  : 'From your profile'}
              </Text>
            </View>
            <View style={styles.progressDivider} />
            <View style={styles.progressItem}>
              <Text style={styles.targetLabel}>Goal</Text>
              <Text style={styles.progressValue}>{progress.goal ?? '—'}</Text>
            </View>
          </View>
        </View>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  center: {
    paddingVertical: 80,
    alignItems: 'center',
  },
  hero: {
    marginTop: 4,
    gap: 4,
  },
  date: {
    fontSize: 12,
    fontWeight: '700',
    color: colors.muted,
    textTransform: 'uppercase',
    letterSpacing: 1,
  },
  greeting: {
    fontSize: 30,
    fontWeight: '800',
    color: colors.text,
    letterSpacing: -0.8,
  },
  card: {
    backgroundColor: 'rgba(255,255,255,0.92)',
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 18,
    gap: 12,
  },
  cardHeader: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    gap: 8,
  },
  cardTitle: {
    fontSize: 17,
    fontWeight: '800',
    color: colors.text,
  },
  badge: {
    backgroundColor: colors.yellow,
    borderRadius: radius.pill,
    paddingHorizontal: 10,
    paddingVertical: 4,
  },
  badgeText: {
    fontSize: 12,
    fontWeight: '600',
    color: colors.warning,
  },
  targetGrid: {
    flexDirection: 'row',
    flexWrap: 'wrap',
    gap: 8,
  },
  target: {
    flexGrow: 1,
    flexBasis: '22%',
    minWidth: 70,
    borderRadius: 18,
    paddingVertical: 10,
    paddingHorizontal: 12,
    gap: 2,
  },
  targetWide: {
    flexBasis: '100%',
  },
  targetLabel: {
    fontSize: 12,
    fontWeight: '600',
    color: colors.muted,
  },
  targetValue: {
    fontSize: 17,
    fontWeight: '800',
    color: colors.text,
  },
  targetValueLarge: {
    fontSize: 26,
    letterSpacing: -0.5,
  },
  targetUnit: {
    fontSize: 12,
    fontWeight: '600',
    color: colors.muted,
  },
  footnote: {
    fontSize: 12,
    color: colors.muted,
  },
  nextStep: {
    borderRadius: radius.card,
    padding: 18,
    gap: 12,
  },
  nextStepEyebrow: {
    fontSize: 12,
    fontWeight: '700',
    color: colors.muted,
    textTransform: 'uppercase',
    letterSpacing: 1,
  },
  nextStepRow: {
    flexDirection: 'row',
    gap: 12,
    alignItems: 'flex-start',
  },
  nextStepIcon: {
    fontSize: 28,
  },
  nextStepText: {
    flex: 1,
    gap: 4,
  },
  nextStepTitle: {
    fontSize: 18,
    fontWeight: '800',
    color: colors.text,
  },
  body: {
    fontSize: 14,
    lineHeight: 20,
    color: colors.text,
  },
  mealRow: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
  },
  mealIcon: {
    fontSize: 20,
    width: 28,
    textAlign: 'center',
  },
  mealText: {
    flex: 1,
  },
  mealName: {
    fontSize: 15,
    fontWeight: '700',
    color: colors.text,
  },
  mealPending: {
    fontSize: 14,
    color: colors.muted,
  },
  progressRow: {
    flexDirection: 'row',
    alignItems: 'stretch',
    gap: 14,
  },
  progressItem: {
    flex: 1,
    gap: 2,
  },
  progressDivider: {
    width: 1,
    backgroundColor: colors.border,
  },
  progressValue: {
    fontSize: 18,
    fontWeight: '800',
    color: colors.text,
  },
});
