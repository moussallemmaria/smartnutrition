import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { getPlanningReviewStatus } from '../api/adaptivePlan';
import { listDietitianClients } from '../api/dietitianClients';
import { getCurrentMealPlan, setWaterIntakeStatus } from '../api/mealPlan';
import { schedulePlanPeriodReminder } from '../lib/planPeriodReminderScheduler';
import { getNutritionAssessmentReadiness } from '../api/nutritionAssessment';
import { getSync } from '../api/sync';
import { ScreenShell } from '../components/ScreenShell';
import {
  TONES,
  BigNumber,
  Chip,
  IconBadge,
  MealRow,
  PillButton,
  Ring,
  RoundButton,
  SectionHeader,
  Tile,
  TileLabel,
} from '../components/modern';
import { SideMenu } from '../components/SideMenu';
import { MessageBox } from '../components/ui';
import {
  buildProgressSnapshot,
  buildTodaySummary,
  countMealsDone,
  describeRenewReminder,
  describeWaterReminder,
  displayFirstName,
  formatToday,
  pickNextMeal,
  pickNextStep,
} from '../lib/homeToday';
import { todayIndex } from '../lib/mealPlanUi';
import { showDevTools } from '../lib/devFlags';
import { formatNumber } from '../lib/nutritionAssessmentUi';
import { startTimer } from '../lib/perf';
import { clearSession, loadSession } from '../session';
import { font, ui } from '../theme';

