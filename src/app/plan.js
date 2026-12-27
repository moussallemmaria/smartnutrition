import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useState } from 'react';
import { ActivityIndicator, Image, Modal, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import { getPlanningReviewStatus } from '../api/adaptivePlan';
import { getNutritionAssessmentReadiness } from '../api/nutritionAssessment';
import { toggleFavorite } from '../api/favorites';
import {
  generateMealPlan,
  getCurrentMealPlan,
  getMealPlanSettings,
  requestNewOptions,
  selectMeal,
  setFlexibleDay,
  setMealSlotStatus,
  setPreparationMode,
  setWaterIntakeStatus,
} from '../api/mealPlan';
import { getSlotRestaurantDishes } from '../api/restaurants';
import { schedulePlanPeriodReminder } from '../lib/planPeriodReminderScheduler';
import { notifyNewPlan, syncPlanNotificationsForSession } from '../lib/planNotificationScheduler';
import { ScreenShell } from '../components/ScreenShell';
import { dishPhotoFor, restaurantDishPhotoFor } from '../components/mealPhotos';
import { Chip, InfoNote, MealThumb, PillButton, PillToggle, SHEET_ACCENT, SHEET_ACCENT_INK, SHEET_ACCENT_LINE, TextLink, TextLinks, TONES, Tile } from '../components/modern';
import { ProcessingState } from '../components/ProcessingState';
import { MessageBox } from '../components/ui';
import { shouldLockMainApp } from '../lib/adaptivePlanUi';
import { favoriteHeartGlyph, favoriteHeartLabel } from '../lib/favoritesUi';
import {
  PREPARATION_MODES,
  canSwap,
  describeDayModification,
  dietitianNotice,
  dayRelation,
  isRestaurantSlot,
  describeNewOptionsPrompt,
  isoDate,
  describeSwapStatus,
  formatDayChip,
  formatPlanRange,
  slotIcon,
  slotLabel,
  todayIndex,
  usablePlan,
  withSlot,
  describeMealChangeLimit,
  MEAL_CHANGE_PREMIUM_ROUTE,
} from '../lib/mealPlanUi';
import {
  clearPendingSlot,
  confirmLabel,
  dayTotalsWithPending,
  selectionPresentation,
  statusTag,
  withPendingSelection,
} from '../lib/mealSelectionUi';
import {
  canMarkCompleted,
  canUndoCompletion,
  completionLabel,
  completionTag,
  dayCompletedTotals,
  isSlotCompleted,
} from '../lib/mealTrackingUi';
import {
  canCompleteWater,
  canUndoWater,
  formatGlassAmount,
  isWaterCompleted,
  personalizedWaterTargetLabel,
  resolveDayWaterTargetMl,
  waterPercent,
  waterProgressLabel,
  withDayWater,
} from '../lib/waterTrackingUi';
import { formatNumber } from '../lib/nutritionAssessmentUi';
import { dayMark, describeMealRow, macroLine, needsChoice, orderedGlasses } from '../lib/planDayUi';
import { activePicks, restaurantSlotIds, toPickRecord } from '../lib/restaurantPicks';
import { describeSlotExclusions, dishCaloriesLabel, dishPrimaryTitle, formatPrice } from '../lib/restaurantUi';
import { clearRestaurantPick, loadRestaurantPicks, saveRestaurantPick } from '../restaurantPickStore';
import { clearSession, loadSession } from '../session';
import { font, ui, uiRadius } from '../theme';

// Line icon per meal (same as Home); unknown types fall back to the emoji.
const SLOT_ICONS = {
  Breakfast: 'cafe-outline',
  Lunch: 'leaf-outline',
  Dinner: 'restaurant-outline',
  Snack: 'nutrition-outline',
  Drink: 'water-outline',
};

// Calm tile tone per meal (same as Home).
const SLOT_TONES = {
  Breakfast: 'sand',
  Lunch: 'sage',
  Dinner: 'lavender',
  Snack: 'blush',
  Drink: 'mist',
};

// FR-010 to FR-017: create a plan, view each day's schedule, choose one of the
// suggested options for each meal (free, can be changed), and ask for new
// options for a meal (one free change per day; more need Premium).
export default function PlanScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [days, setDays] = useState(7);
  const [dayIndex, setDayIndex] = useState(0);
  const [busy, setBusy] = useState(false);
  const [favoriteBusyMealId, setFavoriteBusyMealId] = useState(null);
  const [notice, setNotice] = useState(null);
  // FR-082. The previous plan expired because the targets changed; shown only while there is no plan.
  const [expiredPlan, setExpiredPlan] = useState(null);
  const noPlan = !(state.status === 'plan' && state.plan?.days?.length) && state.status !== 'loading';
  useEffect(() => {
    if (!noPlan) {
      setExpiredPlan(null);
      return undefined;
    }
    let active = true;
    (async () => {
      const session = await loadSession();
      if (!session?.accessToken) return;
      const result = await getNutritionAssessmentReadiness(session.accessToken, { force: true });
      if (active) setExpiredPlan(result.ok ? result.readiness?.expiredPlan ?? null : null);
    })();
    return () => {
      active = false;
    };
  }, [noPlan]);
  // FR-014: local picks until Confirm persists them (no API / no swap quota on tap).
  const [pendingBySlotId, setPendingBySlotId] = useState({});
  const [confirmingSlotId, setConfirmingSlotId] = useState(null);
  // FR-043: slot currently marking completed / undoing completion.
  const [trackingSlotId, setTrackingSlotId] = useState(null);
  // FR-044: water glass currently completing / undoing.
  const [waterBusyId, setWaterBusyId] = useState(null);
  // FR-015: the meal whose options the user asked to replace, waiting for confirmation.
  const [pendingSlot, setPendingSlot] = useState(null);
  // FR-034: the meal being switched, and loaded restaurant dishes by slot.
  const [modeSlotId, setModeSlotId] = useState(null);
  const [dishesBySlotId, setDishesBySlotId] = useState({});
  // FR-034: restaurant dish chosen per ordered meal, kept on this device only.
  const [picksBySlotId, setPicksBySlotId] = useState({});
  // Tapped dish per ordered meal, waiting for Confirm (same flow as home meals).
  const [pendingDishBySlotId, setPendingDishBySlotId] = useState({});
  // Meal tabs: the selected meal per day (default: the meal that needs a choice).
  // Checklist (2026-12-08): the meal whose choose-a-meal sheet is open.
  const [sheetSlotId, setSheetSlotId] = useState(null);
  const [menuOpen, setMenuOpen] = useState(false);
  const [infoPanel, setInfoPanel] = useState(null);
  const [savingMealId, setSavingMealId] = useState(null);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }

    const [planResult, settingsResult, reviewResult] = await Promise.all([
      getCurrentMealPlan(session.accessToken),
      getMealPlanSettings(session.accessToken),
      getPlanningReviewStatus(session.accessToken),
    ]);
    if (planResult.unauthorized || settingsResult.unauthorized || reviewResult.unauthorized) {
      await expired();
      return;
    }
    if (reviewResult.ok && shouldLockMainApp(reviewResult.review)) {
      router.replace('/planning-review');
      return;
    }
    if (!planResult.ok) {
      setState({ status: 'error', message: planResult });
      return;
    }

    const settings = settingsResult.ok
      ? settingsResult.settings
      : { supportedPeriods: [3, 7, 14], defaultPeriod: 7, optionsPerMeal: 3 };
    // A plan shell with no days still crashes the day picker — treat it as empty.
    const plan = usablePlan(planResult.plan);
    setPendingBySlotId({});
    setConfirmingSlotId(null);
    setDishesBySlotId({});
    setPendingDishBySlotId({});
    setState({ status: plan ? 'plan' : 'empty', plan, settings });
    // FR-052. Remind the user when this planning period ends.
    if (plan) schedulePlanPeriodReminder(plan);
    // FR-079. Reschedule meal and drink reminders from the plan as loaded (stale ones are cancelled).
    loadSession().then((session) => (session ? syncPlanNotificationsForSession(session, { plan }) : null)).catch(() => null);
    setPicksBySlotId(plan ? await loadRestaurantPicks(restaurantSlotIds(plan)) : {});
    if (plan) setDayIndex(Math.max(0, todayIndex(plan)));
    else setDays(settings.defaultPeriod);
  }, [expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const create = async () => {
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    setBusy(true);
    setNotice(null);
    const result = await generateMealPlan(session.accessToken, days);
    setBusy(false);
    if (result.unauthorized) {
      await expired();
      return;
    }
    // FR-082 live fix. A lost answer or an overlap can mean the plan already exists: show it instead of an error.
    if (!result.ok && (result.conflict || result.mayHaveCreated)) {
      const current = await getCurrentMealPlan(session.accessToken, { force: true });
      if (current.ok && usablePlan(current.plan)) {
        await load();
        return;
      }
    }
    if (!result.ok) {
      setNotice(result);
      return;
    }
    if (!result.plan?.days?.length) {
      setNotice({
        kind: 'warning',
        title: 'Your meal plan was created, but no days came back. Try again.',
      });
      return;
    }
    setDayIndex(Math.max(0, todayIndex(result.plan)));
    setState((current) => ({ ...current, status: 'plan', plan: result.plan }));
    // FR-079. Only after a successful generation: one new-plan notice per plan, then reminders for it.
    notifyNewPlan(session, result.plan).catch(() => false);
  };

  const applySlot = (result) =>
    setState((current) => ({
      ...current,
      plan: { ...withSlot(current.plan, result.slot), swapStatus: result.swapStatus },
    }));

  // FR-031. Heart toggles favorites without selecting the meal.
  const onToggleFavorite = async (option) => {
    if (!option?.mealId || favoriteBusyMealId || confirmingSlotId || busy) return;
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    setNotice(null);
    setFavoriteBusyMealId(option.mealId);
    const wasFavorite = Boolean(option.isFavorite);
    try {
      const result = await toggleFavorite(session.accessToken, option.mealId, wasFavorite);
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setNotice(result);
        return;
      }
      setState((current) => {
        if (!current.plan) return current;
        const days = current.plan.days.map((day) => ({
          ...day,
          slots: day.slots.map((slot) => ({
            ...slot,
            options: slot.options.map((row) =>
              row.mealId === option.mealId ? { ...row, isFavorite: result.isFavorite } : row,
            ),
          })),
        }));
        return { ...current, plan: { ...current.plan, days } };
      });
    } finally {
      setFavoriteBusyMealId(null);
    }
  };

  const setWaterGlass = async (planDayId, intake, status) => {
    if (!planDayId || waterBusyId || busy) return;
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    setWaterBusyId(intake.scheduledWaterId);
    setNotice(null);
    const result = await setWaterIntakeStatus(
      session.accessToken,
      planDayId,
      intake.scheduledWaterId,
      status,
    );
    setWaterBusyId(null);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setNotice({
        ...result,
        title: result.title || 'This water glass could not be updated.',
      });
      return;
    }
    setState((current) => ({
      ...current,
      plan: withDayWater(current.plan, result.planDayId, result.water),
    }));
  };

  const setSlotCompletion = async (slot, status) => {
    if (trackingSlotId || confirmingSlotId || busy || waterBusyId) return;
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    setTrackingSlotId(slot.slotId);
    setNotice(null);
    const result = await setMealSlotStatus(session.accessToken, slot.slotId, status);
    setTrackingSlotId(null);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setNotice({
        ...result,
        title: result.title || `Your ${slotLabel(slot.slotType).toLowerCase()} could not be updated.`,
      });
      return;
    }
    applySlot(result);
  };

  // Replacing the options is the meal change that counts, so it is confirmed first.
  const confirmNewOptions = async () => {
    const slot = pendingSlot;
    setPendingSlot(null);
    if (!slot) return;
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    setBusy(true);
    setNotice(null);
    const result = await requestNewOptions(session.accessToken, slot.slotId);
    setBusy(false);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      // FR-083: today's free change is used. The change stays refused; the notice offers the Premium screen.
      setNotice(result.subscriptionRequired ? describeMealChangeLimit(slot.slotType) : result);
      if (result.subscriptionRequired) {
        setState((current) => ({
          ...current,
          plan: { ...current.plan, swapStatus: { ...current.plan.swapStatus, freeSwapAvailable: false } },
        }));
      }
      return;
    }
    setPendingBySlotId((current) => clearPendingSlot(current, slot.slotId));
    applySlot(result);
    setNotice({
      kind: 'success',
      title: `Here are ${result.slot.options.length} new ${slotLabel(slot.slotType).toLowerCase()} options. Tap one to choose it.`,
    });
  };

  const loadDishes = async (slotId) => {
    // Marked loading before any await so a re-render cannot start a second request.
    setDishesBySlotId((current) => ({ ...current, [slotId]: { status: 'loading' } }));
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    const result = await getSlotRestaurantDishes(session.accessToken, slotId);
    if (result.unauthorized) {
      await expired();
      return;
    }
    setDishesBySlotId((current) => ({
      ...current,
      [slotId]: result.ok ? { status: 'ready', result: result.result } : { status: 'error', message: result },
    }));
  };

  // FR-034. Switching between cooking and ordering is free and keeps the home options.
  const switchMode = async (slot, mode) => {
    if (!mode || mode === slot.preparationMode || modeSlotId || busy || confirmingSlotId) return;
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    setModeSlotId(slot.slotId);
    setNotice(null);
    const result = await setPreparationMode(session.accessToken, slot.slotId, mode);
    setModeSlotId(null);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setNotice(result);
      return;
    }
    setPendingBySlotId((current) => clearPendingSlot(current, slot.slotId));
    setPendingDishBySlotId((current) => clearPendingSlot(current, slot.slotId));
    applySlot(result);
    if (mode === 'Restaurant') {
      loadDishes(slot.slotId);
    } else {
      // Cooking at home again: the restaurant choice no longer applies.
      await clearRestaurantPick(slot.slotId);
      setPicksBySlotId((current) => {
        const next = { ...current };
        delete next[slot.slotId];
        return next;
      });
    }
  };

  const clearDish = async (slot) => {
    setPendingDishBySlotId((current) => clearPendingSlot(current, slot.slotId));
    setPicksBySlotId((picks) => {
      const next = { ...picks };
      delete next[slot.slotId];
      return next;
    });
    await clearRestaurantPick(slot.slotId);
  };

  // FR-057. Make the selected day a free day, or give it its meals back.
  const toggleFreeDay = async (day, makeFree) => {
    if (busy || modeSlotId || confirmingSlotId) return;
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    setBusy(true);
    setNotice(null);
    const result = await setFlexibleDay(session.accessToken, day.planDayId, makeFree);
    setBusy(false);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setNotice(result);
      return;
    }
    setPendingBySlotId({});
    setPendingDishBySlotId({});
    setState((current) => ({ ...current, plan: result.plan }));
    setNotice({
      kind: 'success',
      title: makeFree
        ? 'Free day set. No meal schedule today; keep tracking water, food photos and activity.'
        : 'Your planned meals are back for this day.',
    });
  };

  // Compact Meal plan (2026-12-08): tapping an option saves it straight away (choosing among
  // the options shown is free and can be changed any time), so there is no Confirm step.
  // Choosing closes the sheet after a short moment, so the tick is seen first.
  const closeSheetSoon = (slotId) =>
    setTimeout(() => setSheetSlotId((open) => (open === slotId ? null : open)), 300);

  const chooseAndSave = async (slot, option) => {
    if (!option?.mealId) return;
    const shown = pendingBySlotId[slot.slotId] ?? slot.selectedMealId;
    if (option.mealId === shown) return;
    if (confirmingSlotId || trackingSlotId || busy) return;
    // Tick the circle straight away and close the sheet; the server confirms in the background.
    setPendingBySlotId((current) => ({ ...current, [slot.slotId]: option.mealId }));
    setNotice(null);
    closeSheetSoon(slot.slotId);
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    setConfirmingSlotId(slot.slotId);
    setSavingMealId(option.mealId);
    const result = await selectMeal(session.accessToken, slot.slotId, option.mealId);
    setConfirmingSlotId(null);
    setSavingMealId(null);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      // Undo the tick, reopen the sheet and say why there.
      setPendingBySlotId((current) => clearPendingSlot(current, slot.slotId));
      setSheetSlotId(slot.slotId);
      setNotice({
        ...result,
        title: result.title || `Your ${slotLabel(slot.slotType).toLowerCase()} choice could not be saved. Try again.`,
      });
      return;
    }
    setPendingBySlotId((current) => clearPendingSlot(current, slot.slotId));
    applySlot(result);
  };

  // Ordered meals: tapping a dish saves it on this device straight away.
  const pickDish = async (slot, dish) => {
    const record = toPickRecord(dish);
    if (!record) return;
    setPicksBySlotId((picks) => ({ ...picks, [slot.slotId]: record }));
    setPendingDishBySlotId((current) => clearPendingSlot(current, slot.slotId));
    closeSheetSoon(slot.slotId);
    const saved = await saveRestaurantPick(slot.slotId, record);
    if (!saved) {
      setSheetSlotId(slot.slotId);
      setNotice({
        kind: 'warning',
        title: 'Your dish is chosen for now, but this device could not remember it after you leave the plan.',
      });
    }
  };

  // A water glass: tap the next one to drink it, tap a full one to undo.
  const tapGlass = (planDayId, intake) =>
    setWaterGlass(planDayId, intake, isWaterCompleted(intake) ? 'Planned' : 'Completed');

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));

  if (state.status === 'loading') {
    return (
      <ScreenShell variant="modern" title="Your meal plan" onBack={back}>
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} />
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'error') {
    return (
      <ScreenShell variant="modern" title="Your meal plan" onBack={back}>
        <MessageBox {...state.message} />
        <PillButton light title="Try again" onPress={load} />
      </ScreenShell>
    );
  }

  const plan = state.status === 'plan' && state.plan?.days?.length ? state.plan : null;
  if (!plan) {
    const periods = (state.settings?.supportedPeriods ?? [3, 7, 14]).map((value) => ({
      value,
      label: `${value} days`,
    }));
    return (
      <ScreenShell variant="modern" title="Create your meal plan" onBack={back}>
        {expiredPlan ? (
          <MessageBox kind="warning" title={expiredPlan.message} />
        ) : null}
        <Tile style={styles.slotTile}>
          <Text style={styles.cardTitle}>How many days should it cover?</Text>
          <PillToggle options={periods} value={days} onChange={setDays} disabled={busy} />
          <Text style={styles.muted}>
            Each meal comes with {state.settings?.optionsPerMeal ?? 3} options built from your nutrition targets, preferences,
            and favourite cuisines. Foods you're allergic to or dislike are never included.
          </Text>
          {busy ? (
            <ProcessingState title="Creating your meal plan…" detail="Choosing meals that fit your targets and preferences." />
          ) : (
            <PillButton title={expiredPlan ? 'Generate new plan' : 'Create my plan'} onPress={create} />
          )}
        </Tile>
        {notice ? <MessageBox {...notice} /> : null}
        {notice?.blocked ? (
          <PillButton light
            title="Go to nutrition assessment"
            onPress={() => router.navigate('/nutrition-assessment')}
          />
        ) : null}
      </ScreenShell>
    );
  }

  const safeDayIndex = dayIndex >= 0 && dayIndex < plan.days.length ? dayIndex : 0;
  const day = plan.days[safeDayIndex];
  const totals = dayTotalsWithPending(day, {}, activePicks(plan, picksBySlotId));
  const completedTotals = dayCompletedTotals(day);
  // Compare plan days with the server's idea of today (the profile time zone).
  const todayIso = plan.swapStatus?.today ?? isoDate();
  const relation = dayRelation(day.date, todayIso);
  const prompt = pendingSlot ? describeNewOptionsPrompt(plan.swapStatus, pendingSlot.slotType, relation) : null;
  const modification = describeDayModification(day, plan.swapStatus, relation);
  const chosenPercent = plan.targets.calorieTarget
    ? Math.min(100, Math.round(((Number(totals.calories) || 0) / plan.targets.calorieTarget) * 100))
    : 0;
  const glasses = orderedGlasses(day.water);
  const waterTargetL = formatNumber(resolveDayWaterTargetMl(day, plan.targets) / 1000, 1);
  const waterDoneL = formatNumber(((day.water?.consumedMl ?? 0) || 0) / 1000, 1);
  const newOptionsLocked = relation === 'future' && !plan.swapStatus.canEditOtherDays;
  const rowFor = (slot) => describeMealRow(slot, picksBySlotId[slot.slotId]);
  const sheetSlot = day.slots.find((item) => item.slotId === sheetSlotId) ?? null;
  const fitDays = plan.days.length <= 7;

  const dayChips = plan.days.map((item, index) => {
    const chip = formatDayChip(item.date);
    const selected = index === safeDayIndex;
    const itemRelation = dayRelation(item.date, todayIso);
    const mark = dayMark(item);
    return (
      <Pressable
        key={item.planDayId}
        accessibilityRole="button"
        accessibilityState={{ selected }}
        accessibilityLabel={`${chip.weekday} ${chip.day}${itemRelation === 'today' ? ', today' : ''}${mark === 'done' ? ', all meals eaten' : ''}`}
        onPress={() => setDayIndex(index)}
        style={[
          styles.dayChip,
          fitDays ? styles.dayChipFit : styles.dayChipFixed,
          itemRelation === 'past' && !selected && styles.dayChipPast,
          selected && styles.dayChipSelected,
        ]}
      >
        <Text style={[styles.dayWeekday, selected && styles.dayTextSelected]}>{chip.weekday}</Text>
        <Text style={[styles.dayNumber, selected && styles.dayTextSelected]}>{chip.day}</Text>
        {mark === 'done' ? (
          <Ionicons name="checkmark" size={10} color={selected ? ui.sage : ui.sageInk} />
        ) : mark === 'free' ? (
          <Ionicons name="leaf-outline" size={10} color={selected ? ui.sage : ui.sageInk} />
        ) : itemRelation === 'today' ? (
          <View style={[styles.todayDot, selected && styles.todayDotSelected]} />
        ) : (
          <View style={styles.markSpacer} />
        )}
      </Pressable>
    );
  });

  const menuButton = (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel="More plan options"
      onPress={() => setMenuOpen(true)}
      hitSlop={8}
      style={({ pressed }) => [styles.headerButton, pressed && { opacity: 0.7 }]}
    >
      <Ionicons name="ellipsis-horizontal" size={18} color={ui.ink} />
    </Pressable>
  );

  const headerTitle = (
    <View>
      <Text style={styles.headerTitle} numberOfLines={1}>
        Meal plan
      </Text>
      <Text style={styles.headerDates} numberOfLines={1}>
        {formatPlanRange(plan)}
      </Text>
    </View>
  );

  return (
    <ScreenShell variant="modern" onBack={back} right={menuButton} topTitle={headerTitle}>
      {fitDays ? (
        <View style={styles.dayRowFit}>{dayChips}</View>
      ) : (
        <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerStyle={styles.dayRow}>
          {dayChips}
        </ScrollView>
      )}

      {infoPanel ? (
        <Tile style={styles.infoPanel}>
          <View style={styles.infoHead}>
            <Text style={styles.infoTitle}>{infoPanel === 'macros' ? 'Protein, carbs and fat' : 'How your plan works'}</Text>
            <Pressable accessibilityRole="button" accessibilityLabel="Close" onPress={() => setInfoPanel(null)} hitSlop={8}>
              <Ionicons name="close" size={18} color={ui.muted} />
            </Pressable>
          </View>
          {(infoPanel === 'macros'
            ? [
                `Protein ${formatNumber(totals.proteinG, 0)} of ${formatNumber(plan.targets.proteinTargetG, 0)} g`,
                `Carbs ${formatNumber(totals.carbsG, 0)} of ${formatNumber(plan.targets.carbTargetG, 0)} g`,
                `Fat ${formatNumber(totals.fatG, 0)} of ${formatNumber(plan.targets.fatTargetG, 0)} g`,
                'Counts the meals you chose. Eaten meals count in tracking.',
              ]
            : [
                ...modification.lines,
                `${describeSwapStatus(plan.swapStatus)}.`,
                'Tap an option to choose it; you can change it any time. After you eat, tap Mark eaten so it counts in tracking.',
                'The grocery list and budget use the meals you chose.',
              ]
          ).map((line) => (
            <Text key={line} style={styles.infoLine}>
              {line}
            </Text>
          ))}
        </Tile>
      ) : null}

      {dietitianNotice(plan) ? <MessageBox {...dietitianNotice(plan)} /> : null}
      {plan.requiresDietitianConsultation ? (
        <TextLinks>
          <TextLink title="Find a dietitian" onPress={() => router.push('/dietitians')} />
        </TextLinks>
      ) : null}
      {notice ? <MessageBox {...notice} /> : null}
      {notice?.premiumAction ? (
        <TextLinks>
          <TextLink title={notice.premiumAction.title} onPress={() => router.push(notice.premiumAction.route)} />
        </TextLinks>
      ) : null}

      <View style={styles.summaryRow}>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={`${formatNumber(totals.calories, 0)} of ${formatNumber(plan.targets.calorieTarget, 0)} calories chosen, ${completedTotals.completed} of ${completedTotals.slots} meals eaten. Show protein, carbs and fat`}
          onPress={() => setInfoPanel((value) => (value === 'macros' ? null : 'macros'))}
          style={({ pressed }) => [styles.halfTile, styles.kcalTile, pressed && { opacity: 0.85 }]}
        >
          <View style={styles.halfHead}>
            <View style={styles.halfIcon}>
              <Ionicons name="restaurant-outline" size={15} color={ui.sageInk} />
            </View>
            <Text style={styles.halfValue} numberOfLines={1}>
              {formatNumber(totals.calories, 0)}
              <Text style={styles.kcalUnit}> / {formatNumber(plan.targets.calorieTarget, 0)} kcal</Text>
            </Text>
          </View>
          <View style={styles.kcalBar}>
            <View style={[styles.kcalBarFill, { width: `${chosenPercent}%` }]} />
          </View>
        </Pressable>
        <View style={[styles.halfTile, styles.waterHalf]}>
          <View style={styles.halfHead}>
            <View style={styles.halfIcon}>
              <Ionicons name="water-outline" size={15} color={ui.mistInk} />
            </View>
            <Text style={styles.halfValue} numberOfLines={1}>
              {waterDoneL}
              <Text style={styles.waterUnit}> / {waterTargetL} L</Text>
            </Text>
          </View>
          {glasses.length ? (
            <View style={styles.glassRow}>
              {glasses.map((intake) => {
                const full = isWaterCompleted(intake);
                const glassBusy = waterBusyId === intake.scheduledWaterId;
                return (
                  <Pressable
                    key={intake.scheduledWaterId}
                    accessibilityRole="button"
                    accessibilityLabel={`Glass ${intake.sortOrder}, ${formatGlassAmount(intake.amountMl)}${full ? ', done. Tap to undo' : '. Tap to drink'}`}
                    disabled={Boolean(waterBusyId) || busy || relation === 'future'}
                    onPress={() => tapGlass(day.planDayId, intake)}
                    hitSlop={3}
                    style={({ pressed }) => [styles.glassHit, pressed && { opacity: 0.7 }]}
                  >
                    {glassBusy ? (
                      <ActivityIndicator size="small" color={ui.mistInk} />
                    ) : (
                      <View style={[styles.glass, full && styles.glassFull]} />
                    )}
                  </Pressable>
                );
              })}
            </View>
          ) : (
            <Text style={styles.waterUnit} numberOfLines={1}>
              {personalizedWaterTargetLabel(resolveDayWaterTargetMl(day, plan.targets))}
            </Text>
          )}
        </View>
      </View>

      {day.isFlexibleDay ? (
        <Tile tone="mist">
          <Text style={styles.cardTitle}>🌿 Free day</Text>
          <Text style={styles.muted}>No meal schedule for this day. Eat as you like and keep tracking.</Text>
          <TextLinks>
            <TextLink title="Log food with a photo" onPress={() => router.push('/food-photo')} />
            <TextLink title="Track activity" onPress={() => router.push('/activity-tracking')} />
          </TextLinks>
        </Tile>
      ) : (
        <>
          <View style={styles.mealsHead}>
            <Text style={styles.mealsTitle} accessibilityRole="header">
              Your meals
            </Text>
            <View style={styles.donePill}>
              <Ionicons name="checkmark-circle-outline" size={14} color={ui.sageInk} />
              <Text style={styles.donePillText}>
                {completedTotals.completed} of {completedTotals.slots} completed
              </Text>
            </View>
          </View>
          <View style={styles.checklist}>
            {day.slots.map((item) => {
              const row = rowFor(item);
              const label = slotLabel(item.slotType);
              const eaten = row.state === 'eaten';
              const canTick = canMarkCompleted(item) && relation !== 'future';
              const ticking = trackingSlotId === item.slotId;
              // The chosen dish's own photo (home meal or restaurant dish), or the meal-type photo before a choice.
              const chosenId = pendingBySlotId[item.slotId] ?? item.selectedMealId;
              const rowPhoto =
                isRestaurantSlot(item)
                  ? restaurantDishPhotoFor(picksBySlotId[item.slotId]) ?? dishPhotoFor(null, item.slotType)
                  : dishPhotoFor(item.options?.find((o) => o.mealId === chosenId)?.name, item.slotType);
              return (
                <View key={item.slotId} style={[styles.checkRow, eaten && styles.checkRowDone]}>
                  <Pressable
                    accessibilityRole="button"
                    accessibilityLabel={`${label}, ${row.subtitle}. Open to choose`}
                    onPress={() => setSheetSlotId(item.slotId)}
                    style={({ pressed }) => [styles.checkMain, pressed && { opacity: 0.7 }]}
                  >
                    {rowPhoto ? (
                      <View style={eaten && styles.thumbDone}>
                        <MealThumb source={rowPhoto} size={60} />
                      </View>
                    ) : null}
                    <View style={styles.optionText}>
                      <Text style={[styles.mealTitle, styles.mealCardTitle, eaten && styles.mealTitleDone]}>{label}</Text>
                      <Text style={[styles.mealSubtitle, needsChoice(row) && styles.needsText]} numberOfLines={1}>
                        {needsChoice(row)
                          ? row.state === 'chooseDish'
                            ? 'Choose a dish'
                            : `Choose your ${label.toLowerCase()}`
                          : row.subtitle}
                      </Text>
                    </View>
                    {row.state === 'ordered' ? <Chip label="Order out" tone="sand" /> : null}
                  </Pressable>
                  <Pressable
                    accessibilityRole="checkbox"
                    accessibilityState={{ checked: eaten, disabled: !(canTick || eaten) }}
                    accessibilityLabel={eaten ? `${label} eaten. Tap to undo` : canTick ? `Mark ${label.toLowerCase()} as eaten` : `${label}: choose a meal first`}
                    disabled={ticking || busy || trackingSlotId != null || !(canTick || (eaten && relation !== 'future'))}
                    onPress={() => setSlotCompletion(item, eaten ? 'Planned' : 'Completed')}
                    hitSlop={8}
                    style={styles.checkHit}
                  >
                    {ticking ? (
                      <ActivityIndicator size="small" color={ui.sageInk} />
                    ) : eaten ? (
                      <View style={[styles.check, styles.checkOn]}>
                        <Ionicons name="checkmark" size={14} color={SHEET_ACCENT_INK} />
                      </View>
                    ) : row.state === 'skipped' ? (
                      <View style={[styles.check, styles.checkSkipped]}>
                        <Ionicons name="close" size={13} color={ui.blushInk} />
                      </View>
                    ) : (
                      <View style={[styles.check, needsChoice(row) && styles.checkNeeds]} />
                    )}
                  </Pressable>
                </View>
              );
            })}
          </View>
          <View style={styles.footRow}>
            <Ionicons name="information-circle-outline" size={14} color={ui.muted} />
            <Text style={[styles.footnote, styles.footText]}>Tick a meal when you eat it. Tap a meal to choose or change it.</Text>
          </View>

          <Modal
            visible={Boolean(sheetSlot)}
            transparent statusBarTranslucent
            animationType="slide"
            onRequestClose={() => setSheetSlotId(null)}
          >
            <View style={styles.sheetWrap}>
              <Pressable style={styles.sheetBackdrop} onPress={() => setSheetSlotId(null)} accessibilityRole="button" accessibilityLabel="Close" />
              <View style={styles.sheet} accessibilityViewIsModal onAccessibilityEscape={() => setSheetSlotId(null)}>
                <View style={styles.sheetHandle} />
                {/* The options scroll inside the sheet. Choosing one closes it; tapping outside closes it too. */}
                <ScrollView style={styles.sheetScroll} contentContainerStyle={styles.sheetScrollContent} showsVerticalScrollIndicator={false}>
                  {sheetSlot ? renderMealPanel(sheetSlot) : null}
                  {notice ? <MessageBox {...notice} /> : null}
                  {notice?.premiumAction ? (
                    <TextLinks>
                      <TextLink
                        title={notice.premiumAction.title}
                        onPress={() => {
                          // Close the options sheet first so the Premium screen is not covered by it.
                          setSheetSlotId(null);
                          router.push(notice.premiumAction.route);
                        }}
                      />
                    </TextLinks>
                  ) : null}
                </ScrollView>
              </View>
            </View>
          </Modal>
        </>
      )}

      <Modal visible={menuOpen} transparent statusBarTranslucent animationType="fade" onRequestClose={() => setMenuOpen(false)}>
        {/* The backdrop is beside the menu, not around it: around it, VoiceOver sees one single button. */}
        <View style={styles.menuBackdrop}>
          <Pressable
            style={StyleSheet.absoluteFill}
            onPress={() => setMenuOpen(false)}
            accessibilityRole="button"
            accessibilityLabel="Close menu"
          />
          <View style={styles.menu} accessibilityViewIsModal onAccessibilityEscape={() => setMenuOpen(false)}>
            {modification.canToggleFreeDay ? (
              <Pressable
                accessibilityRole="button"
                style={({ pressed }) => [styles.menuItem, pressed && styles.menuItemPressed]}
                onPress={() => {
                  setMenuOpen(false);
                  toggleFreeDay(day, !day.isFlexibleDay);
                }}
              >
                <Ionicons name="leaf-outline" size={18} color={ui.sageInk} />
                <Text style={styles.menuText}>
                  {day.isFlexibleDay ? 'Bring back planned meals' : `Make ${relation === 'today' ? 'today' : 'this day'} a free day`}
                </Text>
              </Pressable>
            ) : (
              <View style={styles.menuItem}>
                <Ionicons name="lock-closed-outline" size={18} color={ui.faint} />
                <Text style={styles.menuTextMuted}>
                  {relation === 'past' ? 'Past days can’t be changed' : 'Free days on other days need Premium'}
                </Text>
              </View>
            )}
            <Pressable
              accessibilityRole="button"
              style={({ pressed }) => [styles.menuItem, styles.menuDivider, pressed && styles.menuItemPressed]}
              onPress={() => {
                setMenuOpen(false);
                setInfoPanel('how');
              }}
            >
              <Ionicons name="information-circle-outline" size={18} color={ui.muted} />
              <Text style={styles.menuText}>How your plan works</Text>
            </Pressable>
            <Pressable
              accessibilityRole="button"
              style={({ pressed }) => [styles.menuItem, styles.menuDivider, pressed && styles.menuItemPressed]}
              onPress={() => {
                setMenuOpen(false);
                setInfoPanel('macros');
              }}
            >
              <Ionicons name="pie-chart-outline" size={18} color={ui.muted} />
              <Text style={styles.menuText}>Protein, carbs and fat</Text>
            </Pressable>
          </View>
        </View>
      </Modal>

      <Modal visible={Boolean(prompt)} transparent statusBarTranslucent animationType="fade" onRequestClose={() => setPendingSlot(null)}>
        <View style={styles.dialogBackdrop}>
          <View style={styles.dialog} accessibilityViewIsModal onAccessibilityEscape={() => setPendingSlot(null)}>
            <Text style={styles.dialogTitle} accessibilityRole="header">
              {prompt?.title}
            </Text>
            <Text style={styles.muted}>{prompt?.body}</Text>
            {prompt?.allowed ? <PillButton title="Show new options" onPress={confirmNewOptions} /> : null}
            {prompt && !prompt.allowed ? (
              <PillButton
                title="Get Premium"
                onPress={() => {
                  setPendingSlot(null);
                  setSheetSlotId(null);
                  router.push(MEAL_CHANGE_PREMIUM_ROUTE);
                }}
              />
            ) : null}
            <PillButton light title={prompt?.allowed ? 'Keep these options' : 'OK'} onPress={() => setPendingSlot(null)} />
          </View>
        </View>
      </Modal>
    </ScreenShell>
  );

  // The selected meal: its options (or restaurant dishes), and the one action that matters.
  function renderMealPanel(current) {
    const restaurant = isRestaurantSlot(current);
    const label = slotLabel(current.slotType);
    const row = rowFor(current);
    const tracking = trackingSlotId === current.slotId;
    const saving = confirmingSlotId === current.slotId;
    const title = needsChoice(row) ? `Choose your ${label.toLowerCase()}` : label;
    return (
      <View style={styles.panel}>
        <View style={styles.panelHead}>
          <View style={styles.panelIcon}>
            <Ionicons name="restaurant-outline" size={18} color={SHEET_ACCENT_INK} />
          </View>
          <View style={styles.optionText}>
            <Text style={styles.panelTitle}>{title}</Text>
            {!needsChoice(row) ? (
              <Text style={styles.mealSubtitle} numberOfLines={1}>
                {row.subtitle}
              </Text>
            ) : null}
          </View>
          {tracking || saving ? (
            <ActivityIndicator color={ui.ink} />
          ) : row.state === 'eaten' ? (
            <Chip label="Eaten" tone="sage" />
          ) : row.state === 'skipped' ? (
            <Chip label="Skipped" tone="blush" />
          ) : null}
        </View>

        {relation === 'past' ? null : (
          <PillToggle
            options={PREPARATION_MODES}
            value={current.preparationMode}
            onChange={(mode) => switchMode(current, mode)}
            disabled={busy || saving || tracking || modeSlotId != null}
            green
          />
        )}

        {restaurant ? (
          <RestaurantDishes
            label={label}
            entry={dishesBySlotId[current.slotId]}
            onLoad={() => loadDishes(current.slotId)}
            pick={picksBySlotId[current.slotId]}
            onTap={(dish) => pickDish(current, dish)}
            onClear={() => clearDish(current)}
          />
        ) : (
          current.options.map((option, optionIndex) => {
            const isChosen = (pendingBySlotId[current.slotId] ?? current.selectedMealId) === option.mealId;
            const isSaving = savingMealId === option.mealId && saving;
            const favoriteBusy = favoriteBusyMealId === option.mealId;
            // One soft color per option (no repeated photo on the same screen).
            const optionTone = TONES[OPTION_TONES[optionIndex % OPTION_TONES.length]];
            const optionPhoto = dishPhotoFor(option.name);
            return (
              <View key={option.mealId} style={[styles.option, styles.optionCard]}>
                {optionPhoto ? (
                  <Image source={optionPhoto} resizeMode="cover" accessibilityIgnoresInvertColors style={styles.optionArt} />
                ) : (
                  <View style={[styles.optionArt, { backgroundColor: optionTone.bg }]}>
                    <Ionicons name={SLOT_ICONS[current.slotType] ?? 'restaurant-outline'} size={24} color={optionTone.ink} />
                  </View>
                )}
                {/* Only the circle chooses the meal; the name is just text. */}
                <View style={styles.optionMain}>
                  <View style={styles.optionText}>
                    <Text style={styles.optionName} numberOfLines={2}>
                      {option.name}
                    </Text>
                    <Text style={styles.optionMeta}>{formatNumber(option.calories, 0)} kcal</Text>
                    <View style={styles.macroChips}>
                      <Text style={styles.macroChip}>P {formatNumber(option.proteinG, 0)} g</Text>
                      <Text style={styles.macroChip}>C {formatNumber(option.carbsG, 0)} g</Text>
                      <Text style={styles.macroChip}>F {formatNumber(option.fatG, 0)} g</Text>
                    </View>
                  </View>
                </View>
                <View style={styles.optionSide}>
                {option.hasRecipe ? (
                  <Pressable
                    accessibilityRole="button"
                    accessibilityLabel={`View recipe for ${option.name}`}
                    onPress={() => {
                      setSheetSlotId(null);
                      router.push(`/recipe/${option.mealId}?from=plan`);
                    }}
                    hitSlop={6}
                    style={styles.iconHit}
                  >
                    <Ionicons name="book-outline" size={18} color={ui.sageInk} />
                  </Pressable>
                ) : null}
                <Pressable
                  accessibilityRole="button"
                  accessibilityLabel={favoriteHeartLabel(option.isFavorite, option.name)}
                  accessibilityState={{ selected: Boolean(option.isFavorite), busy: favoriteBusy }}
                  disabled={favoriteBusy || saving || busy || favoriteBusyMealId != null}
                  onPress={() => onToggleFavorite(option)}
                  hitSlop={6}
                  style={styles.iconHit}
                >
                  {favoriteBusy ? (
                    <ActivityIndicator color={ui.blushInk} />
                  ) : (
                    <Ionicons name={option.isFavorite ? 'heart' : 'heart-outline'} size={18} color={ui.blushInk} />
                  )}
                </Pressable>
                </View>
                <Pressable
                  accessibilityRole="radio"
                  accessibilityLabel={`Choose ${option.name}`}
                  accessibilityState={{ checked: isChosen, disabled: busy }}
                  disabled={busy || relation === 'past'}
                  onPress={() => chooseAndSave(current, option)}
                  hitSlop={10}
                  style={({ pressed }) => [styles.radioHit, pressed && { opacity: 0.7 }]}
                >
                  <View style={[styles.radio, isChosen && styles.radioOn]}>
                    {isSaving ? (
                      <ActivityIndicator size="small" color={ui.card} />
                    ) : isChosen ? (
                      <Ionicons name="checkmark" size={13} color={SHEET_ACCENT_INK} />
                    ) : null}
                  </View>
                </Pressable>
              </View>
            );
          })
        )}

        <View style={styles.mealFoot}>
          {relation === 'past' || restaurant ? (
            <View />
          ) : (
            <Pressable
              accessibilityRole="button"
              accessibilityLabel={`Show new ${label.toLowerCase()} options`}
              disabled={busy || confirmingSlotId != null || trackingSlotId != null || plan.requiresDietitianConsultation}
              onPress={() => {
                setNotice(null);
                setSheetSlotId(null);
                // Let the sheet close before the confirmation dialog opens (one modal at a time).
                setTimeout(() => setPendingSlot(current), 350);
              }}
              hitSlop={6}
            >
              <View style={styles.newOptions}>
                <Ionicons
                  name={plan.requiresDietitianConsultation || newOptionsLocked ? 'lock-closed-outline' : 'refresh-outline'}
                  size={15}
                  color={ui.sageInk}
                />
                <Text style={styles.link}>
                  {plan.requiresDietitianConsultation
                    ? 'New options after dietitian review'
                    : newOptionsLocked
                      ? 'New options · Premium'
                      : 'New options'}
                </Text>
              </View>
            </Pressable>
          )}
          {canUndoCompletion(current) ? (
            <Pressable
              accessibilityRole="button"
              onPress={() => setSlotCompletion(current, 'Planned')}
              disabled={tracking || busy}
              hitSlop={6}
            >
              <Text style={styles.link}>Undo {isSlotCompleted(current) ? 'eaten' : 'skipped'}</Text>
            </Pressable>
          ) : relation !== 'past' && !restaurant ? (
            <Text style={[styles.footnote, styles.swapText]} numberOfLines={2}>{describeSwapStatus(plan.swapStatus)}</Text>
          ) : null}
        </View>
      </View>
    );
  }
}

