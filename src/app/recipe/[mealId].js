import { router, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { getFavoriteStatus, toggleFavorite } from '../../api/favorites';
import { getRecipe } from '../../api/homeCooking';
import { ScreenShell } from '../../components/ScreenShell';
import { BottomSheet, Footnote, PhotoHero, calmPageStyles as page } from '../../components/calmPage';
import { dishPhotoFor } from '../../components/mealPhotos';
import { PillButton, PillToggle, TONES, TextLink, TextLinks } from '../../components/modern';
import { MessageBox } from '../../components/ui';
import {
  describeRecipeState,
  formatIngredientLine,
  isArabicText,
  nutritionBasisLabel,
} from '../../lib/homeCookingUi';
import { formatNumber } from '../../lib/nutritionAssessmentUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

// Lines shown before "+ N more" opens the full list in a sheet, so the page fits one screen.
const PREVIEW_LINES = 4;

export default function RecipeScreen() {
  const { mealId, from } = useLocalSearchParams();
  const id = Array.isArray(mealId) ? mealId[0] : mealId;
  const [state, setState] = useState({ status: 'loading' });
  const [tab, setTab] = useState('ingredients');
  const [fullList, setFullList] = useState(false);
  const [favorite, setFavorite] = useState(null); // null = unknown (heart hidden)
  const [savingFavorite, setSavingFavorite] = useState(false);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async ({ force = false } = {}) => {
    setState({ status: 'loading' });
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }
      if (!id) {
        setState({ status: 'unavailable', message: { title: 'No meal was selected for this recipe.' } });
        return;
      }

      const result = await getRecipe(session.accessToken, id, { force });
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (result.unavailable) {
        setState({ status: 'unavailable', message: result });
        return;
      }
      if (!result.ok) {
        setState({ status: 'error', message: result });
        return;
      }
      setState({ status: 'ready', recipe: result.recipe, session });
      getFavoriteStatus(session.accessToken, id).then((status) => {
        if (status.ok) setFavorite(status.isFavorite);
      });
    } catch (error) {
      setState({
        status: 'error',
        message: { kind: 'error', title: error?.message || 'The recipe could not be loaded.' },
      });
    }
  }, [expired, id]);

  useEffect(() => {
    load();
  }, [load]);

  const onFavorite = async () => {
    if (state.status !== 'ready' || favorite == null || savingFavorite) return;
    setSavingFavorite(true);
    const result = await toggleFavorite(state.session.accessToken, id, favorite);
    setSavingFavorite(false);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (result.ok) setFavorite(result.isFavorite);
  };

  const back = () => {
    if (router.canGoBack()) {
      router.back();
      return;
    }
    router.replace(from === 'plan' ? '/plan' : '/home');
  };

  const view = describeRecipeState({
    loading: state.status === 'loading',
    error: state.status === 'error' ? state.message : null,
    unavailable: state.status === 'unavailable',
    recipe: state.recipe,
  });

  if (view === 'loading') {
    return (
      <ScreenShell variant="modern" onBack={back}>
        <View style={page.center}>
          <ActivityIndicator color={ui.ink} />
        </View>
      </ScreenShell>
    );
  }

  if (view === 'error') {
    return (
      <ScreenShell variant="modern" onBack={back}>
        <MessageBox {...(state.message || { title: 'Something went wrong.' })} />
        <PillButton title="Try again" onPress={() => load({ force: true })} />
      </ScreenShell>
    );
  }

  if (view === 'unavailable' || view === 'empty') {
    return (
      <ScreenShell variant="modern" onBack={back}>
        <MessageBox
          kind="warning"
          title={state.message?.title || 'There is no full home recipe for this meal yet.'}
        />
        <TextLinks>
          <TextLink title="Back to my plan" onPress={() => router.replace('/plan')} />
        </TextLinks>
      </ScreenShell>
    );
  }

  const recipe = state.recipe;
  const arabicTitle = isArabicText(recipe.title);
  const minutes = (recipe.preparationTimeMinutes ?? 0) + (recipe.cookingTimeMinutes ?? 0);
  const meta = [
    recipe.mealType || null,
    minutes ? `${minutes} min` : null,
    recipe.servings === 1 ? '1 serving' : `${recipe.servings} servings`,
  ].filter(Boolean).join(' · ');
  const macros = [
    [formatNumber(recipe.nutrition.calories, 0), 'kcal', 'sand'],
    [`${formatNumber(recipe.nutrition.proteinG, 0)} g`, 'protein', 'sage'],
    [`${formatNumber(recipe.nutrition.carbsG, 0)} g`, 'carbs', 'lavender'],
    [`${formatNumber(recipe.nutrition.fatG, 0)} g`, 'fat', 'blush'],
  ];
  const lines = tab === 'ingredients'
    ? recipe.ingredients.map((item) => ({ key: `${item.foodId}-${item.name}`, text: formatIngredientLine(item) }))
    : recipe.steps.map((step) => ({ key: String(step.stepNumber), number: step.stepNumber, text: step.instruction }));
  const more = lines.length - PREVIEW_LINES;

  const Line = ({ line }) => (
    <View style={styles.line}>
      {line.number != null ? <Text style={styles.stepNumber}>{line.number}</Text> : <Text style={styles.dot}>•</Text>}
      <Text style={styles.lineText}>{line.text}</Text>
    </View>
  );

  return (
    <ScreenShell variant="modern" onBack={back}>
      <PhotoHero source={dishPhotoFor(recipe.title, recipe.mealType)} height={200}>
        {favorite != null ? (
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={favorite ? 'Remove from favorites' : 'Add to favorites'}
            accessibilityState={{ selected: favorite, busy: savingFavorite }}
            onPress={onFavorite}
            style={({ pressed }) => [styles.heart, pressed && page.pressed]}
          >
            <Ionicons name={favorite ? 'heart' : 'heart-outline'} size={20} color={ui.blushInk} />
          </Pressable>
        ) : null}
      </PhotoHero>

      <View style={styles.titleBlock}>
        <Text style={[styles.title, arabicTitle && styles.rtl]} accessibilityRole="header">
          {recipe.title}
        </Text>
        {meta ? <Text style={page.muted}>{meta}</Text> : null}
      </View>

      <View style={styles.macros}>
        {macros.map(([value, label, tone]) => (
          <View key={label} style={[styles.macro, { backgroundColor: TONES[tone].bg }]}>
            <Text style={styles.macroValue}>{value}</Text>
            <Text style={[styles.macroLabel, { color: TONES[tone].ink }]}>{label}</Text>
          </View>
        ))}
      </View>

      <PillToggle
        options={[
          { value: 'ingredients', label: 'Ingredients' },
          { value: 'steps', label: 'Steps' },
        ]}
        value={tab}
        onChange={setTab}
      />

      <View style={page.card}>
        {lines.slice(0, PREVIEW_LINES).map((line) => (
          <Line key={line.key} line={line} />
        ))}
        {more > 0 ? (
          <Pressable accessibilityRole="button" onPress={() => setFullList(true)} style={styles.more}>
            <Text style={page.link}>+ {more} more →</Text>
          </Pressable>
        ) : null}
      </View>

      {recipe.nutrition.isEstimate ? (
        <Footnote>
          {nutritionBasisLabel(recipe.nutritionBasis)} · {recipe.nutritionSourceNote || 'catalog estimates, not lab measurements'}
        </Footnote>
      ) : null}

      <BottomSheet
        visible={fullList}
        title={tab === 'ingredients' ? 'Ingredients' : 'Steps'}
        onClose={() => setFullList(false)}
      >
        {lines.map((line) => (
          <Line key={line.key} line={line} />
        ))}
      </BottomSheet>
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  heart: { position: 'absolute', right: 12, top: 12, width: 40, height: 40, borderRadius: 20, backgroundColor: ui.card, alignItems: 'center', justifyContent: 'center' },
  titleBlock: { gap: 2 },
  title: { fontFamily: font.heavy, fontSize: 24, lineHeight: 30, color: ui.ink, letterSpacing: -0.4 },
  macros: { flexDirection: 'row', gap: 8 },
  macro: { flex: 1, borderRadius: 16, paddingVertical: 10, alignItems: 'center' },
  macroValue: { fontFamily: font.bold, fontSize: 15, color: ui.ink },
  macroLabel: { fontFamily: font.medium, fontSize: 11 },
  line: { flexDirection: 'row', gap: 10, alignItems: 'flex-start', paddingVertical: 3 },
  dot: { width: 14, fontFamily: font.bold, fontSize: 14, lineHeight: 21, color: ui.sageInk },
  stepNumber: { width: 22, height: 22, borderRadius: 11, backgroundColor: ui.lavender, textAlign: 'center', overflow: 'hidden', fontFamily: font.bold, fontSize: 12, lineHeight: 22, color: ui.ink },
  lineText: { flex: 1, fontFamily: font.regular, fontSize: 14, lineHeight: 21, color: ui.ink },
  more: { paddingTop: 6 },
  rtl: { writingDirection: 'rtl', textAlign: 'right' },
});