// Signed-in "Today" overview: reminders (renew plan, drink water), today's progress and
// the next meal. Every other feature is in the side menu (☰) and the bottom tab bar.
export default function Home() {
  const [state, setState] = useState({ status: 'loading' });
  const readyRef = useRef(false);
  const [menuOpen, setMenuOpen] = useState(false);
  const [waterBusy, setWaterBusy] = useState(false);
  const [notice, setNotice] = useState(null);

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
              (showDevTools()
                ? 'Home could not load. Confirm the API proxy is running (port 5228), then try again.'
                : 'Home could not load. Check your connection and try again.'),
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
    // FR-054 (changed 2026-12-08): an ended planning period no longer redirects;
    // Home shows a renew-plan reminder with a button instead.
    readyRef.current = true;
    setState({
      status: 'ready',
      session,
      sync: syncResult.sync,
      readiness: readinessResult.ok ? readinessResult.readiness : null,
      plan: planResult.ok ? planResult.plan : null,
      review: reviewResult.ok ? reviewResult.review : null,
      refreshing: false,
    });
    // FR-052. Remind the user when this planning period ends.
    if (planResult.ok && planResult.plan) schedulePlanPeriodReminder(planResult.plan);
    timer.end({ soft: keepVisible });
  }, []);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  // FR-044. Log the next planned glass straight from Home's water reminder.
  const logGlass = async (planDayId, glass) => {
    if (!planDayId || !glass || waterBusy) return;
    const session = await loadSession();
    if (!session) {
      router.replace('/sign-in?expired=1');
      return;
    }
    setWaterBusy(true);
    setNotice(null);
    const result = await setWaterIntakeStatus(session.accessToken, planDayId, glass.scheduledWaterId, 'Completed');
    setWaterBusy(false);
    if (result.unauthorized) {
      await clearSession();
      router.replace('/sign-in?expired=1');
      return;
    }
    if (!result.ok) {
      setNotice({ ...result, title: result.title || 'This glass could not be logged.' });
      return;
    }
    setState((current) =>
      current.plan
        ? {
            ...current,
            plan: {
              ...current.plan,
              days: current.plan.days.map((day) => (day.planDayId === planDayId ? { ...day, water: result.water } : day)),
            },
          }
        : current,
    );
  };

  if (state.status === 'loading') {
    return (
      <ScreenShell variant="modern">
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} />
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'error') {
    return (
      <ScreenShell variant="modern" title="Today">
        <MessageBox {...state.message} />
        <PillButton title="Try again" onPress={load} />
      </ScreenShell>
    );
  }

  if (state.status === 'dietitian') {
    const name =
      state.session?.user?.fullName || state.session?.user?.FullName || null;
    const firstName = displayFirstName(name);
    return (
      <ScreenShell variant="modern">
        <View style={styles.hero}>
          <Text style={styles.date}>{formatToday()}</Text>
          <Text style={styles.title} accessibilityRole="header">
            {firstName ? `Hi ${firstName}` : 'Welcome back'}
          </Text>
          <Text style={styles.subtitle}>
            Dietitian workspace. Use Profile for account settings, or open clients and availability
            below. Regular-user Today summaries are not shown on this account.
          </Text>
        </View>
        <Tile tone="sage" style={styles.card}>
          <TileLabel tone="sage">My clients</TileLabel>
          <Text style={styles.cardBody}>
            View assigned clients, assessments, plans, appointments, and progress
            {typeof state.clientCount === 'number' ? ` · ${state.clientCount} active` : ''}.
          </Text>
          <PillButton title="Open My clients" onPress={() => router.push('/clients')} />
        </Tile>
        <Tile tone="mist" style={styles.card}>
          <TileLabel tone="mist">My availability</TileLabel>
          <Text style={styles.cardBody}>
            Create, update, and remove open appointment windows shown on your public profile.
          </Text>
          <PillButton title="Open My availability" onPress={() => router.push('/availability')} />
        </Tile>
        <Tile tone="white" style={styles.card}>
          <TileLabel tone="white">Profile</TileLabel>
          <Text style={styles.cardBody}>
            Account details and sign-in methods. You can also open Profile from the tab bar.
          </Text>
          <PillButton title="Open Profile" onPress={() => router.push('/profile')} />
        </Tile>
      </ScreenShell>
    );
  }

  const { sync, session, readiness, plan } = state;
  const firstName = displayFirstName(sync.profile?.fullName || sync.account?.fullName || session.user?.fullName);
  const hasProfile = Boolean(sync.profile);
  const assessment = readiness?.latestAssessment ?? null;
  const renew = describeRenewReminder(state.review);
  // While a renewal is due, the reminder replaces the usual next step (which would say "create a plan").
  const nextStep = renew ? null : pickNextStep({ hasProfile, readiness, hasPlan: Boolean(plan) });
  const dayIndex = plan ? todayIndex(plan) : -1;
  const today = plan ? plan.days[dayIndex] : null;
  const summary = buildTodaySummary(today, assessment);
  const water = describeWaterReminder(today?.water);
  const nextMeal = pickNextMeal(summary.meals);
  const mealsDone = countMealsDone(summary.meals);
  const progress = buildProgressSnapshot(sync);
  const openPlan = () => router.push('/plan');

  return (
    <ScreenShell variant="modern">
      <View style={styles.topBar}>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Open menu"
          onPress={() => setMenuOpen(true)}
          hitSlop={8}
          style={({ pressed }) => [styles.menuButton, pressed && { opacity: 0.7 }]}
        >
          <Ionicons name="menu" size={22} color={ui.ink} />
        </Pressable>
        <View style={styles.dateChip}>
          <Text style={styles.dateText}>{plan ? `Day ${dayIndex + 1} of ${plan.days.length}` : formatToday()}</Text>
        </View>
      </View>

      <View>
        <Text style={styles.hello}>{firstName ? `Hi ${firstName} 👋` : 'Welcome back 👋'}</Text>
        <Text style={styles.title} accessibilityRole="header">
          Today
        </Text>
      </View>

      {renew ? (
        <ReminderRow
          tone="sand"
          iconName="notifications-outline"
          title={renew.title}
          body={renew.body}
          actionLabel={renew.actionLabel}
          onAction={() => router.push(renew.href)}
        />
      ) : null}

      {nextStep ? (
        <ReminderRow
          tone={TILE_TONE[nextStep.tint] ?? 'sage'}
          iconName="arrow-forward-circle-outline"
          title={nextStep.title}
          body={nextStep.body}
          actionLabel={nextStep.href ? nextStep.actionLabel : null}
          onAction={nextStep.href ? () => router.push(nextStep.href) : null}
        />
      ) : null}

      {water ? (
        <Tile tone="mist" style={styles.waterTile}>
          <IconBadge iconName="water-outline" tone="white" size={38} />
          <View style={styles.rowText}>
            <Text style={styles.rowTitle}>{water.title}</Text>
            <Text style={styles.rowBody}>{water.subtitle}</Text>
          </View>
          {water.done ? (
            <Chip label="Done" tone="white" />
          ) : waterBusy ? (
            <ActivityIndicator color={ui.mistInk} />
          ) : (
            <RoundButton
              label="+"
              size={36}
              accessibilityLabel="Log a glass of water"
              onPress={() => logGlass(today.planDayId, water.next)}
            />
          )}
        </Tile>
      ) : null}
      {notice ? <MessageBox {...notice} /> : null}

      {summary.hasTargets ? (
        <>
          <SectionHeader title="Today's progress" />
          <Tile tone="sage" style={styles.calorieTile} onPress={openPlan} accessibilityLabel="Open today's plan">
            <View style={styles.calorieText}>
              <BigNumber value={summary.calories.remaining.toLocaleString('en-US')} unit="kcal left" size={34} tone="sage" />
              <Text style={styles.calorieMeta}>
                {summary.calories.eaten.toLocaleString('en-US')} eaten of {summary.calories.target.toLocaleString('en-US')}
              </Text>
              {summary.meals.length ? (
                <Text style={styles.calorieMeta}>
                  {mealsDone} of {summary.meals.length} meals done
                </Text>
              ) : null}
            </View>
            <Ring percent={summary.calories.percent} size={80} label={`${summary.calories.percent}%`} />
          </Tile>

          <View style={styles.macroRow}>
            {summary.macros.map((macro) => {
              const percent = macro.target ? Math.min(100, Math.round((macro.eaten / macro.target) * 100)) : 0;
              return (
                <Tile key={macro.key} tone={macro.tone} style={styles.macroTile}>
                  <TileLabel tone={macro.tone}>{macro.label}</TileLabel>
                  <Text style={styles.macroValue}>
                    {macro.eaten}
                    <Text style={styles.macroTarget}> / {macro.target} g</Text>
                  </Text>
                  <View style={styles.bar}>
                    <View style={[styles.barFill, { width: `${percent}%`, backgroundColor: TONES[macro.tone]?.ink ?? ui.ink }]} />
                  </View>
                </Tile>
              );
            })}
          </View>
          {assessment?.isOutdated ? (
            <Text style={styles.note}>Your targets need an update after your last profile change.</Text>
          ) : null}
        </>
      ) : null}

      {plan ? (
        <>
          <SectionHeader title="Up next" actionLabel="Open plan" onAction={openPlan} />
          {summary.isFreeDay ? (
            <Tile tone="mist">
              <Text style={styles.rowTitle}>🌿 Free day</Text>
              <Text style={styles.rowBody}>No meal schedule today. Keep tracking water, food photos and activity.</Text>
            </Tile>
          ) : nextMeal ? (
            <MealRow
              iconName={nextMeal.iconName}
              iconTone={nextMeal.tone}
              title={nextMeal.label}
              subtitle={nextMeal.subtitle}
              onPress={openPlan}
              accessibilityLabel={`Next: ${nextMeal.label}, ${nextMeal.subtitle}`}
              right={<MealState state={nextMeal.state} />}
            />
          ) : summary.meals.length ? (
            <MealRow
              iconName="checkmark-done-outline"
              iconTone="sage"
              title="All meals done today"
              subtitle="Nice work. See you tomorrow."
              onPress={openPlan}
            />
          ) : null}
        </>
      ) : null}

      {hasProfile ? (
        <Tile style={styles.progressTile} onPress={() => router.push('/progress')} accessibilityLabel="Open progress">
          <View style={styles.progressItem}>
            <View style={styles.progressLabel}>
              <Ionicons name="scale-outline" size={14} color={ui.muted} />
              <TileLabel>Weight</TileLabel>
            </View>
            <Text style={styles.progressValue}>
              {progress.weightKg !== null ? `${formatNumber(progress.weightKg, progress.weightKg % 1 ? 1 : 0)} kg` : '—'}
            </Text>
          </View>
          <View style={styles.progressDivider} />
          <View style={styles.progressItem}>
            <View style={styles.progressLabel}>
              <Ionicons name="flag-outline" size={14} color={ui.muted} />
              <TileLabel>Goal</TileLabel>
            </View>
            <Text style={styles.goalValue} numberOfLines={1}>
              {progress.goal ?? '—'}
            </Text>
          </View>
          <Ionicons name="chevron-forward" size={16} color={ui.faint} />
        </Tile>
      ) : null}

      <SideMenu visible={menuOpen} onClose={() => setMenuOpen(false)} name={firstName} />
    </ScreenShell>
  );
}