// Choice sheet: a soft color tile per option when a dish has no photo (icon from SLOT_ICONS above).
const OPTION_TONES = ['sand', 'blush', 'lavender'];

// FR-034. Up to three suitable restaurant dishes for a meal that is set to ordering.
// Tapping a dish saves it on this device straight away.
// Restaurant dish photo, or a plain tile when the dish has none.
function DishArt({ photo }) {
  if (photo) return <Image source={photo} resizeMode="cover" accessibilityIgnoresInvertColors style={styles.optionArt} />;
  return (
    <View style={[styles.optionArt, { backgroundColor: TONES.sand.bg }]}>
      <Ionicons name="restaurant-outline" size={24} color={TONES.sand.ink} />
    </View>
  );
}

function RestaurantDishes({ label, entry, onLoad, pick, onTap, onClear }) {
  const status = entry?.status;
  useEffect(() => {
    if (!entry) onLoad();
  }, [entry, onLoad]);

  if (!entry || status === 'loading') {
    return (
      <View style={styles.dishLoading}>
        <ActivityIndicator color={ui.ink} />
        <Text style={styles.muted}>Finding restaurant dishes for your {label.toLowerCase()}…</Text>
      </View>
    );
  }

  if (status === 'error') {
    return (
      <View style={styles.dishLoading}>
        <MessageBox {...entry.message} />
        <PillButton light title="Try again" onPress={onLoad} />
      </View>
    );
  }

  const result = entry.result;
  const exclusions = describeSlotExclusions(result);
  // A dish chosen earlier stays visible even if it is no longer among the top three.
  const pickShown = !pick || result.dishes.some((dish) => dish.dishId === pick.dishId);
  return (
    <View style={styles.dishList}>
      {pick && !pickShown ? (
        <View style={[styles.option, styles.optionCard]}>
          <DishArt photo={restaurantDishPhotoFor(pick)} />
          <View style={styles.optionText}>
            <Text style={styles.optionName}>{pick.name}</Text>
            <Text style={styles.optionMeta}>
              {[pick.restaurantName, pick.calories != null ? `≈ ${Math.round(pick.calories)} kcal` : null].filter(Boolean).join(' · ')}
            </Text>
          </View>
          <View style={styles.radioHit}>
            <View style={[styles.radio, styles.radioOn]}>
              <Ionicons name="checkmark" size={13} color={SHEET_ACCENT_INK} />
            </View>
          </View>
        </View>
      ) : null}
      {result.dishes.length === 0 ? (
        <Text style={styles.muted}>No suitable restaurant dishes right now.</Text>
      ) : (
        result.dishes.map((dish) => {
          const chosen = pick?.dishId === dish.dishId;
          return (
            <View key={dish.dishId} style={[styles.option, styles.optionCard]}>
              <DishArt photo={restaurantDishPhotoFor(dish)} />
              <View style={styles.optionText}>
                <Text style={styles.optionName}>{dishPrimaryTitle(dish)}</Text>
                <Text style={styles.optionMeta}>
                  {[dish.restaurantName, dishCaloriesLabel(dish), formatPrice(dish.price, dish.currency, dish.priceRaw)]
                    .filter(Boolean)
                    .join(' · ')}
                </Text>
                {dish.allergenWarnings.length ? (
                  <Text style={styles.dishWarning}>⚠️ {dish.allergenWarnings.join(' ')}</Text>
                ) : null}
              </View>
              {/* Only the circle picks the dish. */}
              <Pressable
                accessibilityRole="radio"
                accessibilityState={{ checked: chosen }}
                accessibilityLabel={`Choose ${dishPrimaryTitle(dish)}`}
                onPress={() => onTap(dish)}
                hitSlop={10}
                style={({ pressed }) => [styles.radioHit, pressed && { opacity: 0.7 }]}
              >
                <View style={[styles.radio, chosen && styles.radioOn]}>
                  {chosen ? <Ionicons name="checkmark" size={13} color={SHEET_ACCENT_INK} /> : null}
                </View>
              </Pressable>
            </View>
          );
        })
      )}
      <InfoNote
        title="About these dishes"
        details={[
          result.mealCalorieTarget != null ? `Target for this meal ≈ ${formatNumber(result.mealCalorieTarget, 0)} kcal.` : null,
          'Your choice is saved on this device only.',
          exclusions,
          ...result.notes,
          result.osmAttribution,
        ].filter(Boolean)}
      />
      {pick ? (
        <Pressable accessibilityRole="button" onPress={onClear} hitSlop={6}>
          <Text style={styles.link}>Clear {label.toLowerCase()} choice</Text>
        </Pressable>
      ) : null}
    </View>
  );
}

