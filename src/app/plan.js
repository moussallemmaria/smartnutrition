import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useState } from 'react';
import { ActivityIndicator, Modal, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import { getPlanningReviewStatus } from '../api/adaptivePlan';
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
import { ScreenShell } from '../components/ScreenShell';
import { BigNumber, Chip, IconBadge, PillButton, PillToggle, Ring, RoundButton, Tile, TileLabel } from '../components/modern';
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
  withSlot,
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
    setPendingBySlotId({});
    setConfirmingSlotId(null);
    setDishesBySlotId({});
    setPendingDishBySlotId({});
    setState({ status: planResult.plan ? 'plan' : 'empty', plan: planResult.plan, settings });
    // FR-052. Remind the user when this planning period ends.
    if (planResult.plan) schedulePlanPeriodReminder(planResult.plan);
    setPicksBySlotId(planResult.plan ? await loadRestaurantPicks(restaurantSlotIds(planResult.plan)) : {});
    if (planResult.plan) setDayIndex(todayIndex(planResult.plan));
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
    if (!result.ok) {
      setNotice(result);
      return;
    }
    setDayIndex(todayIndex(result.plan));
    setState((current) => ({ ...current, status: 'plan', plan: result.plan }));
  };

  const applySlot = (result) =>
    setState((current) => ({
      ...current,
      plan: { ...withSlot(current.plan, result.slot), swapStatus: result.swapStatus },
    }));

  // Immediate local pick only — no network. Confirm persists via FR-014 SelectAsync.
  const choose = (slot, option) => {
    if (confirmingSlotId || busy) return;
    setNotice(null);
    setPendingBySlotId((current) =>
      withPendingSelection(current, slot.slotId, option.mealId, slot.selectedMealId),
    );
  };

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

  const confirmSlot = async (slot) => {
    const presentation = selectionPresentation(slot, pendingBySlotId[slot.slotId]);
    if (!presentation.canConfirm || confirmingSlotId || trackingSlotId || busy) return;
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    setConfirmingSlotId(slot.slotId);
    setNotice(null);
    const result = await selectMeal(session.accessToken, slot.slotId, presentation.displaySelectedId);
    setConfirmingSlotId(null);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setNotice({
        ...result,
        title: result.title || `Your ${slotLabel(slot.slotType).toLowerCase()} choice could not be saved.`,
      });
      return;
    }
    setPendingBySlotId((current) => clearPendingSlot(current, slot.slotId));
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
      setNotice(result);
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
      title: `Here are ${result.slot.options.length} new ${slotLabel(slot.slotType).toLowerCase()} options. Choose one, then confirm.`,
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

  // FR-034. Tapping a dish only selects it; Confirm saves it on this device.
  const tapDish = (slot, dish) => {
    setPendingDishBySlotId((current) =>
      withPendingSelection(current, slot.slotId, dish.dishId, picksBySlotId[slot.slotId]?.dishId ?? null),
    );
  };

  const confirmDish = async (slot) => {
    const dishId = pendingDishBySlotId[slot.slotId];
    const dish = dishesBySlotId[slot.slotId]?.result?.dishes?.find((item) => item.dishId === dishId);
    const record = toPickRecord(dish);
    if (!record) return;
    setPicksBySlotId((picks) => ({ ...picks, [slot.slotId]: record }));
    setPendingDishBySlotId((current) => clearPendingSlot(current, slot.slotId));
    const saved = await saveRestaurantPick(slot.slotId, record);
    setNotice(
      saved
        ? { kind: 'success', title: `${record.name} saved as your ${slotLabel(slot.slotType).toLowerCase()} on this device.` }
        : {
            kind: 'warning',
            title: 'Your dish is chosen for now, but this device could not remember it after you leave the plan.',
          },
    );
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

  if (state.status === 'empty') {
    const periods = state.settings.supportedPeriods.map((value) => ({ value, label: `${value} days` }));
    return (
      <ScreenShell variant="modern" title="Create your meal plan" onBack={back}>
        <Tile style={styles.slotTile}>
          <Text style={styles.cardTitle}>How many days should it cover?</Text>
          <PillToggle options={periods} value={days} onChange={setDays} disabled={busy} />
          <Text style={styles.muted}>
            Each meal comes with {state.settings.optionsPerMeal} options built from your nutrition targets, preferences,
            and favourite cuisines. Foods you're allergic to or dislike are never included.
          </Text>
          <PillButton title="Create my plan" onPress={create} loading={busy} />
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

  const { plan } = state;
  const day = plan.days[dayIndex] ?? plan.days[0];
  const totals = dayTotalsWithPending(day, pendingBySlotId, activePicks(plan, picksBySlotId));
  const completedTotals = dayCompletedTotals(day);
  // Compare plan days with the server's idea of today (the profile time zone).
  const relation = dayRelation(day.date, plan.swapStatus.today ?? isoDate());
  const chosenPercent = plan.targets.calorieTarget
    ? Math.min(100, Math.round(((Number(totals.calories) || 0) / plan.targets.calorieTarget) * 100))
    : 0;
  const prompt = pendingSlot ? describeNewOptionsPrompt(plan.swapStatus, pendingSlot.slotType, relation) : null;

  return (
    <ScreenShell variant="modern" title="Your meal plan" subtitle={formatPlanRange(plan)} onBack={back}>
      <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerStyle={styles.dayRow}>
        {plan.days.map((item, index) => {
          const chip = formatDayChip(item.date);
          const selected = index === dayIndex;
          return (
            <Pressable
              key={item.planDayId}
              accessibilityRole="button"
              accessibilityState={{ selected }}
              accessibilityLabel={`${chip.weekday} ${chip.day}`}
              onPress={() => setDayIndex(index)}
              style={[styles.dayChip, selected && styles.dayChipSelected]}
            >
              <Text style={[styles.dayWeekday, selected && styles.dayTextSelected]}>{chip.weekday}</Text>
              <Text style={[styles.dayNumber, selected && styles.dayTextSelected]}>{chip.day}</Text>
            </Pressable>
          );
        })}
      </ScrollView>

      <Tile tone="sage" style={styles.summaryTile}>
        <View style={styles.summaryItem}>
          <TileLabel tone="sage">Chosen so far</TileLabel>
          <BigNumber
            value={formatNumber(totals.calories, 0)}
            unit={`/ ${formatNumber(plan.targets.calorieTarget, 0)} kcal`}
            size={28}
            tone="sage"
          />
          <Text style={styles.summaryMeta}>
            {totals.chosen} of {totals.slots} chosen{totals.ordering ? ` · ${totals.ordering} ordered out` : ''}
          </Text>
        </View>
        <Ring
          percent={chosenPercent}
          size={64}
          stroke={7}
          label={`${chosenPercent}%`}
        />
      </Tile>

      <View style={styles.macroRow}>
        {[
          { key: 'carbs', label: 'Carbs', value: totals.carbsG, target: plan.targets.carbTargetG, tone: 'lavender' },
          { key: 'protein', label: 'Protein', value: totals.proteinG, target: plan.targets.proteinTargetG, tone: 'blush' },
          { key: 'fat', label: 'Fat', value: totals.fatG, target: plan.targets.fatTargetG, tone: 'sand' },
        ].map((macro) => (
          <Tile key={macro.key} tone={macro.tone} style={styles.macroTile}>
            <TileLabel tone={macro.tone}>{macro.label}</TileLabel>
            <Text style={styles.macroValue}>
              {formatNumber(macro.value, 0)}
              <Text style={styles.macroTarget}>
                {macro.target ? ` / ${formatNumber(macro.target, 0)} g` : ' g'}
              </Text>
            </Text>
          </Tile>
        ))}
      </View>
      <Text style={styles.footnote}>
        Completed {completedTotals.completed} of {completedTotals.slots} · {formatNumber(completedTotals.calories, 0)} kcal counted in
        tracking
      </Text>

      <Tile tone="mist" style={styles.waterTile}>
        <View style={styles.waterHead}>
          <View style={styles.summaryItem}>
            <TileLabel tone="mist">Water today</TileLabel>
            <Text style={styles.waterValue}>
              {formatNumber(((day.water?.consumedMl ?? 0) || 0) / 1000, 1)}
              <Text style={styles.waterTarget}>
                {' '}/ {formatNumber(resolveDayWaterTargetMl(day, plan.targets) / 1000, 1)} L
              </Text>
            </Text>
          </View>
          {day.water?.totalCount ? (
            <Text style={styles.waterPercent}>{waterPercent(day.water)}%</Text>
          ) : null}
        </View>
        {day.water?.totalCount ? (
          <>
            <Text style={styles.waterMeta}>{personalizedWaterTargetLabel(resolveDayWaterTargetMl(day, plan.targets))}</Text>
            <Text style={styles.waterMeta}>
              {waterProgressLabel(day.water)} · remaining {day.water.remainingMl} ml
            </Text>
            <View style={styles.waterList}>
              {day.water.intakes.map((intake) => {
                const glassBusy = waterBusyId === intake.scheduledWaterId;
                const done = isWaterCompleted(intake);
                const glassDisabled = glassBusy || busy || trackingSlotId != null;
                return (
                  <View key={intake.scheduledWaterId} style={styles.waterRow}>
                    <View style={[styles.glass, done && styles.glassFull]} />
                    <View style={styles.optionText}>
                      <Text style={styles.optionName}>
                        Glass {intake.sortOrder}
                        {done ? ' · Done' : ''}
                      </Text>
                      <Text style={styles.optionMeta}>{formatGlassAmount(intake.amountMl)}</Text>
                    </View>
                    {glassBusy ? <ActivityIndicator color={ui.mistInk} /> : null}
                    {!glassBusy && canCompleteWater(intake, Boolean(waterBusyId) || busy) ? (
                      <RoundButton
                        label="+"
                        accessibilityLabel={`Mark glass ${intake.sortOrder} completed`}
                        onPress={() => setWaterGlass(day.planDayId, intake, 'Completed')}
                        disabled={glassDisabled}
                      />
                    ) : null}
                    {!glassBusy && canUndoWater(intake, Boolean(waterBusyId) || busy) ? (
                      <RoundButton
                        label="✓"
                        variant="sage"
                        accessibilityLabel={`Undo glass ${intake.sortOrder}`}
                        onPress={() => setWaterGlass(day.planDayId, intake, 'Planned')}
                        disabled={glassDisabled}
                      />
                    ) : null}
                  </View>
                );
              })}
            </View>
          </>
        ) : null}
      </Tile>

      <View style={[styles.swapPill, !canSwap(plan.swapStatus) && styles.swapPillUsed]}>
        <Text style={styles.swapText}>🔁 {describeSwapStatus(plan.swapStatus)}</Text>
      </View>

      {dietitianNotice(plan) ? <MessageBox {...dietitianNotice(plan)} /> : null}
      {plan.requiresDietitianConsultation ? (
        <PillButton light title="Find a dietitian" onPress={() => router.push('/dietitians')} />
      ) : null}
      {notice ? <MessageBox {...notice} /> : null}

      <ReviewModifyCard
        modification={describeDayModification(day, plan.swapStatus, relation)}
        isFlexibleDay={day.isFlexibleDay}
        busy={busy}
        onToggleFreeDay={() => toggleFreeDay(day, !day.isFlexibleDay)}
      />

      {day.isFlexibleDay ? (
        <Tile tone="mist">
          <Text style={styles.cardTitle}>🌿 Free day</Text>
          <Text style={styles.muted}>
            No meal schedule for this day. Eat as you like and keep tracking.
          </Text>
          <PillButton light title="Log food with a photo" onPress={() => router.push('/food-photo')} />
          <PillButton light title="Track activity" onPress={() => router.push('/activity-tracking')} />
        </Tile>
      ) : null}

      {day.slots.map((slot) => {
        const restaurant = isRestaurantSlot(slot);
        const presentation = restaurant
          ? selectionPresentation(
              { selectedMealId: picksBySlotId[slot.slotId]?.dishId ?? null },
              pendingDishBySlotId[slot.slotId],
            )
          : selectionPresentation(slot, pendingBySlotId[slot.slotId]);
        const tag = statusTag(presentation);
        const trackingTag = completionTag(slot);
        const confirming = confirmingSlotId === slot.slotId;
        const tracking = trackingSlotId === slot.slotId;
        const label = slotLabel(slot.slotType);
        return (
          <Tile key={slot.slotId} style={styles.slotTile}>
            <View style={styles.slotHeader}>
              <IconBadge
                icon={slotIcon(slot.slotType)}
                iconName={SLOT_ICONS[slot.slotType]}
                tone={SLOT_TONES[slot.slotType] ?? 'sage'}
                size={38}
              />
              <Text style={styles.cardTitle}>{label}</Text>
              {trackingTag ? (
                <Chip label={trackingTag} tone={isSlotCompleted(slot) ? 'sage' : 'white'} />
              ) : tag && !isRestaurantSlot(slot) ? (
                <Chip label={tag} tone={presentation.isPending ? 'sand' : 'sage'} />
              ) : null}
              {restaurant ? (
                <Chip
                  label={tag ? `Ordering · ${tag.toLowerCase()}` : 'Ordering'}
                  tone={!tag || presentation.isPending ? 'sand' : 'sage'}
                />
              ) : null}
            </View>

            {relation === 'past' ? null : (
              <PillToggle
                options={PREPARATION_MODES}
                value={slot.preparationMode}
                onChange={(mode) => switchMode(slot, mode)}
                disabled={busy || confirming || tracking || modeSlotId != null}
              />
            )}

            {isRestaurantSlot(slot) ? (
              <RestaurantDishes
                label={label}
                entry={dishesBySlotId[slot.slotId]}
                onLoad={() => loadDishes(slot.slotId)}
                pick={picksBySlotId[slot.slotId]}
                selectedDishId={presentation.displaySelectedId}
                savedDishId={presentation.savedId}
                onTap={(dish) => tapDish(slot, dish)}
              />
            ) : null}

            {restaurant && dishesBySlotId[slot.slotId]?.result?.dishes?.length ? (
              <PillButton
                title={confirmLabel(label, presentation, false)}
                onPress={() => confirmDish(slot)}
                disabled={!presentation.canConfirm || busy}
                              />
            ) : null}
            {restaurant && presentation.savedId && !presentation.isPending ? (
              <PillButton light title={`Clear ${label.toLowerCase()} choice`} onPress={() => clearDish(slot)} />
            ) : null}

            {isRestaurantSlot(slot) ? null : slot.options.map((option) => {
              const isChosen = presentation.displaySelectedId === option.mealId;
              const isSaved = slot.selectedMealId === option.mealId && !presentation.isPending;
              const favoriteBusy = favoriteBusyMealId === option.mealId;
              return (
                <Pressable
                  key={option.mealId}
                  accessibilityRole="button"
                  accessibilityLabel={`Select ${option.name}`}
                  accessibilityState={{ selected: isChosen, disabled: confirming || busy }}
                  disabled={confirming || busy}
                  onPress={() => choose(slot, option)}
                  style={({ pressed }) => [
                    styles.option,
                    isChosen && (presentation.isPending ? styles.optionPending : styles.optionChosen),
                    pressed && { opacity: 0.8 },
                  ]}
                >
                  <View style={styles.optionText}>
                    <Text style={styles.optionName}>{option.name}</Text>
                    <Text style={styles.optionMeta}>
                      {formatNumber(option.calories, 0)} kcal · P {formatNumber(option.proteinG, 0)} g · C{' '}
                      {formatNumber(option.carbsG, 0)} g · F {formatNumber(option.fatG, 0)} g
                    </Text>
                    {option.servingSize || option.cuisines.length ? (
                      <Text style={styles.footnote}>
                        {[option.servingSize, option.cuisines.join(', ')].filter(Boolean).join(' · ')}
                      </Text>
                    ) : null}
                    {option.hasRecipe ? (
                      <Pressable
                        accessibilityRole="button"
                        accessibilityLabel={`View recipe for ${option.name}`}
                        onPress={(event) => {
                          event?.stopPropagation?.();
                          router.push(`/recipe/${option.mealId}?from=plan`);
                        }}
                        hitSlop={6}
                        style={({ pressed }) => [styles.recipeLink, pressed && { opacity: 0.7 }]}
                      >
                        <Text style={styles.recipeLinkText}>View Recipe</Text>
                      </Pressable>
                    ) : null}
                  </View>
                  <Pressable
                    accessibilityRole="button"
                    accessibilityLabel={favoriteHeartLabel(option.isFavorite, option.name)}
                    accessibilityState={{ selected: Boolean(option.isFavorite), busy: favoriteBusy }}
                    disabled={favoriteBusy || confirming || busy || favoriteBusyMealId != null}
                    onPress={(event) => {
                      event?.stopPropagation?.();
                      onToggleFavorite(option);
                    }}
                    hitSlop={8}
                    style={({ pressed }) => [styles.favoriteHit, pressed && { opacity: 0.7 }]}
                  >
                    {favoriteBusy ? (
                      <ActivityIndicator color={ui.blushInk} />
                    ) : (
                      <Text style={[styles.favoriteGlyph, option.isFavorite && styles.favoriteGlyphOn]}>
                        {favoriteHeartGlyph(option.isFavorite)}
                      </Text>
                    )}
                  </Pressable>
                  <View style={[styles.radio, isChosen && styles.radioChosen, isSaved && styles.radioConfirmed]}>
                    {isChosen ? <Text style={styles.radioMark}>✓</Text> : null}
                  </View>
                </Pressable>
              );
            })}

            {isRestaurantSlot(slot) ? null : (
              <PillButton
                title={confirmLabel(label, presentation, confirming)}
                onPress={() => confirmSlot(slot)}
                disabled={!presentation.canConfirm || confirming || tracking || busy}
                loading={confirming}
                              />
            )}

            {isRestaurantSlot(slot) ? null : canMarkCompleted(slot) ? (
              <PillButton
                title={completionLabel(slot, tracking)}
                onPress={() => setSlotCompletion(slot, 'Completed')}
                disabled={tracking || confirming || busy}
                loading={tracking}
                              />
            ) : null}
            {isRestaurantSlot(slot) ? null : canUndoCompletion(slot) ? (
              <PillButton light
                title={tracking ? 'Updating…' : 'Undo completion'}
                onPress={() => setSlotCompletion(slot, 'Planned')}
                disabled={tracking || confirming || busy}
              />
            ) : null}

            {relation === 'past' || isRestaurantSlot(slot) ? null : (
              <Pressable
                accessibilityRole="button"
                accessibilityLabel={`Show new ${label.toLowerCase()} options`}
                disabled={busy || confirmingSlotId != null || trackingSlotId != null || plan.requiresDietitianConsultation}
                onPress={() => {
                  setNotice(null);
                  setPendingSlot(slot);
                }}
                hitSlop={6}
                style={({ pressed }) => [styles.newOptions, pressed && { opacity: 0.7 }]}
              >
                <Text style={styles.newOptionsText}>
                  {plan.requiresDietitianConsultation
                    ? '🔒 New options after dietitian review'
                    : relation === 'future' && !plan.swapStatus.canEditOtherDays
                      ? '🔒 Show new options · Premium'
                      : '🔄 Show new options'}
                </Text>
              </Pressable>
            )}
          </Tile>
        );
      })}

      <PillButton title="Grocery list" onPress={() => router.push('/grocery')} />
      <PillButton light title="Budget optimization" onPress={() => router.push('/budget')} />

      <Text style={styles.footnote}>
        Estimates for general wellness planning. Tap an option to select it, then confirm that meal. Confirming a choice
        among the options shown is free and unlimited and is not the same as marking the meal completed. After you eat,
        mark the meal completed so its nutrition counts in tracking. Asking for new options for today's meals uses your
        one free meal change for the day. More changes, and changes on other days, need Premium. The grocery list and
        budget estimate use confirmed meals only.
      </Text>

      <Modal visible={Boolean(prompt)} transparent animationType="fade" onRequestClose={() => setPendingSlot(null)}>
        <View style={styles.dialogBackdrop}>
          <View style={styles.dialog} accessibilityViewIsModal>
            <Text style={styles.dialogTitle} accessibilityRole="header">
              {prompt?.title}
            </Text>
            <Text style={styles.muted}>{prompt?.body}</Text>
            {prompt?.allowed ? (
              <PillButton title="Show new options" onPress={confirmNewOptions} />
            ) : null}
            <PillButton light
              title={prompt?.allowed ? 'Keep these options' : 'OK'}
              onPress={() => setPendingSlot(null)}
            />
          </View>
        </View>
      </Modal>
    </ScreenShell>
  );
}

// FR-056 / FR-057. What can be changed on this day, and the free-day switch.
function ReviewModifyCard({ modification, isFlexibleDay, busy, onToggleFreeDay }) {
  return (
    <Tile style={styles.slotTile}>
      <Text style={styles.cardTitle}>{modification.title}</Text>
      {modification.lines.map((line) => (
        <Text key={line} style={styles.muted}>
          • {line}
        </Text>
      ))}
      {modification.canToggleFreeDay ? (
        <PillButton light
          title={isFlexibleDay ? 'Bring back planned meals' : 'Make this a free day'}
          onPress={onToggleFreeDay}
          disabled={busy}
        />
      ) : null}
      {modification.freeDayLocked ? (
        <Text style={styles.footnote}>🔒 Free days on other days of your plan need Premium.</Text>
      ) : null}
    </Tile>
  );
}

// FR-034. Up to three suitable restaurant dishes for a meal that is set to ordering.
function RestaurantDishes({ label, entry, onLoad, pick, selectedDishId, savedDishId, onTap }) {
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
        <View style={[styles.dishCard, styles.dishCardChosen]}>
          <Text style={styles.chosenTag}>Your choice</Text>
          <Text style={styles.optionName}>{pick.name}</Text>
          <Text style={styles.optionMeta}>
            {[pick.restaurantName, pick.calories != null ? `≈ ${Math.round(pick.calories)} kcal` : null]
              .filter(Boolean)
              .join(' · ')}
          </Text>
        </View>
      ) : null}
      {result.mealCalorieTarget != null ? (
        <Text style={styles.footnote}>Target for this meal ≈ {formatNumber(result.mealCalorieTarget, 0)} kcal</Text>
      ) : null}
      {result.dishes.length === 0 ? (
        <Text style={styles.muted}>No suitable restaurant dishes right now.</Text>
      ) : (
        result.dishes.map((dish) => {
          const chosen = selectedDishId === dish.dishId;
          const saved = chosen && savedDishId === dish.dishId;
          return (
          <Pressable
            key={dish.dishId}
            accessibilityRole="radio"
            accessibilityState={{ selected: chosen }}
            accessibilityLabel={`Select ${dishPrimaryTitle(dish)}`}
            onPress={() => onTap(dish)}
            style={({ pressed }) => [
              styles.dishCard,
              chosen && (saved ? styles.dishCardChosen : styles.optionPending),
              pressed && { opacity: 0.85 },
            ]}
          >
            <View style={styles.dishTitleRow}>
              <Text style={[styles.optionName, styles.dishTitle]}>{dishPrimaryTitle(dish)}</Text>
              <View style={[styles.radio, chosen && styles.radioChosen, saved && styles.radioConfirmed]}>
                {chosen ? <Text style={styles.radioMark}>✓</Text> : null}
              </View>
            </View>
            <Text style={styles.optionMeta}>
              {[dish.restaurantName, dishCaloriesLabel(dish), formatPrice(dish.price, dish.currency, dish.priceRaw)]
                .filter(Boolean)
                .join(' · ')}
            </Text>
            {dish.reasons[0] ? <Text style={styles.footnote}>{dish.reasons[0]}</Text> : null}
            {dish.allergenWarnings.length ? (
              <Text style={styles.dishWarning}>⚠️ {dish.allergenWarnings.join(' ')}</Text>
            ) : null}
          </Pressable>
          );
        })
      )}
      {result.dishes.length ? (
        <Text style={styles.footnote}>
          Tap a dish to select it, then confirm. Your choice is saved on this device only.
        </Text>
      ) : null}
      {exclusions ? <Text style={styles.footnote}>{exclusions}</Text> : null}
      {result.notes.map((note) => (
        <Text key={note} style={styles.footnote}>
          {note}
        </Text>
      ))}
      {result.osmAttribution ? <Text style={styles.footnote}>{result.osmAttribution}</Text> : null}
    </View>
  );
}