// Old pastel names from pickNextStep → calm tile tones.
const TILE_TONE = { yellow: 'sand', green: 'sage', peach: 'blush', pink: 'blush', lavender: 'lavender', blue: 'mist' };

// A slim reminder: icon, short text, and a small dark button on the right.
function ReminderRow({ tone, iconName, title, body, actionLabel, onAction }) {
  return (
    <Tile tone={tone} style={styles.reminder} accessibilityLabel={title}>
      <IconBadge iconName={iconName} tone="white" size={38} />
      <View style={styles.rowText}>
        <Text style={styles.rowTitle}>{title}</Text>
        {body ? <Text style={styles.rowBody}>{body}</Text> : null}
      </View>
      {actionLabel && onAction ? (
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={actionLabel}
          onPress={onAction}
          hitSlop={6}
          style={({ pressed }) => [styles.smallButton, pressed && { opacity: 0.8 }]}
        >
          <Text style={styles.smallButtonText}>{actionLabel}</Text>
        </Pressable>
      ) : null}
    </Tile>
  );
}

function MealState({ state }) {
  if (state === 'done') return <Chip label="Done" tone="sage" />;
  if (state === 'skipped') return <Chip label="Skipped" tone="blush" />;
  if (state === 'ordering') return <Chip label="Order out" tone="sand" />;
  if (state === 'chosen') return <RoundButton label="✓" variant="outline" />;
  return <RoundButton label="+" />;
}

