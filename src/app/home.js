import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Image, Pressable, StyleSheet, Text, useWindowDimensions, View } from 'react-native';
import { getPlanningReviewStatus } from '../api/adaptivePlan';
import { listManagedClinics } from '../api/clinicAdmin';
import { listDietitianClients } from '../api/dietitianClients';
import { getCurrentMealPlan, setWaterIntakeStatus } from '../api/mealPlan';
import { getPremiumOverview } from '../api/premiumSubscription';
import { describeRenewalReminder } from '../lib/premiumSubscriptionUi';
import { schedulePlanPeriodReminder } from '../lib/planPeriodReminderScheduler';
import { getNutritionAssessmentReadiness } from '../api/nutritionAssessment';
import { getSync } from '../api/sync';
import { ClinicAdminHome } from '../components/ClinicAdminHome';
import { SystemAdminHome } from '../components/SystemAdminHome';
import { getPlatformFeeSchedule } from '../api/platformFees';
import { getDietitianApplicationStatus } from '../api/dietitianApplications';
import { hasApplicationDraft } from '../lib/dietitianApplicationDraftStore';
import { ScreenShell } from '../components/ScreenShell';
import { PillButton, Ring, Tile, TileLabel, TONES } from '../components/modern';
import { dishPhotoFor, otherMealPhotoFor } from '../components/mealPhotos';
import { SideMenu } from '../components/SideMenu';
import { MessageBox } from '../components/ui';
import {
  buildTodaySummary,
  countMealsDone,
  describeRenewReminder,
  describeWaterReminder,
  displayFirstName,
  formatToday,
  greetingFor,
  pickNextMeal,
  pickNextStep,
} from '../lib/homeToday';
import { todayIndex, usablePlan } from '../lib/mealPlanUi';
import { showDevTools } from '../lib/devFlags';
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
  // Home never scrolls (2026-12-09). Shorter phones (iPhone SE and similar) get a tighter layout.
  const { height } = useWindowDimensions();
  const compact = height < 760;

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
      // FR-071: clinic administrators get their clinic dashboard, never the Regular User Today screen.
      const clinicsResult = await listManagedClinics(session.accessToken);
      if (clinicsResult.unauthorized) {
        await clearSession();
        router.replace('/sign-in?expired=1');
        return;
      }
      if (clinicsResult.ok) {
        readyRef.current = true;
        setState({ status: 'clinicAdmin', session, clinics: clinicsResult.clinics });
        timer.end({ sync: 'clinic-admin-hub' });
        return;
      }
      // FR-075: the System Administrator (stored role Admin) gets the platform fee workspace. The server decides the
      // role; any other account is refused there and keeps the error below.
      const adminResult = clinicsResult.forbidden ? await getPlatformFeeSchedule(session.accessToken) : { ok: false };
      if (adminResult.unauthorized) {
        await clearSession();
        router.replace('/sign-in?expired=1');
        return;
      }
      if (adminResult.ok) {
        readyRef.current = true;
        setState({ status: 'systemAdmin', session });
        timer.end({ sync: 'system-admin-hub' });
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

    // FR-076: an account with no SmartNutrition profile may be a dietitian applicant (registered for review, or
    // with professional details saved before e-mail confirmation). Applicants see their application, never the
    // Regular User onboarding. The server decides; a plain new account continues as before.
    if (!syncResult.sync?.profile) {
      const application = await getDietitianApplicationStatus(session.accessToken);
      if (application.unauthorized) {
        await clearSession();
        router.replace('/sign-in?expired=1');
        return;
      }
      if (
        application.ok
        && (application.value.accountState === 'Application'
          || (application.value.accountState === 'None' && (await hasApplicationDraft(session.user?.email))))
      ) {
        timer.end({ sync: 'dietitian-applicant' });
        router.replace('/dietitian-application');
        return;
      }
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

    const [readinessResult, planResult, reviewResult, premiumResult] = await Promise.all([
      getNutritionAssessmentReadiness(session.accessToken),
      getCurrentMealPlan(session.accessToken),
      getPlanningReviewStatus(session.accessToken),
      // FR-083 M5: best effort. A failure only hides the Premium renewal reminder.
      getPremiumOverview(session.accessToken).catch(() => null),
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
    // Same rule as the Plan screen: a plan with no days is shown as "no plan yet".
    const currentPlan = planResult.ok ? usablePlan(planResult.plan) : null;
    setState({
      status: 'ready',
      session,
      sync: syncResult.sync,
      readiness: readinessResult.ok ? readinessResult.readiness : null,
      plan: currentPlan,
      review: reviewResult.ok ? reviewResult.review : null,
      premium: premiumResult?.ok ? premiumResult.value : null,
      refreshing: false,
    });
    // FR-052. Remind the user when this planning period ends.
    if (currentPlan) schedulePlanPeriodReminder(currentPlan);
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

  if (state.status === 'systemAdmin') {
    return <SystemAdminHome session={state.session} />;
  }

  if (state.status === 'clinicAdmin') {
    return <ClinicAdminHome session={state.session} clinics={state.clinics} onRetry={load} />;
  }

  if (state.status === 'dietitian') {
    const name =
      state.session?.user?.fullName || state.session?.user?.FullName || null;
    const firstName = displayFirstName(name);
    return (
      <ScreenShell variant="modern">
        <View style={styles.dietitianHero}>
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
        <Tile tone="lavender" style={styles.card}>
          <TileLabel tone="lavender">My appointments</TileLabel>
          <Text style={styles.cardBody}>
            Open every booking for your dietitian account — Booked, PendingDeposit, and other
            statuses — without opening a client first.
          </Text>
          <PillButton title="Open My appointments" onPress={() => router.push('/appointments')} />
        </Tile>
        <Tile tone="mist" style={styles.card}>
          <TileLabel tone="mist">My availability</TileLabel>
          <Text style={styles.cardBody}>
            Create, update, and remove open appointment windows shown on your public profile.
          </Text>
          <PillButton title="Open My availability" onPress={() => router.push('/availability')} />
        </Tile>
        <Tile tone="sage" style={styles.card}>
          <TileLabel tone="sage">Consultation price</TileLabel>
          <Text style={styles.cardBody}>
            Set, update, or clear the one price users pay for online and in-person consultations.
          </Text>
          <PillButton title="Open Consultation price" onPress={() => router.push('/consultation-price')} />
        </Tile>
        <Tile tone="mist" style={styles.card}>
          <TileLabel tone="mist">Professional profile</TileLabel>
          <Text style={styles.cardBody}>
            Independent or clinic member, verification status, specialization, languages and visit modes.
          </Text>
          <PillButton title="Open Professional profile" onPress={() => router.push('/dietitian-profile')} />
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
  // FR-083 M5: only while the server says renewal is open; gone after renewing or cancelling renewal.
  const premiumRenewal = describeRenewalReminder(state.premium);
  // While a renewal is due, the reminder replaces the usual next step (which would say "create a plan").
  const nextStep = renew ? null : pickNextStep({ hasProfile, readiness, hasPlan: Boolean(plan) });
  const dayIndex = plan ? todayIndex(plan) : -1;
  const today = plan ? plan.days[dayIndex] : null;
  const summary = buildTodaySummary(today, assessment);
  const water = describeWaterReminder(today?.water);
  const nextMeal = pickNextMeal(summary.meals);
  const mealsDone = countMealsDone(summary.meals);
  const openPlan = () => router.push('/plan');
  const dayLabel = plan ? `Day ${dayIndex + 1} of ${plan.days.length}` : null;
  const heroMeta = summary.isFreeDay
    ? `Free day · ${dayLabel}`
    : [summary.hasTargets ? `${summary.calories.target.toLocaleString('en-US')} kcal` : null, dayLabel].filter(Boolean).join(' · ');
  const protein = summary.macros.find((macro) => macro.key === 'protein');
  const waterDone = Number(today?.water?.completedCount) || 0;
  const waterTotal = Number(today?.water?.totalCount) || 0;
  // When the plan period has ended, the plan card becomes the renew reminder (no extra row).
  const heroRenew = plan && renew ? renew : null;
  const ringSize = compact ? 80 : 116;

  return (
    <ScreenShell variant="modern" disableContentScroll>
      <View style={styles.topBar}>
        {/* The menu button sits on the left, the same side the menu slides in from. */}
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Open menu"
          onPress={() => setMenuOpen(true)}
          hitSlop={8}
          style={({ pressed }) => [styles.menuButton, pressed && { opacity: 0.7 }]}
        >
          <Ionicons name="menu" size={22} color={ui.ink} />
        </Pressable>
        <View style={styles.greeting}>
          <Text style={styles.hello} accessibilityRole="header" numberOfLines={1} adjustsFontSizeToFit minimumFontScale={0.8}>
            {greetingFor()}
            {firstName ? `, ${firstName}` : ''} 👋
          </Text>
          {compact ? null : <Text style={styles.helloSub}>Stay consistent with your goals.</Text>}
        </View>
      </View>

      {renew && !plan ? (
        <ReminderRow
          iconName="refresh-outline"
          title={renew.title}
          body={renew.body}
          actionLabel={renew.actionLabel}
          onAction={() => router.push(renew.href)}
        />
      ) : null}

      {premiumRenewal ? (
        <ReminderRow
          iconName="star-outline"
          title={premiumRenewal.title}
          body={premiumRenewal.body}
          actionLabel={premiumRenewal.actionLabel}
          onAction={() => router.push(premiumRenewal.href)}
        />
      ) : null}

      {nextStep ? (
        <ReminderRow
          iconName="arrow-forward-circle-outline"
          title={nextStep.title}
          body={nextStep.body}
          actionLabel={nextStep.href ? nextStep.actionLabel : null}
          onAction={nextStep.href ? () => router.push(nextStep.href) : null}
        />
      ) : null}

      {plan ? (
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={heroRenew ? `${heroRenew.title}. ${heroRenew.actionLabel}` : `Today's plan, ${heroMeta}. View meal plan`}
          onPress={heroRenew ? () => router.push(heroRenew.href) : openPlan}
          style={({ pressed }) => [styles.hero, compact && styles.heroCompact, pressed && { opacity: 0.92 }]}
        >
          <View style={styles.heroShape} />
          <View style={styles.heroText}>
            <Text style={[styles.heroTitle, (compact || heroRenew) && styles.heroTitleSmall]} numberOfLines={2}>
              {heroRenew ? heroRenew.title : "Today's plan"}
            </Text>
            <Text style={[styles.heroMeta, compact && styles.heroMetaCompact]} numberOfLines={heroRenew ? 3 : 2}>
              {heroRenew ? heroRenew.body : heroMeta}
            </Text>
            <View style={[styles.heroButton, compact && styles.heroButtonCompact]}>
              <Text style={styles.heroButtonText}>{heroRenew ? heroRenew.actionLabel : 'View meal plan'}</Text>
              <Ionicons name="arrow-forward" size={15} color={ui.card} />
            </View>
          </View>
          <Image source={otherMealPhotoFor(nextMeal?.label)} style={[styles.heroPhoto, compact && styles.heroPhotoCompact]} resizeMode="cover" />
        </Pressable>
      ) : null}

      {summary.hasTargets ? (
        <>
          {compact ? null : (
            <Text style={styles.section} accessibilityRole="header">
              Your progress today
            </Text>
          )}
          <View style={[styles.progressCard, compact && styles.cardCompact]}>
            <View style={[styles.ringWrap, { width: ringSize, height: ringSize }]}>
              <Ring percent={summary.calories.percent} size={ringSize} stroke={compact ? 9 : 11} color={ui.sageInk} track={ui.sageTrack} />
              <View style={styles.ringCenter} pointerEvents="none">
                <Text style={[styles.ringValue, compact && styles.ringValueCompact]}>{summary.calories.eaten.toLocaleString('en-US')}</Text>
                <Text style={styles.ringUnit}>/ {summary.calories.target.toLocaleString('en-US')} kcal</Text>
              </View>
            </View>
            <View style={[styles.statList, compact && styles.statListCompact]}>
              {protein ? (
                <StatBar tone="blush" iconName="restaurant-outline" label="Protein" value={`${protein.eaten} / ${protein.target} g`} part={protein.eaten} whole={protein.target} />
              ) : null}
              {waterTotal ? (
                <StatBar
                  tone="mist"
                  iconName="water-outline"
                  label="Water"
                  value={`${waterDone} / ${waterTotal}`}
                  part={waterDone}
                  whole={waterTotal}
                  action={
                    water && !water.done ? (
                      waterBusy ? (
                        <ActivityIndicator size="small" color={ui.mistInk} />
                      ) : (
                        <Pressable
                          accessibilityRole="button"
                          accessibilityLabel="Log a glass of water"
                          hitSlop={8}
                          onPress={() => logGlass(today.planDayId, water.next)}
                        >
                          <Ionicons name="add-circle" size={20} color={ui.mistInk} />
                        </Pressable>
                      )
                    ) : null
                  }
                />
              ) : null}
              {summary.meals.length ? (
                <StatBar tone="sand" iconName="checkmark-done-outline" label="Meals" value={`${mealsDone} / ${summary.meals.length}`} part={mealsDone} whole={summary.meals.length} />
              ) : null}
            </View>
          </View>
          {assessment?.isOutdated ? (
            <Text style={styles.note}>Your targets need an update after your last profile change.</Text>
          ) : null}
        </>
      ) : null}
      {notice ? <MessageBox {...notice} /> : null}

      {hasProfile ? (
        <View style={styles.quickRow}>
          {QUICK_ACTIONS.map((action) => (
            <Pressable
              key={action.key}
              accessibilityRole="button"
              accessibilityLabel={action.label}
              onPress={() => router.push(action.href)}
              style={({ pressed }) => [styles.quick, { backgroundColor: TONES[action.tone].bg }, compact && styles.quickCompact, pressed && { opacity: 0.75 }]}
            >
              <Ionicons name={action.iconName} size={compact ? 20 : 24} color={TONES[action.tone].ink} />
              <Text style={[styles.quickLabel, compact && styles.quickLabelCompact]} numberOfLines={2}>
                {action.label}
              </Text>
            </Pressable>
          ))}
        </View>
      ) : null}

      {plan && !summary.isFreeDay && summary.meals.length ? (
        <>
          {compact ? null : (
            <View style={styles.sectionRow}>
              <Text style={styles.section} accessibilityRole="header">
                Your next meal
              </Text>
              <Pressable accessibilityRole="button" accessibilityLabel="Open meal plan" onPress={openPlan} hitSlop={8} style={styles.sectionLink}>
                <Text style={styles.sectionLinkText}>{nextMeal ? nextMeal.label : 'Plan'}</Text>
                <Ionicons name="chevron-forward" size={15} color={ui.muted} />
              </Pressable>
            </View>
          )}
          {nextMeal ? (
            <Pressable
              accessibilityRole="button"
              accessibilityLabel={`Next: ${nextMeal.label}, ${nextMeal.subtitle}`}
              onPress={openPlan}
              style={({ pressed }) => [styles.mealCard, compact && styles.cardCompact, pressed && { opacity: 0.85 }]}
            >
              <Image source={dishPhotoFor(nextMeal.dish?.name, nextMeal.label)} style={[styles.mealPhoto, compact && styles.mealPhotoCompact]} resizeMode="cover" />
              <View style={styles.mealText}>
                <Text style={styles.mealName} numberOfLines={1}>
                  {nextMeal.dish?.name ?? nextMeal.label}
                </Text>
                <Text style={styles.mealMeta} numberOfLines={1}>
                  {compact ? `Up next · ${nextMeal.label} · ` : ''}
                  {nextMeal.dish ? `${nextMeal.dish.calories} kcal` : nextMeal.subtitle}
                </Text>
                {nextMeal.dish ? (
                  <View style={styles.chipRow}>
                    <MacroChip tone="blush" letter="P" grams={nextMeal.dish.proteinG} />
                    <MacroChip tone="lavender" letter="C" grams={nextMeal.dish.carbsG} />
                    <MacroChip tone="sand" letter="F" grams={nextMeal.dish.fatG} />
                  </View>
                ) : null}
              </View>
            </Pressable>
          ) : (
            <Pressable accessibilityRole="button" onPress={openPlan} style={styles.mealCard}>
              <View style={[styles.mealPhoto, styles.doneBadge]}>
                <Ionicons name="checkmark-done" size={28} color={ui.sageInk} />
              </View>
              <View style={styles.mealText}>
                <Text style={styles.mealName}>All meals done today</Text>
                <Text style={styles.mealMeta}>Nice work. See you tomorrow.</Text>
              </View>
            </Pressable>
          )}
        </>
      ) : null}

      <SideMenu visible={menuOpen} onClose={() => setMenuOpen(false)} name={firstName} />
    </ScreenShell>
  );
}

// Home look (2026-12-09): the layout of the photo design, in the calm tile colors:
// pastel tiles (sage, sand, blush, mist, lavender), dark ink buttons, meal-type photos.
const ACCENT = ui.ink;

const QUICK_ACTIONS = [
  { key: 'food', iconName: 'restaurant-outline', label: 'Log food', href: '/food-photo', tone: 'blush' },
  { key: 'water', iconName: 'water-outline', label: 'Water reminder', href: '/water-reminders', tone: 'mist' },
  { key: 'activity', iconName: 'barbell-outline', label: 'Activity', href: '/activity-tracking', tone: 'sage' },
  { key: 'progress', iconName: 'stats-chart-outline', label: 'Progress', href: '/progress', tone: 'lavender' },
];

// A slim reminder: icon, short text, and a small green button on the right.
function ReminderRow({ iconName, title, body, actionLabel, onAction }) {
  return (
    <View style={styles.reminder} accessibilityLabel={title}>
      <View style={styles.reminderIcon}>
        <Ionicons name={iconName} size={18} color={ui.sandInk} />
      </View>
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
    </View>
  );
}

function StatBar({ tone = 'sage', iconName, label, value, part, whole, action }) {
  const percent = whole ? Math.min(100, Math.round((part / whole) * 100)) : 0;
  const colors = TONES[tone] ?? TONES.sage;
  return (
    <View style={styles.stat}>
      <View style={styles.statIcon}>
        <Ionicons name={iconName} size={15} color={colors.ink} />
      </View>
      <View style={styles.statBody}>
        <View style={styles.statHead}>
          <Text style={styles.statLabel}>{label}</Text>
          <View style={styles.statValueRow}>
            <Text style={styles.statValue}>{value}</Text>
            {action}
          </View>
        </View>
        <View style={styles.bar}>
          <View style={[styles.barFill, { width: `${percent}%`, backgroundColor: colors.ink }]} />
        </View>
      </View>
    </View>
  );
}

function MacroChip({ tone, letter, grams }) {
  const colors = TONES[tone] ?? TONES.sage;
  return (
    <View style={[styles.chip, { backgroundColor: colors.bg }]}>
      <Text style={styles.chipText}>
        <Text style={[styles.chipLetter, { color: colors.ink }]}>{letter}</Text> {grams} g
      </Text>
    </View>
  );
}

const styles = StyleSheet.create({
  center: { paddingVertical: 80, alignItems: 'center' },
  dietitianHero: { gap: 6, paddingTop: 4, paddingBottom: 8 },
  date: { fontFamily: font.medium, fontSize: 12, color: ui.muted },
  title: { fontFamily: font.heavy, fontSize: 30, color: ui.ink, letterSpacing: -0.8, lineHeight: 36 },
  subtitle: { fontFamily: font.regular, fontSize: 14, lineHeight: 20, color: ui.inkSoft },
  card: { gap: 8, paddingVertical: 14, paddingHorizontal: 14, marginTop: 10 },
  cardBody: { fontFamily: font.regular, fontSize: 13, lineHeight: 18, color: ui.inkSoft },
  topBar: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 12 },
  greeting: { flex: 1, gap: 2 },
  hello: { fontFamily: font.bold, fontSize: 22, color: ui.ink, letterSpacing: -0.4 },
  helloSub: { fontFamily: font.regular, fontSize: 13, color: ui.muted },
  menuButton: {
    width: 44,
    height: 44,
    borderRadius: 14,
    backgroundColor: ui.card,
    borderWidth: 1,
    borderColor: ui.line,
    alignItems: 'center',
    justifyContent: 'center',
  },
  reminder: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
    backgroundColor: ui.sand,
    borderRadius: 18,
    paddingVertical: 12,
    paddingHorizontal: 14,
  },
  reminderIcon: { width: 34, height: 34, borderRadius: 11, backgroundColor: ui.card, alignItems: 'center', justifyContent: 'center' },
  rowText: { flex: 1, gap: 2 },
  rowTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  rowBody: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.inkSoft },
  smallButton: { backgroundColor: ACCENT, borderRadius: 999, paddingHorizontal: 14, paddingVertical: 8 },
  smallButtonText: { fontFamily: font.semibold, fontSize: 13, color: ui.card },
  heroCompact: { minHeight: 0, paddingVertical: 12 },
  heroMetaCompact: { fontSize: 12, lineHeight: 16 },
  quickLabelCompact: { fontSize: 10 },
  heroTitleSmall: { fontSize: 18, letterSpacing: -0.3 },
  heroButtonCompact: { marginTop: 8, paddingVertical: 8 },
  heroPhotoCompact: { width: 80, height: 80, borderRadius: 40 },
  cardCompact: { padding: 10 },
  ringValueCompact: { fontSize: 17 },
  statListCompact: { gap: 7 },
  quickCompact: { paddingVertical: 8, gap: 3, borderRadius: 14 },
  mealPhotoCompact: { width: 52, height: 52, borderRadius: 12 },
  hero: {
    flexDirection: 'row',
    alignItems: 'center',
    backgroundColor: ui.sand,
    borderRadius: 26,
    paddingVertical: 18,
    paddingLeft: 20,
    paddingRight: 14,
    overflow: 'hidden',
    minHeight: 140,
  },
  heroShape: {
    position: 'absolute',
    right: -60,
    top: -40,
    width: 240,
    height: 260,
    borderRadius: 130,
    backgroundColor: 'rgba(255,255,255,0.45)',
  },
  heroText: { flex: 1, gap: 4 },
  heroTitle: { fontFamily: font.bold, fontSize: 24, color: ui.ink, letterSpacing: -0.5 },
  heroMeta: { fontFamily: font.regular, fontSize: 13, color: ui.inkSoft },
  heroButton: {
    marginTop: 10,
    alignSelf: 'flex-start',
    flexDirection: 'row',
    alignItems: 'center',
    gap: 8,
    backgroundColor: ACCENT,
    borderRadius: 999,
    paddingHorizontal: 16,
    paddingVertical: 10,
  },
  heroButtonText: { fontFamily: font.semibold, fontSize: 13, color: ui.card },
  heroPhoto: { width: 112, height: 112, borderRadius: 56, borderWidth: 4, borderColor: ui.card },
  section: { fontFamily: font.bold, fontSize: 17, color: ui.ink, letterSpacing: -0.3, marginBottom: -6 },
  sectionRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginBottom: -6 },
  sectionLink: { flexDirection: 'row', alignItems: 'center', gap: 2 },
  sectionLinkText: { fontFamily: font.medium, fontSize: 13, color: ui.muted },
  progressCard: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 16,
    backgroundColor: ui.sage,
    borderRadius: 24,
    padding: 16,
  },
  ringWrap: { alignItems: 'center', justifyContent: 'center' },
  ringCenter: { position: 'absolute', top: 0, right: 0, bottom: 0, left: 0, alignItems: 'center', justifyContent: 'center' },
  ringValue: { fontFamily: font.bold, fontSize: 24, color: ui.ink, letterSpacing: -0.6 },
  ringUnit: { fontFamily: font.regular, fontSize: 11, color: ui.muted },
  statList: { flex: 1, gap: 14, borderLeftWidth: 1, borderLeftColor: ui.sageTrack, paddingLeft: 14 },
  stat: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  statIcon: { width: 28, height: 28, borderRadius: 14, backgroundColor: ui.card, alignItems: 'center', justifyContent: 'center' },
  statBody: { flex: 1, gap: 6 },
  statHead: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 6 },
  statLabel: { fontFamily: font.semibold, fontSize: 12, color: ui.ink },
  statValueRow: { flexDirection: 'row', alignItems: 'center', gap: 4 },
  statValue: { fontFamily: font.medium, fontSize: 11, color: ui.inkSoft },
  bar: { height: 6, borderRadius: 3, backgroundColor: 'rgba(255,255,255,0.75)', overflow: 'hidden' },
  barFill: { height: 6, borderRadius: 3 },
  note: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  quickRow: { flexDirection: 'row', gap: 10 },
  quick: {
    flex: 1,
    alignItems: 'center',
    gap: 8,
    borderRadius: 18,
    paddingVertical: 14,
    paddingHorizontal: 4,
  },
  quickLabel: { fontFamily: font.medium, fontSize: 11, color: ui.ink, textAlign: 'center' },
  mealCard: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 14,
    backgroundColor: ui.card,
    borderWidth: 1,
    borderColor: ui.line,
    borderRadius: 22,
    padding: 12,
  },
  mealPhoto: { width: 72, height: 72, borderRadius: 16, backgroundColor: ui.line },
  doneBadge: { alignItems: 'center', justifyContent: 'center' },
  mealText: { flex: 1, gap: 3 },
  mealName: { fontFamily: font.semibold, fontSize: 15, color: ui.ink },
  mealMeta: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  chipRow: { flexDirection: 'row', gap: 6, marginTop: 4 },
  chip: { borderRadius: 8, paddingHorizontal: 8, paddingVertical: 3 },
  chipText: { fontFamily: font.medium, fontSize: 11, color: ui.inkSoft },
  chipLetter: { fontFamily: font.bold },
});
