import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Linking, Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import { getRestaurantAccess, recommendRestaurants } from '../../api/restaurants';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  analysisLine,
  buildGoogleMapsUrl,
  describeEmpty,
  describeMenuStatus,
  describeSlotExclusions,
  dishPrimaryTitle,
  fitChip,
  formatPrice,
  isArabicText,
} from '../../lib/restaurantUi';
import { clearSession, loadSession } from '../../session';
import { calmColors as colors, calmRadius as radius } from '../../theme';
import { calmSheet } from '../../components/calm';
import { InfoNote } from '../../components/modern';

const AI_WARNING =
  'Ingredients, allergens, and nutrition are AI-generated estimates and may not reflect the restaurant\'s actual preparation. Confirm allergen information directly with the restaurant.';

export default function RestaurantsScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [locationQuery, setLocationQuery] = useState('');
  const [nameQuery, setNameQuery] = useState('');
  const [selectedId, setSelectedId] = useState(null);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState(null);
  const hasReadyRef = useRef(false);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const runRecommend = useCallback(
    async (area, name) => {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }

      setBusy(true);
      setNotice(null);
      try {
        const accessResult = await getRestaurantAccess(session.accessToken);
        if (accessResult.unauthorized) {
          await expired();
          return;
        }
        if (!accessResult.ok) {
          setState({ status: 'error', message: accessResult });
          return;
        }

        const recommendResult = await recommendRestaurants(session.accessToken, {
          locationQuery: area,
          nameQuery: name,
        });
        if (recommendResult.unauthorized) {
          await expired();
          return;
        }
        if (!recommendResult.ok) {
          setState({ status: 'error', message: recommendResult });
          return;
        }

        hasReadyRef.current = true;
        setState({
          status: 'ready',
          access: recommendResult.result.access ?? accessResult.access,
          result: recommendResult.result,
        });
      } catch (error) {
        setState({
          status: 'error',
          message: {
            kind: 'danger',
            title: error?.message || 'Restaurant recommendations could not be loaded.',
            errors: [],
          },
        });
      } finally {
        setBusy(false);
      }
    },
    [expired],
  );

  useFocusEffect(
    useCallback(() => {
      // Soft refresh: keep the last catalog paint while a focus reload runs.
      if (!hasReadyRef.current) {
        setState({ status: 'loading' });
      }
      runRecommend('', '');
    }, [runRecommend]),
  );

  if (state.status === 'loading' || (busy && state.status !== 'ready')) {
    return (
      <ScreenShell variant="modern">
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
          <Text style={styles.muted}>Finding restaurant recommendations…</Text>
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'error') {
    return (
      <ScreenShell variant="modern">
        <Text style={styles.title}>Restaurants</Text>
        <MessageBox kind={state.message.kind || 'danger'} title={state.message.title} />
        {(state.message.errors || []).map((item) => (
          <Text key={item} style={styles.muted}>
            {item}
          </Text>
        ))}
        <PrimaryButton title="Try again" onPress={() => runRecommend(locationQuery, nameQuery)} />
        <GhostButton title="Back to home" onPress={() => router.replace('/home')} />
      </ScreenShell>
    );
  }

  const { access, result } = state;
  const empty = result.restaurants.length === 0 && result.dishes.length === 0;
  const selected = result.restaurants.find((item) => item.restaurantId === selectedId) || null;
  const selectedDishes = result.dishes.filter((dish) => dish.restaurantId === selectedId);

  return (
    <ScreenShell variant="modern">
      <Text style={styles.title}>Restaurants</Text>
      <Text style={styles.lede}>
        {access.isAdvanced ? 'Advanced recommendations' : 'Limited recommendations'} for your profile, allergens,
        and food preferences.
      </Text>

      <InfoNote title="AI estimates · confirm allergens with the restaurant" details={[AI_WARNING]} />

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Search</Text>
        <Text style={styles.muted}>Filter by restaurant name and/or area text from the catalog.</Text>
        <TextInput
          value={nameQuery}
          onChangeText={setNameQuery}
          placeholder="Restaurant name"
          placeholderTextColor={colors.muted}
          style={styles.input}
          autoCapitalize="words"
          autoCorrect={false}
        />
        <TextInput
          value={locationQuery}
          onChangeText={setLocationQuery}
          placeholder="Area, e.g. Beirut or Hamra"
          placeholderTextColor={colors.muted}
          style={styles.input}
          autoCapitalize="words"
          autoCorrect={false}
        />
        <PrimaryButton
          title={busy ? 'Searching…' : 'Update recommendations'}
          onPress={() => runRecommend(locationQuery, nameQuery)}
        />
      </View>

      {access.limitNote ? <MessageBox kind="success" title={access.limitNote} /> : null}
      {result.upgradePrompt ? <MessageBox kind="warning" title={result.upgradePrompt} /> : null}
      {notice ? <MessageBox kind={notice.kind || 'info'} title={notice.title} /> : null}

      {result.notes?.map((note) => (
        <Text key={note} style={styles.note}>
          {note}
        </Text>
      ))}

      {empty ? (
        <View style={styles.card}>
          <Text style={styles.cardTitle}>No matches</Text>
          <Text style={styles.muted}>{describeEmpty(result)}</Text>
        </View>
      ) : null}

      {result.dishes.length > 0 ? (
        <View style={styles.card}>
          <Text style={styles.cardTitle}>
            {result.mode === 'Advanced' ? 'Ranked dishes' : 'Compatible dishes'}
          </Text>
          {describeSlotExclusions(result) ? (
            <Text style={styles.muted}>{describeSlotExclusions(result)}</Text>
          ) : null}
          {result.dishes.map((dish) => (
            <View key={dish.dishId} style={styles.item}>
              <FitAnalysis analysis={dish.analysis} />
              <Text
                style={[styles.itemTitle, isArabicText(dishPrimaryTitle(dish)) ? styles.rtl : null]}
              >
                {dishPrimaryTitle(dish)}
              </Text>
              <Text style={styles.muted}>
                {dish.restaurantName}
                {dish.restaurantLocation ? ` · ${dish.restaurantLocation}` : ''}
              </Text>
              <Text style={styles.muted}>
                {dish.caloriesRange ||
                  (dish.estimatedCalories != null ? `${dish.estimatedCalories} kcal` : 'Calories not recorded')}
                {' · '}
                {formatPrice(dish.price, dish.currency, dish.priceRaw)}
                {dish.budgetCompatible === true ? ' · Within daily budget' : ''}
                {dish.budgetCompatible === false ? ' · Over daily budget' : ''}
              </Text>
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
            </View>
          ))}
        </View>
      ) : null}

      {result.restaurants.length > 0 ? (
        <View style={styles.card}>
          <Text style={styles.cardTitle}>Restaurants</Text>
          {result.restaurants.map((restaurant) => {
            const mapsUrl = buildGoogleMapsUrl(restaurant);
            return (
              <View key={restaurant.restaurantId} style={styles.item}>
                <Pressable onPress={() => setSelectedId(restaurant.restaurantId)}>
                  <Text style={styles.itemTitle}>{restaurant.name}</Text>
                </Pressable>
                {restaurant.location ? <Text style={styles.muted}>{restaurant.location}</Text> : null}
                <Text style={styles.muted}>{describeMenuStatus(restaurant)}</Text>
                {restaurant.sampleDishNames.length > 0 ? (
                  <Text style={styles.muted}>Examples: {restaurant.sampleDishNames.join(', ')}</Text>
                ) : null}
                {restaurant.reasons.map((reason) => (
                  <Text key={reason} style={styles.reason}>
                    {reason}
                  </Text>
                ))}
                {(restaurant.missingDataNotes || []).map((note) => (
                  <Text key={note} style={styles.missing}>
                    {note}
                  </Text>
                ))}
                {mapsUrl ? (
                  <PrimaryButton title="Open in Google Maps" onPress={() => Linking.openURL(mapsUrl)} />
                ) : (
                  <Text style={styles.missing}>No map link is available for this restaurant.</Text>
                )}
              </View>
            );
          })}
        </View>
      ) : null}

      {selected ? (
        <View style={styles.card}>
          <Text style={styles.cardTitle}>Restaurant details</Text>
          <Text style={styles.itemTitle}>{selected.name}</Text>
          {selected.location ? <Text style={styles.muted}>{selected.location}</Text> : null}
          <Text style={styles.muted}>{describeMenuStatus(selected)}</Text>
          {!selected.hasMenu ? (
            <Text style={styles.missing}>
              Menu unavailable. Import a Travel Eat dataset before dish-level filtering is possible.
            </Text>
          ) : null}
          {selectedDishes.length === 0 && selected.hasMenu && result.mode === 'Limited' ? (
            <Text style={styles.muted}>
              Premium Advanced unlocks ranked dish details for imported menus. Sample names:{' '}
              {selected.sampleDishNames.join(', ') || 'none listed'}.
            </Text>
          ) : null}
          {selectedDishes.map((dish) => (
            <View key={dish.dishId} style={styles.item}>
              <Text
                style={[styles.itemTitle, isArabicText(dishPrimaryTitle(dish)) ? styles.rtl : null]}
              >
                {dishPrimaryTitle(dish)}
              </Text>
              {dish.description ? (
                <Text style={[styles.muted, isArabicText(dish.description) ? styles.rtl : null]}>
                  {dish.description}
                </Text>
              ) : null}
              <Text style={styles.muted}>{formatPrice(dish.price, dish.currency, dish.priceRaw)}</Text>
              {dish.ingredientDisplayNames.length > 0 ? (
                <Text
                  style={[
                    styles.muted,
                    dish.ingredientDisplayNames.some(isArabicText) ? styles.rtl : null,
                  ]}
                >
                  Ingredients: {dish.ingredientDisplayNames.join(', ')}
                </Text>
              ) : (
                <Text style={styles.missing}>Ingredient list unknown or incomplete.</Text>
              )}
              {dish.allergenWarnings.map((warning) => (
                <Text key={warning} style={styles.missing}>
                  {warning}
                </Text>
              ))}
              <Text style={styles.muted}>
                {dish.caloriesRange || 'Nutrition estimate unavailable'}
                {dish.servingSizeRange ? ` · serving ${dish.servingSizeRange}` : ''}
              </Text>
              {dish.dietaryType ? <Text style={styles.muted}>Dietary: {dish.dietaryType}</Text> : null}
              <FitAnalysis analysis={dish.analysis} />
            </View>
          ))}
        </View>
      ) : null}

      <Pressable onPress={() => Linking.openURL(result.osmAttributionUrl || 'https://www.openstreetmap.org/copyright')}>
        <Text style={styles.attribution}>{result.osmAttribution || '© OpenStreetMap contributors'}</Text>
      </Pressable>
      <Text style={styles.muted}>OpenStreetMap provides restaurant locations. Menus come from imported Travel Eat data when available.</Text>

      <GhostButton title="Back to home" onPress={() => router.replace('/home')} />
    </ScreenShell>
  );
}