const styles = StyleSheet.create({
  center: { paddingVertical: 80, alignItems: 'center' },
  hero: { gap: 6, paddingTop: 4, paddingBottom: 8 },
  date: { fontFamily: font.medium, fontSize: 12, color: ui.muted },
  subtitle: { fontFamily: font.regular, fontSize: 14, lineHeight: 20, color: ui.inkSoft },
  card: { gap: 8, paddingVertical: 14, paddingHorizontal: 14, marginTop: 10 },
  cardBody: { fontFamily: font.regular, fontSize: 13, lineHeight: 18, color: ui.inkSoft },
  topBar: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between' },
  menuButton: {
    width: 42,
    height: 42,
    borderRadius: 21,
    backgroundColor: ui.card,
    borderWidth: 1,
    borderColor: ui.line,
    alignItems: 'center',
    justifyContent: 'center',
  },
  dateChip: {
    backgroundColor: ui.card,
    borderWidth: 1,
    borderColor: ui.line,
    borderRadius: 999,
    paddingHorizontal: 12,
    paddingVertical: 6,
  },
  dateText: { fontFamily: font.medium, fontSize: 12, color: ui.muted },
  hello: { fontFamily: font.medium, fontSize: 14, color: ui.muted },
  title: { fontFamily: font.heavy, fontSize: 30, color: ui.ink, letterSpacing: -0.8, lineHeight: 36 },
  reminder: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 12 },
  rowText: { flex: 1, gap: 2 },
  rowTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  rowBody: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.inkSoft },
  smallButton: { backgroundColor: ui.ink, borderRadius: 999, paddingHorizontal: 14, paddingVertical: 8 },
  smallButtonText: { fontFamily: font.semibold, fontSize: 13, color: ui.card },
  waterTile: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 12 },
  calorieTile: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', paddingVertical: 16 },
  calorieText: { flex: 1, gap: 2 },
  calorieMeta: { fontFamily: font.medium, fontSize: 12, color: ui.sageInk },
  macroRow: { flexDirection: 'row', gap: 8 },
  macroTile: { flex: 1, paddingVertical: 12, paddingHorizontal: 12, gap: 4 },
  macroValue: { fontFamily: font.bold, fontSize: 18, color: ui.ink },
  macroTarget: { fontFamily: font.medium, fontSize: 11, color: ui.muted },
  bar: { height: 5, borderRadius: 3, backgroundColor: 'rgba(255,255,255,0.7)', overflow: 'hidden', marginTop: 2 },
  barFill: { height: 5, borderRadius: 3 },
  note: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  progressTile: { flexDirection: 'row', alignItems: 'center', gap: 14 },
  progressItem: { flex: 1, gap: 2 },
  progressLabel: { flexDirection: 'row', alignItems: 'center', gap: 4 },
  progressDivider: { width: 1, alignSelf: 'stretch', backgroundColor: ui.line },
  progressValue: { fontFamily: font.bold, fontSize: 18, color: ui.ink },
  goalValue: { fontFamily: font.semibold, fontSize: 15, color: ui.ink },
});
