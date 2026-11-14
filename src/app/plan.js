import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, Modal, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import { generateMealPlan, getCurrentMealPlan, getMealPlanSettings, requestNewOptions, selectMeal } from '../api/mealPlan';
import { ChoiceChips } from '../components/form';
import { ScreenShell } from '../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../components/ui';
import {
  canSwap,
  dayRelation,
  dayTotals,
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
import { formatNumber } from '../lib/nutritionAssessmentUi';
import { clearSession, loadSession } from '../session';
import { colors, radius } from '../theme';

const SLOT_TINTS = {
  Breakfast: colors.yellow,
  Lunch: colors.green,
  Dinner: colors.lavender,
  Snack: colors.peach,
  Drink: colors.blue,
};

// FR-010 to FR-017: create a plan, view each day's schedule, choose one of the
// suggested options for each meal (free, can be changed), and ask for new
// options for a meal (one free change per day; more need Premium).
export default function PlanScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [days, setDays] = useState(7);
  const [dayIndex, setDayIndex] = useState(0);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState(null);
  // FR-015: the meal whose options the user asked to replace, waiting for confirmation.
  const [pendingSlot, setPendingSlot] = useState(null);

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

    const [planResult, settingsResult] = await Promise.all([
      getCurrentMealPlan(session.accessToken),
      getMealPlanSettings(session.accessToken),
    ]);
    if (planResult.unauthorized || settingsResult.unauthorized) {
      await expired();
      return;
    }
    if (!planResult.ok) {
      setState({ status: 'error', message: planResult });
      return;
    }

    const settings = settingsResult.ok
      ? settingsResult.settings
      : { supportedPeriods: [3, 7, 14], defaultPeriod: 7, optionsPerMeal: 3 };
    setState({ status: planResult.plan ? 'plan' : 'empty', plan: planResult.plan, settings });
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

  // Choosing among the shown options is free and can be changed any time.
  const choose = async (slot, option) => {
    if (busy || slot.selectedMealId === option.mealId) return;
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    setBusy(true);
    setNotice(null);
    const result = await selectMeal(session.accessToken, slot.slotId, option.mealId);
    setBusy(false);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setNotice(result);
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
      setNotice(result);
      if (result.subscriptionRequired) {
        setState((current) => ({
          ...current,
          plan: { ...current.plan, swapStatus: { ...current.plan.swapStatus, freeSwapAvailable: false } },
        }));
      }
      return;
    }
    applySlot(result);
    setNotice({
      kind: 'success',
      title: `Here are ${result.slot.options.length} new ${slotLabel(slot.slotType).toLowerCase()} options. Choose the one you'd like.`,
    });
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));

  if (state.status === 'loading') {
    return (
      <ScreenShell title="Your meal plan" onBack={back}>
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'error') {
    return (
      <ScreenShell title="Your meal plan" onBack={back}>
        <MessageBox {...state.message} />
        <GhostButton title="Try again" onPress={load} />
      </ScreenShell>
    );
  }

  if (state.status === 'empty') {
    const periods = state.settings.supportedPeriods.map((value) => ({ value, label: `${value} days` }));
    return (
      <ScreenShell title="Create your meal plan" onBack={back}>
        <View style={styles.card}>
          <Text style={styles.cardTitle}>How many days should it cover?</Text>
          <ChoiceChips options={periods} value={days} onChange={setDays} tint={colors.green} disabled={busy} />
          <Text style={styles.muted}>
            Each meal comes with {state.settings.optionsPerMeal} options built from your nutrition targets, preferences,
            and favourite cuisines. Foods you're allergic to or dislike are never included.
          </Text>
          <PrimaryButton title="Create my plan" onPress={create} loading={busy} />
        </View>
        {notice ? <MessageBox {...notice} /> : null}
        {notice?.blocked ? (
          <GhostButton
            title="Go to nutrition assessment"
            onPress={() => router.navigate('/nutrition-assessment')}
            tint={colors.green}
          />
        ) : null}
      </ScreenShell>
    );
  }

  const { plan } = state;
  const day = plan.days[dayIndex] ?? plan.days[0];
  const totals = dayTotals(day);
  // Compare plan days with the server's idea of today (the profile time zone).
  const relation = dayRelation(day.date, plan.swapStatus.today ?? isoDate());
  const prompt = pendingSlot ? describeNewOptionsPrompt(plan.swapStatus, pendingSlot.slotType, relation) : null;

  return (
    <ScreenShell title="Your meal plan" subtitle={formatPlanRange(plan)} onBack={back}>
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

      <View style={styles.summary}>
        <View style={styles.summaryItem}>
          <Text style={styles.summaryLabel}>Chosen so far</Text>
          <Text style={styles.summaryValue}>
            {formatNumber(totals.calories, 0)}
            <Text style={styles.summaryUnit}> / {formatNumber(plan.targets.calorieTarget, 0)} kcal</Text>
          </Text>
          <Text style={styles.footnote}>
            {totals.chosen} of {totals.slots} chosen · P {formatNumber(totals.proteinG, 0)} g · C {formatNumber(totals.carbsG, 0)} g · F{' '}
            {formatNumber(totals.fatG, 0)} g
          </Text>
        </View>
        <View style={styles.waterPill}>
          <Text style={styles.waterText}>💧 {formatNumber((day.waterTargetMl ?? plan.targets.waterTargetMl) / 1000, 1)} L</Text>
        </View>
      </View>

      <View style={[styles.swapPill, !canSwap(plan.swapStatus) && styles.swapPillUsed]}>
        <Text style={styles.swapText}>🔁 {describeSwapStatus(plan.swapStatus)}</Text>
      </View>

      {notice ? <MessageBox {...notice} /> : null}

      {day.slots.map((slot) => (
        <View key={slot.slotId} style={styles.card}>
          <View style={styles.slotHeader}>
            <View style={[styles.slotIcon, { backgroundColor: SLOT_TINTS[slot.slotType] ?? colors.green }]}>
              <Text style={styles.slotIconText}>{slotIcon(slot.slotType)}</Text>
            </View>
            <Text style={styles.cardTitle}>{slotLabel(slot.slotType)}</Text>
            {slot.selectedMealId ? <Text style={styles.chosenTag}>Chosen</Text> : null}
          </View>

          {slot.options.map((option) => {
            const isChosen = slot.selectedMealId === option.mealId;
            return (
              <Pressable
                key={option.mealId}
                accessibilityRole="button"
                accessibilityLabel={`Choose ${option.name}`}
                accessibilityState={{ selected: isChosen, disabled: isChosen || busy }}
                disabled={isChosen || busy}
                onPress={() => choose(slot, option)}
                style={({ pressed }) => [
                  styles.option,
                  isChosen && styles.optionChosen,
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
                </View>
                <View style={[styles.radio, isChosen && styles.radioChosen]}>
                  {isChosen ? <Text style={styles.radioMark}>✓</Text> : null}
                </View>
              </Pressable>
            );
          })}

          {relation === 'past' ? null : (
            <Pressable
              accessibilityRole="button"
              accessibilityLabel={`Show new ${slotLabel(slot.slotType).toLowerCase()} options`}
              disabled={busy}
              onPress={() => {
                setNotice(null);
                setPendingSlot(slot);
              }}
              hitSlop={6}
              style={({ pressed }) => [styles.newOptions, pressed && { opacity: 0.7 }]}
            >
              <Text style={styles.newOptionsText}>
                {relation === 'future' && !plan.swapStatus.canEditOtherDays ? '🔒 Show new options · Premium' : '🔄 Show new options'}
              </Text>
            </Pressable>
          )}
        </View>
      ))}

      <Text style={styles.footnote}>
        Estimates for general wellness planning. You can switch between the options shown at any time. Asking for new
        options for today's meals uses your one free meal change for the day. More changes, and changes on other days,
        need Premium.
      </Text>

      <Modal visible={Boolean(prompt)} transparent animationType="fade" onRequestClose={() => setPendingSlot(null)}>
        <View style={styles.dialogBackdrop}>
          <View style={styles.dialog} accessibilityViewIsModal>
            <Text style={styles.dialogTitle} accessibilityRole="header">
              {prompt?.title}
            </Text>
            <Text style={styles.muted}>{prompt?.body}</Text>
            {prompt?.allowed ? (
              <PrimaryButton title="Show new options" onPress={confirmNewOptions} showArrow={false} />
            ) : null}
            <GhostButton
              title={prompt?.allowed ? 'Keep these options' : 'OK'}
              onPress={() => setPendingSlot(null)}
            />
          </View>
        </View>
      </Modal>
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  center: {
    paddingVertical: 80,
    alignItems: 'center',
  },
  card: {
    backgroundColor: 'rgba(255,255,255,0.92)',
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 16,
    gap: 10,
  },
  cardTitle: {
    flex: 1,
    fontSize: 17,
    fontWeight: '800',
    color: colors.text,
  },
  muted: {
    fontSize: 14,
    lineHeight: 20,
    color: colors.muted,
  },
  footnote: {
    fontSize: 12,
    lineHeight: 17,
    color: colors.muted,
  },
  dayRow: {
    gap: 8,
    paddingVertical: 2,
  },
  dayChip: {
    width: 52,
    paddingVertical: 8,
    borderRadius: 16,
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.white,
    alignItems: 'center',
    gap: 2,
  },
  dayChipSelected: {
    backgroundColor: colors.buttonText,
    borderColor: colors.buttonText,
  },
  dayWeekday: {
    fontSize: 11,
    fontWeight: '600',
    color: colors.muted,
  },
  dayNumber: {
    fontSize: 17,
    fontWeight: '800',
    color: colors.text,
  },
  dayTextSelected: {
    color: colors.white,
  },
  summary: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
    backgroundColor: colors.yellow,
    borderRadius: radius.card,
    padding: 16,
  },
  summaryItem: {
    flex: 1,
    gap: 2,
  },
  summaryLabel: {
    fontSize: 12,
    fontWeight: '700',
    color: colors.muted,
    textTransform: 'uppercase',
    letterSpacing: 0.8,
  },
  summaryValue: {
    fontSize: 22,
    fontWeight: '800',
    color: colors.text,
  },
  summaryUnit: {
    fontSize: 13,
    fontWeight: '600',
    color: colors.muted,
  },
  waterPill: {
    backgroundColor: colors.blue,
    borderRadius: radius.pill,
    paddingHorizontal: 12,
    paddingVertical: 8,
  },
  waterText: {
    fontSize: 13,
    fontWeight: '700',
    color: colors.text,
  },
  slotHeader: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 10,
  },
  slotIcon: {
    width: 38,
    height: 38,
    borderRadius: 13,
    alignItems: 'center',
    justifyContent: 'center',
  },
  slotIconText: {
    fontSize: 18,
  },
  chosenTag: {
    fontSize: 12,
    fontWeight: '700',
    color: colors.success,
    backgroundColor: colors.green,
    borderRadius: radius.pill,
    paddingHorizontal: 10,
    paddingVertical: 4,
    overflow: 'hidden',
  },
  option: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
    borderRadius: 18,
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.white,
    padding: 12,
  },
  optionChosen: {
    borderColor: colors.focus,
    backgroundColor: colors.green,
  },
  newOptions: {
    alignSelf: 'center',
    paddingHorizontal: 14,
    paddingVertical: 8,
    borderRadius: radius.pill,
    backgroundColor: colors.lavender,
  },
  newOptionsText: {
    fontSize: 13,
    fontWeight: '700',
    color: colors.text,
  },
  swapPill: {
    alignSelf: 'flex-start',
    backgroundColor: colors.lavender,
    borderRadius: radius.pill,
    paddingHorizontal: 12,
    paddingVertical: 6,
  },
  swapPillUsed: {
    backgroundColor: colors.border,
  },
  swapText: {
    fontSize: 13,
    fontWeight: '600',
    color: colors.text,
  },
  dialogBackdrop: {
    flex: 1,
    backgroundColor: 'rgba(37,37,37,0.35)',
    alignItems: 'center',
    justifyContent: 'center',
    padding: 16,
  },
  dialog: {
    width: '100%',
    maxWidth: 420,
    backgroundColor: colors.background,
    borderRadius: radius.card,
    padding: 22,
    gap: 12,
  },
  dialogTitle: {
    fontSize: 20,
    fontWeight: '800',
    color: colors.text,
    letterSpacing: -0.3,
  },
  optionText: {
    flex: 1,
    gap: 3,
  },
  optionName: {
    fontSize: 15,
    fontWeight: '700',
    color: colors.text,
  },
  optionMeta: {
    fontSize: 13,
    color: colors.text,
  },
  radio: {
    width: 26,
    height: 26,
    borderRadius: 13,
    borderWidth: 2,
    borderColor: colors.inputBorder,
    alignItems: 'center',
    justifyContent: 'center',
  },
  radioChosen: {
    borderColor: colors.success,
    backgroundColor: colors.success,
  },
  radioMark: {
    fontSize: 14,
    fontWeight: '800',
    color: colors.white,
  },
});
