import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import { ActivityIndicator, Linking, StyleSheet, Text, View } from 'react-native';
import { getBudgetAccess, recommendBudget } from '../../api/budget';
import { getProfile } from '../../api/profile';
import { ScreenShell } from '../../components/ScreenShell';
import { BottomSheet, CalmRow, Footnote, PhotoHero, TopTitle, calmPageStyles as page } from '../../components/calmPage';
import { restaurantDishPhotoFor } from '../../components/mealPhotos';
import { IconBadge, PillButton, PillToggle, TextLink, TextLinks } from '../../components/modern';
import { MessageBox } from '../../components/ui';
import {
  describeBudgetState,
  describeEmpty,
  dishPrimaryTitle,
  formatMealCategory,
  formatMoney,
  formatNutritionLine,
  isArabicText,
  isRecommendBusy,
  nextLoadingModeAfterSettle,
} from '../../lib/budgetUi';
import { budgetEditPath } from '../../lib/profileReturn';
import { startTimer } from '../../lib/perf';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

const EMPTY_PHOTO = require('../../../assets/images/food/harvest-vegetable-flatlay.jpg');
// Results shown before "Show all", so the page stays about one screen long.
const FIRST_ROWS = 3;

export default function BudgetScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [loadingMode, setLoadingMode] = useState(null);
  const [notice, setNotice] = useState(null);
  const [mode, setMode] = useState('OneMeal');
  const [showAll, setShowAll] = useState(false);
  const [dishSheet, setDishSheet] = useState(null);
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
      setMode(mode);
      setShowAll(false);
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
  const result = state.result;
  const budgetLabel = formatMoney(
    state.profile?.dailyBudget ?? result?.dailyBudget,
    state.profile?.budgetCurrency ?? result?.budgetCurrency,
  );
  const recommendBusy = isRecommendBusy(loadingMode);
  const ready = state.status === 'ready' && !state.missingBudget;
  const hasResult = Boolean(state.result);

  // The page opens straight on "One meal" results instead of waiting for a tap.
  useEffect(() => {
    if (ready && !hasResult && !recommendBusy && !notice) runMode('OneMeal');
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [ready, hasResult]);

  if (view === 'loading') {
    return (
      <ScreenShell variant="modern" topTitle={<TopTitle>Budget</TopTitle>} onBack={back}>
        <View style={page.center}>
          <ActivityIndicator color={ui.ink} />
        </View>
      </ScreenShell>
    );
  }

  if (view === 'error') {
    return (
      <ScreenShell variant="modern" topTitle={<TopTitle>Budget</TopTitle>} onBack={back}>
        <MessageBox {...(state.message || { title: 'Something went wrong.' })} />
        <PillButton title="Try again" onPress={() => load({ soft: false })} />
      </ScreenShell>
    );
  }

  if (view === 'missing-budget') {
    return (
      <ScreenShell variant="modern" topTitle={<TopTitle>Budget</TopTitle>} onBack={back}>
        <PhotoHero source={EMPTY_PHOTO} title="Set a daily food budget" subtitle="We'll find meals that fit it" height={170} />
        <Text style={[page.muted, styles.centerText]}>
          Add how much you spend on food a day, and we'll match restaurant dishes to it. Prices are never invented or converted.
        </Text>
        <PillButton title="Set my budget" onPress={() => router.push(budgetEditPath())} />
      </ScreenShell>
    );
  }

  const dishes = view === 'dishes' && result ? result.dishes : [];
  const combos = view === 'combinations' && result ? result.combinations : [];
  const count = dishes.length || combos.length;

  return (
    <ScreenShell variant="modern" topTitle={<TopTitle>Budget</TopTitle>} onBack={back}>
      <View style={[page.card, page.cardRow, styles.budgetCard]}>
        <IconBadge iconName="wallet-outline" tone="white" size={52} />
        <View style={styles.grow}>
          <Text style={styles.budgetLabel}>Daily food budget</Text>
          <Text style={styles.budgetValue}>{budgetLabel || '—'}</Text>
        </View>
        <TextLink title="Change" icon={null} onPress={() => router.push(budgetEditPath())} />
      </View>

      <PillToggle
        options={[
          { value: 'OneMeal', label: 'One meal' },
          { value: 'MultipleMeals', label: 'Whole day' },
        ]}
        value={mode}
        onChange={(next) => runMode(next)}
        disabled={recommendBusy}
      />

      {notice ? <MessageBox {...notice} /> : null}

      {recommendBusy ? (
        <View style={styles.busy}>
          <ActivityIndicator color={ui.ink} />
        </View>
      ) : null}

      {!recommendBusy && (view === 'empty-dishes' || view === 'empty-combinations') ? (
        <View style={page.card}>
          <Text style={page.cardTitle}>No matches</Text>
          <Text style={page.muted}>{describeEmpty(result)}</Text>
        </View>
      ) : null}

      {!recommendBusy && dishes.length ? (
        <>
          <Text style={page.section}>Best value for one meal</Text>
          <View style={page.list}>
            {(showAll ? dishes : dishes.slice(0, FIRST_ROWS)).map((dish) => (
              <DishRow key={dish.dishId} dish={dish} onPress={() => setDishSheet(dish)} />
            ))}
          </View>
        </>
      ) : null}

      {!recommendBusy && combos.length ? (
        <>
          <Text style={page.section}>Ways to eat out all day</Text>
          {(showAll ? combos : combos.slice(0, 1)).map((combo, index) => (
            <View key={`combo-${index}`} style={[page.card, styles.combo]}>
              <View style={styles.comboHead}>
                <Text style={page.cardTitle}>Option {index + 1}</Text>
                <Text style={styles.comboTotal}>
                  {formatMoney(combo.totalPrice, combo.currency) || '—'}
                  <Text style={page.muted}>  · {formatMoney(combo.remainingBudget, combo.currency) || '—'} left</Text>
                </Text>
              </View>
              {combo.slots.map((slot) => (
                <DishRow
                  key={`${slot.mealCategory}-${slot.dish.dishId}`}
                  dish={slot.dish}
                  label={formatMealCategory(slot.mealCategory)}
                  onPress={() => setDishSheet(slot.dish)}
                />
              ))}
            </View>
          ))}
        </>
      ) : null}

      {!recommendBusy && count > (dishes.length ? FIRST_ROWS : 1) && !showAll ? (
        <TextLinks>
          <TextLink title={`Show all ${count}`} onPress={() => setShowAll(true)} />
        </TextLinks>
      ) : null}

      {result?.notes?.map((note) => (
        <Footnote key={note}>{note}</Footnote>
      ))}
      {result ? <Footnote>{result.osmAttribution} · your meal plan is never changed from here</Footnote> : null}

      <BottomSheet visible={Boolean(dishSheet)} title={dishSheet ? dishPrimaryTitle(dishSheet) : ''} onClose={() => setDishSheet(null)}>
        {dishSheet ? <DishDetails dish={dishSheet} /> : null}
      </BottomSheet>
    </ScreenShell>
  );
}

