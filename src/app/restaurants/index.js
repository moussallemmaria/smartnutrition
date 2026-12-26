import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Linking, Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import { getRestaurantAccess, recommendRestaurants } from '../../api/restaurants';
import { ScreenShell } from '../../components/ScreenShell';
import { BottomSheet, CalmRow, Footnote, PhotoHero, Tag, TopTitle, calmPageStyles as page } from '../../components/calmPage';
import { restaurantDishPhotoFor } from '../../components/mealPhotos';
import { PillButton, PillToggle, TextLink, TextLinks } from '../../components/modern';
import { MessageBox } from '../../components/ui';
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
import { font, ui } from '../../theme';

const HERO = require('../../../assets/images/restaurant-dishes/chich-taouk.jpg');
// Rows shown before "Show all", so the page stays about one screen long.
const FIRST_ROWS = 4;
const FIT_TONES = { good: 'sage', light: 'mist', heavy: 'blush' };

const AI_WARNING =
  'Ingredients, allergens, and nutrition are AI-generated estimates and may not reflect the restaurant\'s actual preparation. Confirm allergen information directly with the restaurant.';

export default function RestaurantsScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [locationQuery, setLocationQuery] = useState('');
  const [nameQuery, setNameQuery] = useState('');
  const [selectedId, setSelectedId] = useState(null);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState(null);
  const [tab, setTab] = useState('dishes');
  const [showAll, setShowAll] = useState(false);
  const [dishSheet, setDishSheet] = useState(null);
  const [areaOpen, setAreaOpen] = useState(false);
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

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));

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
      <ScreenShell variant="modern" topTitle={<TopTitle>Restaurants</TopTitle>} onBack={back}>
        <View style={page.center}>
          <ActivityIndicator color={ui.ink} />
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'error') {
    return (
      <ScreenShell variant="modern" topTitle={<TopTitle>Restaurants</TopTitle>} onBack={back}>
        <MessageBox kind={state.message.kind || 'danger'} title={state.message.title} errors={state.message.errors || []} />
        <PillButton title="Try again" onPress={() => runRecommend(locationQuery, nameQuery)} />
      </ScreenShell>
    );
  }

  const { result } = state;
  const empty = result.restaurants.length === 0 && result.dishes.length === 0;
  const selected = result.restaurants.find((item) => item.restaurantId === selectedId) || null;
  const selectedDishes = result.dishes.filter((dish) => dish.restaurantId === selectedId);
  const rows = tab === 'dishes' ? result.dishes : result.restaurants;
  const visible = showAll ? rows : rows.slice(0, FIRST_ROWS);
  const search = () => runRecommend(locationQuery, nameQuery);
  const exclusions = describeSlotExclusions(result);

  return (
    <ScreenShell variant="modern" topTitle={<TopTitle>Restaurants</TopTitle>} onBack={back}>
      <PhotoHero
        source={HERO}
        title="Restaurants near you"
        subtitle={result.mode === 'Advanced' ? 'Dishes ranked for your plan' : 'Dishes that fit your profile'}
        height={110}
      />

      <View style={styles.searchRow}>
        <View style={styles.search}>
          <Ionicons name="search" size={18} color={ui.muted} />
          <TextInput
            value={nameQuery}
            onChangeText={setNameQuery}
            onSubmitEditing={search}
            returnKeyType="search"
            placeholder="Search a restaurant"
            placeholderTextColor={ui.faint}
            style={styles.searchInput}
            autoCapitalize="words"
            autoCorrect={false}
            accessibilityLabel="Restaurant name"
          />
          {busy ? <ActivityIndicator size="small" color={ui.ink} /> : null}
        </View>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={locationQuery ? `Area: ${locationQuery}` : 'Choose an area'}
          onPress={() => setAreaOpen(true)}
          style={({ pressed }) => [styles.areaButton, locationQuery && styles.areaOn, pressed && page.pressed]}
        >
          <Ionicons name="location-outline" size={18} color={locationQuery ? ui.card : ui.ink} />
        </Pressable>
      </View>

      <PillToggle
        options={[
          { value: 'dishes', label: `Dishes · ${result.dishes.length}` },
          { value: 'restaurants', label: `Places · ${result.restaurants.length}` },
        ]}
        value={tab}
        onChange={(next) => {
          setTab(next);
          setShowAll(false);
        }}
      />

      {notice ? <MessageBox kind={notice.kind || 'info'} title={notice.title} /> : null}

      {empty ? (
        <View style={page.card}>
          <Text style={page.cardTitle}>No matches</Text>
          <Text style={page.muted}>{describeEmpty(result)}</Text>
        </View>
      ) : null}

      <View style={page.list}>
        {tab === 'dishes'
          ? visible.map((dish) => {
              const chip = fitChip(dish.analysis);
              const kcal = dish.caloriesRange || (dish.estimatedCalories != null ? `${dish.estimatedCalories} kcal` : null);
              return (
                <CalmRow
                  key={dish.dishId}
                  photo={restaurantDishPhotoFor(dish)}
                  iconName="restaurant-outline"
                  tone="sand"
                  title={dishPrimaryTitle(dish)}
                  subtitle={[dish.restaurantName, kcal, formatPrice(dish.price, dish.currency, dish.priceRaw)].filter(Boolean).join(' · ')}
                  right={chip ? <Tag label={chip.kind === 'good' ? 'Fits' : chip.label} tone={FIT_TONES[chip.kind] ?? 'sage'} /> : null}
                  onPress={() => setDishSheet(dish)}
                />
              );
            })
          : visible.map((restaurant) => (
              <CalmRow
                key={restaurant.restaurantId}
                iconName="storefront-outline"
                tone="sand"
                title={restaurant.name}
                subtitle={[restaurant.location, describeMenuStatus(restaurant)].filter(Boolean).join(' · ')}
                onPress={() => setSelectedId(restaurant.restaurantId)}
              />
            ))}
      </View>

      {rows.length > FIRST_ROWS && !showAll ? (
        <TextLinks>
          <TextLink title={`Show all ${rows.length}`} onPress={() => setShowAll(true)} />
        </TextLinks>
      ) : null}

      {result.upgradePrompt ? <Footnote>{result.upgradePrompt}</Footnote> : null}
      {(result.notes || []).map((note) => (
        <Footnote key={note}>{note}</Footnote>
      ))}
      {exclusions && tab === 'dishes' ? <Footnote>{exclusions}</Footnote> : null}
      <Footnote>Calories and allergens are AI estimates · check allergens with the restaurant</Footnote>
      <Pressable accessibilityRole="link" onPress={() => Linking.openURL(result.osmAttributionUrl || 'https://www.openstreetmap.org/copyright')}>
        <Text style={styles.attribution}>{result.osmAttribution || '© OpenStreetMap contributors'}</Text>
      </Pressable>

      {/* Area search */}
      <BottomSheet visible={areaOpen} title="Search an area" onClose={() => setAreaOpen(false)}>
        <TextInput
          value={locationQuery}
          onChangeText={setLocationQuery}
          placeholder="e.g. Beirut or Hamra"
          placeholderTextColor={ui.faint}
          style={styles.sheetInput}
          autoCapitalize="words"
          autoCorrect={false}
          accessibilityLabel="Area"
        />
        <PillButton
          title="Search"
          onPress={() => {
            setAreaOpen(false);
            search();
          }}
        />
        {locationQuery ? (
          <TextLinks>
            <TextLink
              title="Any area"
              icon={null}
              onPress={() => {
                setLocationQuery('');
                setAreaOpen(false);
                runRecommend('', nameQuery);
              }}
            />
          </TextLinks>
        ) : null}
      </BottomSheet>

      {/* One dish */}
      <BottomSheet visible={Boolean(dishSheet)} title={dishSheet ? dishPrimaryTitle(dishSheet) : ''} onClose={() => setDishSheet(null)}>
        {dishSheet ? <DishDetails dish={dishSheet} /> : null}
      </BottomSheet>

      {/* One restaurant */}
      <BottomSheet visible={Boolean(selected)} title={selected?.name} onClose={() => setSelectedId(null)}>
        {selected ? (
          <>
            <Text style={page.muted}>
              {[selected.location, describeMenuStatus(selected)].filter(Boolean).join(' · ')}
            </Text>
            {selected.reasons.map((reason) => (
              <Text key={reason} style={styles.reason}>{reason}</Text>
            ))}
            {selectedDishes.map((dish) => {
              const chip = fitChip(dish.analysis);
              return (
                <CalmRow
                  key={dish.dishId}
                  photo={restaurantDishPhotoFor(dish)}
                  iconName="restaurant-outline"
                  tone="sand"
                  title={dishPrimaryTitle(dish)}
                  subtitle={[dish.caloriesRange, formatPrice(dish.price, dish.currency, dish.priceRaw)].filter(Boolean).join(' · ')}
                  right={chip ? <Tag label={chip.kind === 'good' ? 'Fits' : chip.label} tone={FIT_TONES[chip.kind] ?? 'sage'} /> : null}
                  onPress={() => {
                    setSelectedId(null);
                    setDishSheet(dish);
                  }}
                />
              );
            })}
            {selectedDishes.length === 0 && selected.sampleDishNames.length ? (
              <Text style={page.muted}>On the menu: {selected.sampleDishNames.join(', ')}</Text>
            ) : null}
            {buildGoogleMapsUrl(selected) ? (
              <PillButton title="Open in Google Maps" onPress={() => Linking.openURL(buildGoogleMapsUrl(selected))} />
            ) : (
              <Footnote>No map link for this restaurant.</Footnote>
            )}
          </>
        ) : null}
      </BottomSheet>
    </ScreenShell>
  );
}