const styles = StyleSheet.create({
  center: { paddingVertical: 80, alignItems: 'center' },
  cardTitle: { flex: 1, fontFamily: font.bold, fontSize: 17, color: ui.ink },
  muted: { fontFamily: font.regular, fontSize: 14, lineHeight: 20, color: ui.muted },
  footnote: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  slotTile: { gap: 10, padding: 16 },

  // Day picker
  dayRow: { gap: 8, paddingVertical: 2 },
  dayChip: {
    width: 52,
    paddingVertical: 8,
    borderRadius: uiRadius.row,
    borderWidth: 1,
    borderColor: ui.line,
    backgroundColor: ui.card,
    alignItems: 'center',
    gap: 2,
  },
  dayChipSelected: { backgroundColor: ui.ink, borderColor: ui.ink },
  dayWeekday: { fontFamily: font.medium, fontSize: 11, color: ui.muted },
  dayNumber: { fontFamily: font.bold, fontSize: 17, color: ui.ink },
  dayTextSelected: { color: ui.card },

  // Summary tiles
  summaryTile: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 16 },
  summaryItem: { flex: 1, gap: 2 },
  summaryMeta: { fontFamily: font.medium, fontSize: 12, color: ui.sageInk },
  macroRow: { flexDirection: 'row', gap: 8 },
  macroTile: { flex: 1, paddingVertical: 12, paddingHorizontal: 12 },
  macroValue: { fontFamily: font.bold, fontSize: 18, color: ui.ink },
  macroTarget: { fontFamily: font.medium, fontSize: 11, color: ui.muted },

  // Water
  waterTile: { gap: 6 },
  waterHead: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  waterValue: { fontFamily: font.bold, fontSize: 20, color: ui.ink },
  waterTarget: { fontFamily: font.medium, fontSize: 12, color: ui.mistInk },
  waterPercent: { fontFamily: font.bold, fontSize: 15, color: ui.mistInk },
  waterMeta: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.mistInk },
  waterList: { gap: 6, marginTop: 6 },
  waterRow: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
    backgroundColor: ui.card,
    borderRadius: uiRadius.row,
    paddingVertical: 8,
    paddingHorizontal: 12,
  },
  glass: {
    width: 14,
    height: 20,
    borderBottomLeftRadius: 5,
    borderBottomRightRadius: 5,
    borderTopLeftRadius: 2,
    borderTopRightRadius: 2,
    borderWidth: 1.5,
    borderColor: ui.mistGlassEmpty,
  },
  glassFull: { backgroundColor: ui.mistGlass, borderColor: ui.mistGlass },

  // Meal slots
  slotHeader: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  chosenTag: {
    alignSelf: 'flex-start',
    fontFamily: font.semibold,
    fontSize: 11,
    color: ui.sageInk,
    backgroundColor: ui.card,
    borderRadius: uiRadius.pill,
    paddingHorizontal: 10,
    paddingVertical: 4,
    overflow: 'hidden',
  },
  option: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
    borderRadius: uiRadius.row,
    borderWidth: 1,
    borderColor: ui.line,
    backgroundColor: ui.card,
    padding: 12,
  },
  optionChosen: { borderColor: ui.sageInk, backgroundColor: ui.sage },
  optionPending: { borderColor: ui.sandInk, backgroundColor: ui.sand },
  optionText: { flex: 1, gap: 3 },
  optionName: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  optionMeta: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  recipeLink: { alignSelf: 'flex-start', marginTop: 4, paddingVertical: 2 },
  recipeLinkText: { fontFamily: font.semibold, fontSize: 13, color: ui.sageInk },
  favoriteHit: {
    width: 34,
    height: 34,
    borderRadius: 17,
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: ui.blush,
  },
  favoriteGlyph: { fontSize: 16, color: ui.muted },
  favoriteGlyphOn: { color: ui.blushInk },
  radio: {
    width: 26,
    height: 26,
    borderRadius: 13,
    borderWidth: 1.5,
    borderColor: ui.lineStrong,
    backgroundColor: ui.card,
    alignItems: 'center',
    justifyContent: 'center',
  },
  radioChosen: { borderColor: ui.ink, backgroundColor: ui.ink },
  radioConfirmed: { borderColor: ui.sageInk, backgroundColor: ui.sageInk },
  radioMark: { fontFamily: font.bold, fontSize: 13, color: ui.card },
  newOptions: {
    alignSelf: 'center',
    paddingHorizontal: 14,
    paddingVertical: 8,
    borderRadius: uiRadius.pill,
    backgroundColor: ui.lavender,
  },
  newOptionsText: { fontFamily: font.semibold, fontSize: 13, color: ui.lavenderInk },
  swapPill: {
    alignSelf: 'flex-start',
    backgroundColor: ui.lavender,
    borderRadius: uiRadius.pill,
    paddingHorizontal: 12,
    paddingVertical: 6,
  },
  swapPillUsed: { backgroundColor: ui.line },
  swapText: { fontFamily: font.medium, fontSize: 12, color: ui.lavenderInk },

  // Restaurant dishes
  dishLoading: { alignItems: 'center', gap: 8, paddingVertical: 12 },
  dishList: { gap: 8 },
  dishCard: {
    backgroundColor: ui.card,
    borderColor: ui.line,
    borderRadius: uiRadius.row,
    borderWidth: 1,
    gap: 4,
    padding: 12,
  },
  dishCardChosen: { backgroundColor: ui.sage, borderColor: ui.sageInk },
  dishTitleRow: { alignItems: 'center', flexDirection: 'row', gap: 10 },
  dishTitle: { flex: 1 },
  dishWarning: { fontFamily: font.medium, fontSize: 12, lineHeight: 17, color: ui.sandInk },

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