function DishRow({ dish, label, onPress }) {
  const title = dishPrimaryTitle(dish);
  const sub = [label, dish.restaurantName, dish.caloriesRange || (dish.estimatedCalories != null ? `${dish.estimatedCalories} kcal` : null)]
    .filter(Boolean)
    .join(' · ');
  return (
    <CalmRow
      photo={restaurantDishPhotoFor(dish)}
      iconName="restaurant-outline"
      tone="sand"
      title={title}
      subtitle={sub}
      right={<Text style={styles.price}>{formatMoney(dish.price, dish.currency, dish.priceRaw) || '—'}</Text>}
      onPress={onPress}
    />
  );
}

function DishDetails({ dish }) {
  return (
    <>
      <Text style={page.muted}>
        {[dish.restaurantName, formatMealCategory(dish.mealCategory)].filter(Boolean).join(' · ')}
      </Text>
      <Text style={styles.reason}>
        {[formatMoney(dish.price, dish.currency, dish.priceRaw), formatNutritionLine(dish)].filter(Boolean).join(' · ')}
      </Text>
      {dish.dietaryType ? <Text style={page.muted}>Dietary: {dish.dietaryType}</Text> : null}
      {dish.allergenWarnings.map((warning) => (
        <Text key={warning} style={styles.warning}>{warning}</Text>
      ))}
      {dish.reasons.map((reason) => (
        <Text key={reason} style={styles.reason}>{reason}</Text>
      ))}
      {dish.missingDataNotes.map((note) => (
        <Footnote key={note}>{note}</Footnote>
      ))}
      {dish.googleMapsUrl ? <PillButton title="Open in Google Maps" onPress={() => Linking.openURL(dish.googleMapsUrl)} /> : null}
    </>
  );
}

const styles = StyleSheet.create({
  centerText: { textAlign: 'center' },
  grow: { flex: 1 },
  budgetCard: { backgroundColor: ui.sand, borderWidth: 0 },
  budgetLabel: { fontFamily: font.medium, fontSize: 12, color: ui.sandInk },
  budgetValue: { fontFamily: font.heavy, fontSize: 26, color: ui.ink },
  busy: { paddingVertical: 30, alignItems: 'center' },
  combo: { gap: 8 },
  comboHead: { gap: 2 },
  comboTotal: { fontFamily: font.bold, fontSize: 15, color: ui.ink },
  price: { fontFamily: font.bold, fontSize: 14, color: ui.ink },
  reason: { fontFamily: font.medium, fontSize: 13, lineHeight: 19, color: ui.ink },
  warning: { fontFamily: font.medium, fontSize: 13, lineHeight: 19, color: ui.blushInk },
});
