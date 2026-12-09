import { router, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { getRecipe } from '../../api/homeCooking';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox } from '../../components/ui';
import {
  describeRecipeState,
  formatIngredientLine,
  isArabicText,
  nutritionBasisLabel,
} from '../../lib/homeCookingUi';
import { formatNumber } from '../../lib/nutritionAssessmentUi';
import { clearSession, loadSession } from '../../session';
import { calmColors as colors, calmRadius as radius } from '../../theme';
import { calmSheet } from '../../components/calm';

export default function RecipeScreen() {
  const { mealId, from } = useLocalSearchParams();
  const id = Array.isArray(mealId) ? mealId[0] : mealId;
  const [state, setState] = useState({ status: 'loading' });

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
      setState({ status: 'ready', recipe: result.recipe });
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
      <ScreenShell variant="modern" title="Recipe" onBack={back}>
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
          <Text style={styles.muted}>Loading recipe…</Text>
        </View>
      </ScreenShell>
    );
  }

  if (view === 'error') {
    return (
      <ScreenShell variant="modern" title="Recipe" onBack={back}>
        <MessageBox {...(state.message || { title: 'Something went wrong.' })} />
        <GhostButton title="Try again" onPress={() => load({ force: true })} />
        <GhostButton title="Back to plan" onPress={() => router.replace('/plan')} />
      </ScreenShell>
    );
  }

  if (view === 'unavailable' || view === 'empty') {
    return (
      <ScreenShell variant="modern" title="Recipe" onBack={back}>
        <MessageBox
          kind="warning"
          title={
            state.message?.title
            || 'A complete home-cooking recipe is not available for this meal. Usable preparation instructions may be missing.'
          }
        />
        <GhostButton title="Back to meal plan" onPress={() => router.replace('/plan')} />
      </ScreenShell>
    );
  }

  const recipe = state.recipe;
  const arabicTitle = isArabicText(recipe.title);

  return (
    <ScreenShell variant="modern" title="Cook at Home" onBack={back}>
      <View style={styles.hero}>
        <Text style={styles.eyebrow}>{recipe.mealType || 'Home cooking'}</Text>
        <Text style={[styles.title, arabicTitle && styles.rtl]} accessibilityRole="header">
          {recipe.title}
        </Text>
        {recipe.description ? <Text style={styles.muted}>{recipe.description}</Text> : null}
        <Text style={styles.meta}>
          {[recipe.servingSize, recipe.servings === 1 ? '1 serving' : `${recipe.servings} servings`, ...(recipe.cuisines || [])]
            .filter(Boolean)
            .join(' · ')}
        </Text>
        {recipe.preparationTimeMinutes == null && recipe.cookingTimeMinutes == null ? null : (
          <Text style={styles.meta}>
            {[
              recipe.preparationTimeMinutes != null ? `Prep ${recipe.preparationTimeMinutes} min` : null,
              recipe.cookingTimeMinutes != null ? `Cook ${recipe.cookingTimeMinutes} min` : null,
            ]
              .filter(Boolean)
              .join(' · ')}
          </Text>
        )}
      </View>

      <View style={styles.section}>
        <Text style={styles.sectionTitle}>Nutrition</Text>
        <Text style={styles.basis}>Values for: {nutritionBasisLabel(recipe.nutritionBasis)}</Text>
        <Text style={styles.nutrition}>
          {formatNumber(recipe.nutrition.calories, 0)} kcal · P {formatNumber(recipe.nutrition.proteinG, 1)} g · C{' '}
          {formatNumber(recipe.nutrition.carbsG, 1)} g · F {formatNumber(recipe.nutrition.fatG, 1)} g
        </Text>
        {recipe.nutrition.isEstimate ? (
          <Text style={styles.footnote}>
            {recipe.nutritionSourceNote || 'Catalog estimates for one serving. Not laboratory measurements.'}
          </Text>
        ) : null}
      </View>

      <View style={styles.section}>
        <Text style={styles.sectionTitle}>Ingredients</Text>
        {recipe.ingredients.map((item) => (
          <Text key={`${item.foodId}-${item.name}`} style={styles.listItem}>
            {formatIngredientLine(item)}
          </Text>
        ))}
      </View>

      <View style={styles.section}>
        <Text style={styles.sectionTitle}>Preparation</Text>
        {recipe.steps.map((step) => (
          <View key={step.stepNumber} style={styles.stepRow}>
            <Text style={styles.stepNumber}>{step.stepNumber}</Text>
            <Text style={[styles.listItem, styles.stepText]}>{step.instruction}</Text>
          </View>
        ))}
      </View>

      <GhostButton title="Back to meal plan" onPress={() => router.replace('/plan')} />
    </ScreenShell>
  );
}

const styles = calmSheet({
  center: { alignItems: 'center', gap: 12, paddingVertical: 40 },
  muted: { color: colors.muted, fontSize: 14, lineHeight: 21 },
  hero: {
    backgroundColor: colors.green,
    borderRadius: radius.card,
    padding: 18,
    gap: 8,
    marginBottom: 14,
  },
  eyebrow: {
    fontSize: 12,
    fontWeight: '700',
    color: colors.muted,
    textTransform: 'uppercase',
    letterSpacing: 0.6,
  },
  title: { fontSize: 24, fontWeight: '800', color: colors.text, letterSpacing: -0.3 },
  meta: { color: colors.text, fontSize: 14 },
  section: {
    backgroundColor: colors.white,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 16,
    gap: 8,
    marginBottom: 12,
  },
  sectionTitle: { fontSize: 17, fontWeight: '700', color: colors.text },
  basis: { fontSize: 13, fontWeight: '600', color: colors.muted },
  nutrition: { fontSize: 15, fontWeight: '600', color: colors.text },
  footnote: { fontSize: 12, color: colors.muted, lineHeight: 18 },
  listItem: { fontSize: 14, color: colors.text, lineHeight: 21 },
  stepRow: { flexDirection: 'row', gap: 10, alignItems: 'flex-start' },
  stepNumber: {
    width: 24,
    height: 24,
    borderRadius: 12,
    backgroundColor: colors.lavender,
    textAlign: 'center',
    overflow: 'hidden',
    fontSize: 13,
    fontWeight: '700',
    color: colors.text,
    lineHeight: 24,
  },
  stepText: { flex: 1 },
  rtl: { writingDirection: 'rtl', textAlign: 'right' },
});