// FR-036. Details of one menu item, shown in a sheet.
function DishDetails({ dish }) {
  const chip = fitChip(dish.analysis);
  const line = analysisLine(dish.analysis);
  return (
    <>
      <Text style={page.muted}>
        {[dish.restaurantName, dish.restaurantLocation].filter(Boolean).join(' · ')}
      </Text>
      {chip || line ? (
        <View style={styles.fitRow}>
          {chip ? <Tag label={chip.label} tone={FIT_TONES[chip.kind] ?? 'sage'} /> : null}
          {line ? <Text style={[page.muted, styles.grow]}>{line}</Text> : null}
        </View>
      ) : null}
      <Text style={styles.reason}>
        {[
          dish.caloriesRange || (dish.estimatedCalories != null ? `${dish.estimatedCalories} kcal` : 'Calories not recorded'),
          formatPrice(dish.price, dish.currency, dish.priceRaw),
          dish.budgetCompatible === true ? 'within your budget' : dish.budgetCompatible === false ? 'over your budget' : null,
        ].filter(Boolean).join(' · ')}
      </Text>
      {dish.description ? (
        <Text style={[page.muted, isArabicText(dish.description) ? styles.rtl : null]}>{dish.description}</Text>
      ) : null}
      {dish.ingredientDisplayNames?.length ? (
        <Text style={[page.muted, dish.ingredientDisplayNames.some(isArabicText) ? styles.rtl : null]}>
          Ingredients: {dish.ingredientDisplayNames.join(', ')}
        </Text>
      ) : null}
      {dish.allergenWarnings.map((warning) => (
        <Text key={warning} style={styles.warning}>{warning}</Text>
      ))}
      {dish.reasons.map((reason) => (
        <Text key={reason} style={styles.reason}>{reason}</Text>
      ))}
      {dish.missingDataNotes.map((note) => (
        <Footnote key={note}>{note}</Footnote>
      ))}
    </>
  );
}