const styles = StyleSheet.create({
  center: { paddingVertical: 80, alignItems: 'center' },
  cardTitle: { flex: 1, fontFamily: font.bold, fontSize: 17, color: ui.ink },
  muted: { fontFamily: font.regular, fontSize: 14, lineHeight: 20, color: ui.muted },
  footnote: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  link: { fontFamily: font.semibold, fontSize: 13, color: ui.sageInk },
  slotTile: { gap: 10, padding: 16 },
  list: { gap: 8 },

  // Header
  headerButton: {
    width: 42,
    height: 42,
    borderRadius: 21,
    borderWidth: 1,
    borderColor: ui.line,
    backgroundColor: ui.card,
    alignItems: 'center',
    justifyContent: 'center',
  },
  headerTitle: { fontFamily: font.heavy, fontSize: 22, color: ui.ink, letterSpacing: -0.5, lineHeight: 26 },
  headerDates: { fontFamily: font.regular, fontSize: 12, color: ui.muted },

  // Header menu and info panel
  menuBackdrop: { flex: 1, backgroundColor: 'rgba(27,31,29,0.15)', alignItems: 'flex-end', paddingTop: 96, paddingHorizontal: 16 },
  menu: {
    width: 250,
    backgroundColor: ui.card,
    borderRadius: uiRadius.row,
    borderWidth: 1,
    borderColor: ui.line,
    paddingVertical: 4,
    shadowColor: '#000',
    shadowOpacity: 0.12,
    shadowRadius: 12,
    shadowOffset: { width: 0, height: 4 },
    elevation: 6,
  },
  menuItem: { flexDirection: 'row', alignItems: 'center', gap: 10, paddingVertical: 12, paddingHorizontal: 14 },
  menuItemPressed: { backgroundColor: ui.page },
  menuDivider: { borderTopWidth: 1, borderTopColor: ui.line },
  menuText: { flex: 1, fontFamily: font.medium, fontSize: 14, color: ui.ink },
  menuTextMuted: { flex: 1, fontFamily: font.regular, fontSize: 13, color: ui.faint },
  infoPanel: { gap: 4, paddingVertical: 10 },
  infoHead: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginBottom: 2 },
  infoTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  infoLine: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.inkSoft },

  // Calories and water, side by side
  summaryRow: { flexDirection: 'row', gap: 10 },
  halfTile: { flex: 1, borderRadius: 20, paddingVertical: 12, paddingHorizontal: 12, gap: 10 },
  kcalTile: { backgroundColor: ui.sage },
  waterHalf: { backgroundColor: ui.mist },
  halfHead: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  halfIcon: { width: 28, height: 28, borderRadius: 14, backgroundColor: ui.card, alignItems: 'center', justifyContent: 'center' },
  kcalBar: { height: 6, borderRadius: 3, backgroundColor: 'rgba(255,255,255,0.75)', overflow: 'hidden' },
  kcalBarFill: { height: 6, borderRadius: 3, backgroundColor: ui.sageInk },
  halfValue: { fontFamily: font.bold, fontSize: 16, color: ui.ink },
  kcalUnit: { fontFamily: font.medium, fontSize: 11, color: ui.sageInk },
  waterUnit: { fontFamily: font.medium, fontSize: 11, color: ui.mistInk },

  // Meal tabs and the selected meal
  mealTabs: { flexDirection: 'row', gap: 6 },
  mealTab: {
    flex: 1,
    alignItems: 'center',
    gap: 2,
    paddingVertical: 7,
    borderRadius: 14,
    borderWidth: 1,
    borderColor: ui.line,
    backgroundColor: ui.card,
  },
  mealTabOn: { backgroundColor: ui.ink, borderColor: ui.ink },
  mealTabText: { fontFamily: font.medium, fontSize: 11, color: ui.inkSoft },
  mealTabTextOn: { color: ui.card },
  tabDot: { width: 6, height: 6, borderRadius: 3, backgroundColor: ui.lineStrong, marginVertical: 3 },
  tabDotOn: { backgroundColor: ui.sage },
  panel: { gap: 8 },
  mealsHead: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginTop: 2 },
  mealsTitle: { fontFamily: font.bold, fontSize: 18, color: ui.ink, letterSpacing: -0.3 },
  donePill: { flexDirection: 'row', alignItems: 'center', gap: 5, backgroundColor: ui.sage, borderRadius: 999, paddingHorizontal: 10, paddingVertical: 5 },
  donePillText: { fontFamily: font.medium, fontSize: 11, color: ui.sageInk },
  checklist: { gap: 10 },
  checkRow: {
    flexDirection: 'row',
    alignItems: 'center',
    backgroundColor: ui.card,
    borderRadius: 20,
    borderWidth: 1,
    borderColor: ui.line,
    paddingRight: 14,
  },
  checkRowDone: { backgroundColor: ui.page },
  mealCardTitle: { fontSize: 15 },
  footRow: { flexDirection: 'row', alignItems: 'flex-start', gap: 6 },
  footText: { flex: 1 },
  checkHit: { width: 30, height: 30, alignItems: 'center', justifyContent: 'center' },
  check: {
    width: 24,
    height: 24,
    borderRadius: 12,
    borderWidth: 1.5,
    borderColor: ui.lineStrong,
    alignItems: 'center',
    justifyContent: 'center',
  },
  checkOn: { backgroundColor: SHEET_ACCENT, borderColor: SHEET_ACCENT_LINE },
  checkSkipped: { backgroundColor: ui.blush, borderColor: ui.blush },
  checkNeeds: { borderStyle: 'dashed', borderColor: ui.lavenderInk },
  checkMain: { flex: 1, flexDirection: 'row', alignItems: 'center', gap: 14, paddingVertical: 10, paddingLeft: 10, paddingRight: 8 },
  mealTitleDone: { color: ui.muted },
  thumbDone: { opacity: 0.55 },
  needsText: { color: ui.lavenderInk, fontFamily: font.medium },
  sheetWrap: { flex: 1, justifyContent: 'flex-end' },
  sheetBackdrop: { position: 'absolute', top: 0, right: 0, bottom: 0, left: 0, backgroundColor: 'rgba(27,31,29,0.3)' },
  sheet: {
    gap: 12,
    backgroundColor: ui.page,
    borderTopLeftRadius: 24,
    borderTopRightRadius: 24,
    paddingHorizontal: 16,
    paddingTop: 8,
    paddingBottom: 28,
    minHeight: '70%',
    maxHeight: '92%',
  },
  sheetScroll: { flexGrow: 0, flexShrink: 1 },
  sheetScrollContent: { gap: 12, paddingBottom: 8 },
  sheetHandle: { alignSelf: 'center', width: 36, height: 4, borderRadius: 2, backgroundColor: ui.lineStrong, marginBottom: 12 },
  panelHead: { flexDirection: 'row', alignItems: 'center', gap: 10, marginBottom: 2 },
  panelIcon: { width: 40, height: 40, borderRadius: 20, backgroundColor: SHEET_ACCENT, alignItems: 'center', justifyContent: 'center' },
  panelTitle: { fontFamily: font.bold, fontSize: 20, color: ui.ink, letterSpacing: -0.3 },
  optionCard: { alignItems: 'stretch', gap: 12, borderRadius: 18, padding: 10 },
  optionArt: { width: 70, height: 70, borderRadius: 14, alignItems: 'center', justifyContent: 'center', alignSelf: 'center', backgroundColor: ui.line },
  optionSide: { position: 'absolute', right: 6, bottom: 6, flexDirection: 'row' },
  macroChips: { flexDirection: 'row', gap: 5, marginTop: 4, flexWrap: 'wrap' },
  macroChip: {
    fontFamily: font.medium,
    fontSize: 11,
    color: ui.inkSoft,
    backgroundColor: ui.line,
    borderRadius: 7,
    paddingHorizontal: 6,
    paddingVertical: 2,
    overflow: 'hidden',
  },
  newOptions: { flexDirection: 'row', alignItems: 'center', gap: 5 },
  swapText: { flex: 1, textAlign: 'right', borderLeftWidth: 1, borderLeftColor: ui.line, paddingLeft: 10 },

  // Day picker
  dayRowFit: { flexDirection: 'row', gap: 6 },
  dayChipFit: { flex: 1 },
  dayChipFixed: { width: 48 },
  dayRow: { gap: 8, paddingVertical: 2 },
  dayChip: {
    paddingVertical: 9,
    borderRadius: 16,
    borderWidth: 1,
    borderColor: ui.line,
    backgroundColor: ui.card,
    alignItems: 'center',
    gap: 1,
  },
  dayChipPast: { opacity: 0.55 },
  dayChipSelected: { backgroundColor: ui.ink, borderColor: ui.ink },
  dayWeekday: { fontFamily: font.medium, fontSize: 11, color: ui.muted },
  dayNumber: { fontFamily: font.bold, fontSize: 18, color: ui.ink },
  dayTextSelected: { color: ui.card },
  todayDot: { width: 5, height: 5, borderRadius: 3, backgroundColor: ui.sageInk, marginTop: 3, marginBottom: 3 },
  todayDotSelected: { backgroundColor: ui.sage },
  markSpacer: { height: 11 },
  dayTools: { gap: 6, marginTop: -4 },

  // Summary
  summaryTile: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 12 },
  summaryItem: { flex: 1, gap: 2 },
  summaryValue: { fontFamily: font.bold, fontSize: 20, color: ui.ink },
  summaryUnit: { fontFamily: font.medium, fontSize: 12, color: ui.sageInk },
  summaryMeta: { fontFamily: font.medium, fontSize: 12, color: ui.sageInk },

  // Meals
  mealCard: {
    backgroundColor: ui.card,
    borderRadius: uiRadius.row,
    borderWidth: 1,
    borderColor: ui.line,
  },
  mealCardNeeds: { borderColor: ui.ink },
  mealHead: { flexDirection: 'row', alignItems: 'center', gap: 10, paddingVertical: 10, paddingHorizontal: 12 },
  mealToggle: { flex: 1, flexDirection: 'row', alignItems: 'center', gap: 10 },
  mealTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  mealSubtitle: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  mealBody: { paddingHorizontal: 12, paddingBottom: 12, gap: 8 },
  mealFoot: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 10, marginTop: 2 },
  option: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 8,
    borderRadius: 12,
    borderWidth: 1,
    borderColor: ui.line,
    backgroundColor: ui.card,
    paddingVertical: 9,
    paddingHorizontal: 10,
  },
  optionChosen: { borderColor: ui.sageInk, backgroundColor: ui.sage },
  optionMain: { flex: 1 },
  optionText: { flex: 1, gap: 2 },
  optionName: { fontFamily: font.semibold, fontSize: 15, color: ui.ink },
  optionMeta: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  iconHit: { width: 30, height: 30, borderRadius: 15, alignItems: 'center', justifyContent: 'center' },
  radio: {
    width: 22,
    height: 22,
    borderRadius: 11,
    borderWidth: 1.5,
    borderColor: ui.lineStrong,
    backgroundColor: ui.card,
    alignItems: 'center',
    justifyContent: 'center',
  },
  radioOn: { borderColor: SHEET_ACCENT_LINE, backgroundColor: SHEET_ACCENT },
  radioHit: { width: 34, height: 34, alignItems: 'center', justifyContent: 'center' },

  // Restaurant dishes
  dishLoading: { alignItems: 'center', gap: 8, paddingVertical: 12 },
  dishList: { gap: 8 },
  dishWarning: { fontFamily: font.medium, fontSize: 12, lineHeight: 17, color: ui.sandInk },

  // Water
  waterTile: { gap: 8, paddingVertical: 12 },
  waterHead: { flexDirection: 'row', alignItems: 'baseline', justifyContent: 'space-between', gap: 8 },
  waterTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  waterMeta: { fontFamily: font.regular, fontSize: 12, color: ui.mistInk },
  glassRow: { flexDirection: 'row', flexWrap: 'wrap', gap: 2 },
  glassHit: { width: 17, height: 24, alignItems: 'center', justifyContent: 'center' },
  glass: {
    width: 12,
    height: 17,
    borderBottomLeftRadius: 4,
    borderBottomRightRadius: 4,
    borderTopLeftRadius: 2,
    borderTopRightRadius: 2,
    borderWidth: 1.5,
    borderColor: ui.mistGlassEmpty,
  },
  glassFull: { backgroundColor: ui.mistGlass, borderColor: ui.mistGlass },

  // New-options dialog
  dialogBackdrop: {
    flex: 1,
    backgroundColor: 'rgba(27,31,29,0.35)',
    alignItems: 'center',
    justifyContent: 'center',
    padding: 16,
  },
  dialog: {
    width: '100%',
    maxWidth: 420,
    backgroundColor: ui.page,
    borderRadius: uiRadius.tile,
    padding: 22,
    gap: 12,
  },
  dialogTitle: { fontFamily: font.heavy, fontSize: 20, color: ui.ink, letterSpacing: -0.3 },
});
