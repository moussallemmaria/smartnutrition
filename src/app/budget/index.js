import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Linking, Pressable, StyleSheet, Text, View } from 'react-native';
import { getBudgetAccess, recommendBudget } from '../../api/budget';
import { getProfile } from '../../api/profile';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  describeBudgetState,
  describeEmpty,
  dishPrimaryTitle,
  formatMealCategory,
  formatMoney,
  formatNutritionLine,
  isArabicText,
  isRecommendBusy,
  modeButtonLoading,
  nextLoadingModeAfterSettle,
  premiumAdvancedPrompt,
  shouldRenderMenuPhoto,
} from '../../lib/budgetUi';
import { budgetEditPath } from '../../lib/profileReturn';
import { startTimer } from '../../lib/perf';
import { clearSession, loadSession } from '../../session';
import { calmColors as colors, calmRadius as radius } from '../../theme';
import { calmSheet } from '../../components/calm';

export default function BudgetScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [loadingMode, setLoadingMode] = useState(null);
  const [notice, setNotice] = useState(null);
  const requestIdRef = useRef(0);
  const hasReadyRef = useRef(false);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async ({ soft = false } = {}) => {
    const timer = startTimer('budget.load');
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }

      if (!soft || !hasReadyRef.current) {
        setState({ status: 'loading' });
      }
      setNotice(null);

      const [accessResult, profileResult] = await Promise.all([
        getBudgetAccess(session.accessToken),
        getProfile(session.accessToken),
      ]);
      if (accessResult.unauthorized || profileResult.unauthorized) {
        await expired();
        return;
      }
      if (!accessResult.ok) {
        setState({ status: 'error', message: accessResult });
        return;
      }

      const profile = profileResult.ok ? profileResult.profile : null;
      const missingBudget =
        profile == null
        || profile.dailyBudget == null
        || !profile.budgetCurrency;

      hasReadyRef.current = true;
      setState((current) => ({
        status: 'ready',
        access: accessResult.access,
        profile,
        missingBudget,
        result: soft ? current.result : null,
      }));
    } catch (error) {
      setState({
        status: 'error',
        message: {
          kind: 'error',
          title: error?.message || 'Budget optimization could not be loaded.',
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

  const runMode = async (mode) => {
    if (isRecommendBusy(loadingMode)) return;

    const requestId = ++requestIdRef.current;
    const timer = startTimer(`budget.recommend.${mode}`);
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }
      setLoadingMode(mode);
      setNotice(null);
      const result = await recommendBudget(session.accessToken, mode);
      if (requestId !== requestIdRef.current) return;
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setNotice(result);
        return;
      }
      setState((current) => ({
        ...current,
        access: result.result?.access ?? current.access,
        result: result.result,
        missingBudget:
          result.result?.dailyBudget == null || !result.result?.budgetCurrency,
      }));
    } catch (error) {
      if (requestId !== requestIdRef.current) return;
      setNotice({
        kind: 'error',
        title: error?.message || 'Budget restaurant recommendations could not be loaded.',
      });
    } finally {
      if (requestId === requestIdRef.current) {
        setLoadingMode(nextLoadingModeAfterSettle());
      }
      timer.end();
    }
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const view = describeBudgetState({
    loading: state.status === 'loading',
    error: state.status === 'error' ? state.message : null,
    missingBudget: state.missingBudget,
    result: state.result,
  });
  const upgradeHint = premiumAdvancedPrompt(state.access);
  const result = state.result;
  const budgetLabel = formatMoney(
    state.profile?.dailyBudget ?? result?.dailyBudget,
    state.profile?.budgetCurrency ?? result?.budgetCurrency,
  );
  const recommendBusy = isRecommendBusy(loadingMode);

  if (view === 'loading') {
    return (
      <ScreenShell variant="modern" title="Budget Optimization" onBack={back}>
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
          <Text style={styles.muted}>Loading budget optimization…</Text>
        </View>
      </ScreenShell>
    );
  }

  if (view === 'error') {
    return (
      <ScreenShell variant="modern" title="Budget Optimization" onBack={back}>
        <MessageBox {...(state.message || { title: 'Something went wrong.' })} />
        <GhostButton title="Try again" onPress={() => load({ soft: false })} />
        <GhostButton title="Back to home" onPress={() => router.replace('/home')} />
      </ScreenShell>
    );
  }

  return (
    <ScreenShell variant="modern" title="Budget Optimization" onBack={back}>
      <View style={styles.card}>
        <Text style={styles.cardTitle}>
          {state.access?.isAdvanced
            ? 'Advanced restaurant budget recommendations'
            : 'Basic restaurant budget recommendations'}
        </Text>
        <Text style={styles.muted}>
          Match restaurant dishes from imported menus to your nutritional plan and daily food budget. Prices are never
          invented or converted.
        </Text>
        <Text style={styles.budgetLine}>
          Daily budget: {budgetLabel || 'Not set on your profile'}
        </Text>
        {upgradeHint ? (
          <View style={styles.hintBox}>
            <Text style={styles.hintTitle}>{upgradeHint.title}</Text>
            <Text style={styles.hintText}>{upgradeHint.body}</Text>
          </View>
        ) : null}
      </View>

      {notice ? <MessageBox {...notice} /> : null}

      {view === 'missing-budget' ? (
        <View style={styles.card}>
          <Text style={styles.cardTitle}>Set your food budget</Text>
          <Text style={styles.muted}>
            Budget Optimization uses the daily budget and currency already saved on your profile (step 9 — Meals and
            budget).
          </Text>
          <PrimaryButton
            title="Edit profile budget"
            onPress={() => router.push(budgetEditPath())}
            showArrow={false}
          />
        </View>
      ) : (
        <View style={styles.card}>
          <Text style={styles.cardTitle}>Choose a mode</Text>
          <View style={[styles.modeBlock, loadingMode === 'OneMeal' && styles.modeSelected]}>
            <PrimaryButton
              title="One Meal"
              onPress={() => runMode('OneMeal')}
              loading={modeButtonLoading(loadingMode, 'OneMeal')}
              disabled={recommendBusy && loadingMode !== 'OneMeal'}
              showArrow={false}
            />
            <Text style={styles.muted}>Find one restaurant dish within my daily budget.</Text>
          </View>
          <View style={[styles.modeBlock, loadingMode === 'MultipleMeals' && styles.modeSelected]}>
            <PrimaryButton
              title="Multiple Meals"
              onPress={() => runMode('MultipleMeals')}
              loading={modeButtonLoading(loadingMode, 'MultipleMeals')}
              disabled={recommendBusy && loadingMode !== 'MultipleMeals'}
              showArrow={false}
            />
            <Text style={styles.muted}>
              Find a combination of restaurant dishes within my daily budget. The budget is not split automatically.
            </Text>
          </View>
          <GhostButton title="Edit profile budget" onPress={() => router.push(budgetEditPath())} />
        </View>
      )}

      {view === 'empty-dishes' || view === 'empty-combinations' ? (
        <View style={styles.card}>
          <Text style={styles.cardTitle}>No matches</Text>
          <Text style={styles.muted}>{describeEmpty(result)}</Text>
        </View>
      ) : null}

      {view === 'dishes' && result
        ? result.dishes.map((dish) => <DishCard key={dish.dishId} dish={dish} />)
        : null}

      {view === 'combinations' && result
        ? result.combinations.map((combo, index) => (
            <View key={`combo-${index}`} style={styles.card}>
              <Text style={styles.cardTitle}>Combination {index + 1}</Text>
              <Text style={styles.budgetLine}>
                Total {formatMoney(combo.totalPrice, combo.currency)} · Remaining{' '}
                {formatMoney(combo.remainingBudget, combo.currency)}
              </Text>
              {combo.slots.map((slot) => (
                <View key={`${slot.mealCategory}-${slot.dish.dishId}`} style={styles.slotBlock}>
                  <Text style={styles.slotLabel}>{formatMealCategory(slot.mealCategory)}</Text>
                  <DishCard dish={slot.dish} mealCategory={slot.mealCategory} nested />
                </View>
              ))}
              {combo.reasons.map((reason) => (
                <Text key={reason} style={styles.reason}>
                  {reason}
                </Text>
              ))}
              {combo.missingDataNotes.map((note) => (
                <Text key={note} style={styles.missing}>
                  {note}
                </Text>
              ))}
            </View>
          ))
        : null}

      {result?.notes?.map((note) => (
        <Text key={note} style={styles.footnote}>
          {note}
        </Text>
      ))}

      {result ? (
        <Text style={styles.footnote}>
          {result.osmAttribution}. Recommendations never rewrite your meal plan automatically — use the plan screen and
          existing meal-change rules if you want to swap.
        </Text>
      ) : null}
    </ScreenShell>
  );
}

function DishCard({ dish, mealCategory = null, nested = false }) {
  const title = dishPrimaryTitle(dish);
  const category = formatMealCategory(mealCategory ?? dish.mealCategory);
  const showPhoto = shouldRenderMenuPhoto(dish);
  return (
    <View style={[styles.card, nested && styles.nestedCard]}>
      {showPhoto ? null : null}
      <Text style={[styles.itemTitle, isArabicText(title) ? styles.rtl : null]}>{title}</Text>
      <Text style={styles.muted}>{dish.restaurantName}</Text>
      <Text style={styles.metaLine}>{category}</Text>
      <Text style={styles.budgetLine}>
        {formatMoney(dish.price, dish.currency, dish.priceRaw)}
      </Text>
      <Text style={styles.muted}>{formatNutritionLine(dish)}</Text>
      {dish.dietaryType ? <Text style={styles.muted}>Dietary: {dish.dietaryType}</Text> : null}
      {dish.allergenWarnings.map((warning) => (
        <Text key={warning} style={styles.missing}>
          {warning}
        </Text>
      ))}
      {dish.reasons.map((reason) => (
        <Text key={reason} style={styles.reason}>
          {reason}
        </Text>
      ))}
      {dish.missingDataNotes.map((note) => (
        <Text key={note} style={styles.missing}>
          {note}
        </Text>
      ))}
      {dish.googleMapsUrl ? (
        <Pressable onPress={() => Linking.openURL(dish.googleMapsUrl)}>
          <Text style={styles.link}>Open in Google Maps</Text>
        </Pressable>
      ) : null}
    </View>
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
  nestedCard: {
    backgroundColor: 'rgba(255,255,255,0.7)',
    padding: 12,
  },
  cardTitle: {
    fontSize: 17,
    fontWeight: '800',
    color: colors.text,
  },
  itemTitle: {
    fontSize: 16,
    fontWeight: '700',
    color: colors.text,
  },
  muted: {
    fontSize: 14,
    lineHeight: 20,
    color: colors.muted,
  },
  metaLine: {
    fontSize: 13,
    fontWeight: '600',
    color: colors.text,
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
  modeBlock: {
    gap: 6,
    padding: 4,
    borderRadius: radius.card,
  },
  modeSelected: {
    backgroundColor: colors.green,
  },
  slotBlock: {
    gap: 6,
  },
  slotLabel: {
    fontSize: 13,
    fontWeight: '700',
    color: colors.text,
  },
  reason: {
    fontSize: 13,
    lineHeight: 18,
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
  link: {
    fontSize: 14,
    fontWeight: '700',
    color: colors.buttonText,
  },
  rtl: {
    textAlign: 'right',
    writingDirection: 'rtl',
  },
});