const styles = StyleSheet.create({
  searchRow: { flexDirection: 'row', gap: 10 },
  search: { flex: 1, flexDirection: 'row', alignItems: 'center', gap: 10, backgroundColor: ui.card, borderRadius: 999, borderWidth: 1, borderColor: ui.line, paddingHorizontal: 16, minHeight: 46 },
  searchInput: { flex: 1, fontFamily: font.regular, fontSize: 14, color: ui.ink, paddingVertical: 10 },
  areaButton: { width: 46, height: 46, borderRadius: 23, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card, alignItems: 'center', justifyContent: 'center' },
  areaOn: { backgroundColor: ui.ink, borderColor: ui.ink },
  sheetInput: { backgroundColor: ui.card, borderRadius: 16, borderWidth: 1, borderColor: ui.line, paddingHorizontal: 14, paddingVertical: 12, fontFamily: font.regular, fontSize: 15, color: ui.ink },
  attribution: { fontFamily: font.regular, fontSize: 11, color: ui.muted, textAlign: 'center', textDecorationLine: 'underline' },
  fitRow: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  grow: { flex: 1 },
  reason: { fontFamily: font.medium, fontSize: 13, lineHeight: 19, color: ui.ink },
  warning: { fontFamily: font.medium, fontSize: 13, lineHeight: 19, color: ui.blushInk },
  rtl: { writingDirection: 'rtl', textAlign: 'right' },
});