// FR-036. Fit chip and comparison line for one menu item.
function FitAnalysis({ analysis }) {
  const chip = fitChip(analysis);
  const line = analysisLine(analysis);
  if (!chip && !line) return null;
  return (
    <View style={styles.analysis}>
      {chip ? (
        <Text style={[styles.fitChip, styles[`fit_${chip.kind}`]]} accessibilityLabel={`Nutrition fit: ${chip.label}`}>
          {chip.label}
        </Text>
      ) : null}
      {line ? <Text style={styles.analysisLine}>{line}</Text> : null}
    </View>
  );
}

const styles = calmSheet({
  analysis: {
    alignItems: 'flex-start',
    gap: 4,
  },
  fitChip: {
    borderRadius: radius.pill,
    color: colors.text,
    fontSize: 12,
    fontWeight: '700',
    overflow: 'hidden',
    paddingHorizontal: 10,
    paddingVertical: 4,
  },
  fit_good: {
    backgroundColor: colors.green,
  },
  fit_light: {
    backgroundColor: colors.blue,
  },
  fit_heavy: {
    backgroundColor: colors.peach,
  },
  analysisLine: {
    color: colors.muted,
    fontSize: 12,
    lineHeight: 17,
  },
  center: { flex: 1, justifyContent: 'center', alignItems: 'center', gap: 12, padding: 24 },
  title: { fontSize: 28, fontWeight: '700', color: colors.text, marginBottom: 8 },
  lede: { color: colors.muted, marginBottom: 16, lineHeight: 20 },
  card: {
    backgroundColor: colors.card,
    borderRadius: radius.lg,
    padding: 16,
    marginBottom: 16,
    gap: 8,
  },
  cardTitle: { fontSize: 18, fontWeight: '700', color: colors.text },
  muted: { color: colors.muted, lineHeight: 20 },
  note: { color: colors.muted, marginBottom: 8, lineHeight: 18 },
  input: {
    borderWidth: 1,
    borderColor: colors.border,
    borderRadius: radius.md,
    paddingHorizontal: 12,
    paddingVertical: 10,
    color: colors.text,
    backgroundColor: colors.background,
    marginBottom: 8,
  },
  item: { paddingVertical: 10, borderTopWidth: StyleSheet.hairlineWidth, borderTopColor: colors.border, gap: 4 },
  itemTitle: { fontSize: 16, fontWeight: '600', color: colors.text },
  reason: { color: colors.text, lineHeight: 18 },
  missing: { color: colors.muted, fontStyle: 'italic', lineHeight: 18 },
  attribution: {
    color: colors.text,
    textDecorationLine: 'underline',
    marginBottom: 4,
    marginTop: 8,
  },
  rtl: { writingDirection: 'rtl', textAlign: 'right' },
});
