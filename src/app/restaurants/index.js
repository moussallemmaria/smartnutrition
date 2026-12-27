import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import Svg, { Circle, Defs, Ellipse, LinearGradient, Path, Rect, Stop } from 'react-native-svg';
import { ActivityIndicator, Image, Linking, Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import { getRestaurantAccess, recommendRestaurants } from '../../api/restaurants';
import { ScreenShell } from '../../components/ScreenShell';
import { BottomSheet, CalmRow, Footnote, Tag, TopTitle, calmPageStyles as page } from '../../components/calmPage';
import { restaurantDishPhotoFor } from '../../components/mealPhotos';
import { PillButton, TONES, TextLink, TextLinks } from '../../components/modern';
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
  const [aboutOpen, setAboutOpen] = useState(false);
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
  // The page's explanations, each shown once (the server notes can repeat the same sentence).
  const aboutLines = [...new Set([...(result.notes || []), exclusions && tab === 'dishes' ? exclusions : null, AI_WARNING].filter(Boolean))];

  return (
    <ScreenShell variant="modern" topTitle={<TopTitle>Restaurants</TopTitle>} onBack={back}>
      <DiscoverHero mode={result.mode === 'Advanced' ? 'Dishes ranked for your plan' : 'Dishes that fit your profile'} />

      <View style={styles.searchCard}>
        <View style={styles.search}>
          <Ionicons name="search" size={17} color={TONES.sage.ink} />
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
          {busy ? <ActivityIndicator size="small" color={ui.sageInk} /> : null}
        </View>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={locationQuery ? `Area: ${locationQuery}` : 'Choose an area'}
          onPress={() => setAreaOpen(true)}
          style={({ pressed }) => [styles.areaButton, locationQuery && styles.areaOn, pressed && page.pressed]}
        >
          <Ionicons name={locationQuery ? 'location' : 'location-outline'} size={18} color={TONES.sage.ink} />
        </Pressable>
      </View>
      {locationQuery ? (
        <View style={styles.areaChip}>
          <Ionicons name="location" size={12} color={TONES.sage.ink} />
          <Text style={styles.areaChipText} numberOfLines={1}>
            {locationQuery}
          </Text>
        </View>
      ) : null}

      <View style={styles.tabs} accessibilityRole="tablist">
        {[
          { value: 'dishes', label: 'Dishes', icon: 'restaurant-outline', count: result.dishes.length },
          { value: 'restaurants', label: 'Places', icon: 'storefront-outline', count: result.restaurants.length },
        ].map((option) => {
          const on = tab === option.value;
          return (
            <Pressable
              key={option.value}
              accessibilityRole="tab"
              accessibilityState={{ selected: on }}
              accessibilityLabel={`${option.label} · ${option.count}`}
              onPress={() => {
                setTab(option.value);
                setShowAll(false);
              }}
              style={[styles.tab, on ? styles.tabOn : null]}
            >
              <Ionicons name={option.icon} size={15} color={on ? TONES.sage.ink : ui.inkSoft} />
              <Text style={[styles.tabText, on ? styles.tabTextOn : null]}>{option.label}</Text>
              <Text style={[styles.tabCount, on ? styles.tabCountOn : null]}>{option.count}</Text>
            </Pressable>
          );
        })}
      </View>

      {notice ? <MessageBox kind={notice.kind || 'info'} title={notice.title} /> : null}

      {empty ? (
        <View style={styles.emptyCard}>
          <View style={styles.emptyIcon}>
            <Ionicons name="restaurant" size={26} color={TONES.sand.ink} />
          </View>
          <Text style={styles.emptyTitle}>No matches</Text>
          <Text style={styles.emptyBody}>{describeEmpty(result)}</Text>
        </View>
      ) : null}

      <View style={styles.list}>
        {tab === 'dishes'
          ? visible.map((dish) => {
              const chip = fitChip(dish.analysis);
              const kcal = dish.caloriesRange || (dish.estimatedCalories != null ? `${dish.estimatedCalories} kcal` : null);
              const price = formatPrice(dish.price, dish.currency, dish.priceRaw);
              const photo = restaurantDishPhotoFor(dish);
              return (
                <Pressable
                  key={dish.dishId}
                  accessibilityRole="button"
                  accessibilityLabel={[dishPrimaryTitle(dish), dish.restaurantName, kcal, price, chip?.label].filter(Boolean).join(', ')}
                  onPress={() => setDishSheet(dish)}
                  style={({ pressed }) => [styles.card, pressed && page.pressed]}
                >
                  {photo ? (
                    <Image source={photo} style={styles.thumb} accessibilityIgnoresInvertColors />
                  ) : (
                    <View style={[styles.thumb, styles.thumbIcon]}>
                      <Ionicons name="restaurant-outline" size={24} color={TONES.sand.ink} />
                    </View>
                  )}
                  <View style={styles.cardBody}>
                    <View style={styles.titleRow}>
                      <Text style={styles.cardTitle} numberOfLines={2}>
                        {dishPrimaryTitle(dish)}
                      </Text>
                      {chip ? <Tag label={chip.kind === 'good' ? 'Fits' : chip.label} tone={FIT_TONES[chip.kind] ?? 'sage'} /> : null}
                    </View>
                    {dish.restaurantName ? (
                      <View style={styles.metaRow}>
                        <Ionicons name="storefront-outline" size={12} color={ui.muted} />
                        <Text style={styles.metaText} numberOfLines={1}>
                          {dish.restaurantName}
                        </Text>
                      </View>
                    ) : null}
                    <View style={styles.pills}>
                      {kcal ? (
                        <View style={[styles.pill, { backgroundColor: ui.sand }]}>
                          <Ionicons name="flame-outline" size={11} color={TONES.sand.ink} />
                          <Text style={[styles.pillText, { color: TONES.sand.ink }]}>{kcal}</Text>
                        </View>
                      ) : null}
                      {price ? (
                        <View style={[styles.pill, { backgroundColor: ui.lavender }]}>
                          <Text style={[styles.pillText, { color: TONES.lavender.ink }]}>{price}</Text>
                        </View>
                      ) : null}
                    </View>
                  </View>
                </Pressable>
              );
            })
          : visible.map((restaurant) => {
              const status = describeMenuStatus(restaurant);
              return (
                <Pressable
                  key={restaurant.restaurantId}
                  accessibilityRole="button"
                  accessibilityLabel={[restaurant.name, restaurant.location, status].filter(Boolean).join(', ')}
                  onPress={() => setSelectedId(restaurant.restaurantId)}
                  style={({ pressed }) => [styles.card, styles.placeCard, pressed && page.pressed]}
                >
                  <View style={styles.placeIcon}>
                    <Ionicons name="storefront" size={20} color={TONES.sand.ink} />
                  </View>
                  <View style={styles.cardBody}>
                    <Text style={styles.cardTitle} numberOfLines={1}>
                      {restaurant.name}
                    </Text>
                    {restaurant.location ? (
                      <View style={styles.metaRow}>
                        <Ionicons name="location-outline" size={12} color={ui.muted} />
                        <Text style={styles.metaText} numberOfLines={1}>
                          {restaurant.location}
                        </Text>
                      </View>
                    ) : null}
                    {status ? (
                      <View style={styles.pills}>
                        <View style={[styles.pill, { backgroundColor: ui.sage }]}>
                          <Ionicons name="book-outline" size={11} color={TONES.sage.ink} />
                          <Text style={[styles.pillText, { color: TONES.sage.ink }]}>{status}</Text>
                        </View>
                      </View>
                    ) : null}
                  </View>
                  <Ionicons name="chevron-forward" size={16} color={ui.muted} />
                </Pressable>
              );
            })}
      </View>

      {rows.length > FIRST_ROWS && !showAll ? (
        <TextLinks>
          <TextLink title={`Show all ${rows.length}`} onPress={() => setShowAll(true)} />
        </TextLinks>
      ) : null}

      {result.upgradePrompt ? (
        <View style={styles.premium}>
          <Ionicons name="sparkles" size={12} color={TONES.lavender.ink} style={{ marginTop: 1 }} />
          <Text style={styles.premiumText}>{result.upgradePrompt}</Text>
        </View>
      ) : null}

      <View style={styles.about}>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="About these recommendations"
          accessibilityState={{ expanded: aboutOpen }}
          onPress={() => setAboutOpen((open) => !open)}
          hitSlop={6}
          style={({ pressed }) => [styles.aboutHead, pressed && page.pressed]}
        >
          <Ionicons name="information-circle-outline" size={15} color={TONES.mist.ink} />
          <Text style={styles.aboutTitle}>About these recommendations</Text>
          <Ionicons name={aboutOpen ? 'chevron-up' : 'chevron-down'} size={15} color={ui.muted} />
        </Pressable>
        {!aboutOpen ? (
          <Text style={styles.aboutSummary}>Calories and allergens are AI estimates · check allergens with the restaurant</Text>
        ) : (
          <View style={styles.aboutBody}>
            {aboutLines.map((line) => (
              <View key={line} style={styles.aboutLine}>
                <View style={styles.aboutDot} />
                <Text style={styles.aboutText}>{line}</Text>
              </View>
            ))}
          </View>
        )}
      </View>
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

// Illustrated header: a sage-to-cream gradient with soft shapes and a few small food icons (no photograph).
const HERO_ICONS = [
  { name: 'leaf', size: 16, color: '#5E7F52', top: 14, right: 104, rotate: '-18deg', bg: 'rgba(255,255,255,0.75)' },
  { name: 'nutrition', size: 18, color: '#8A6A3F', top: 54, right: 20, rotate: '10deg', bg: '#F6EAD7' },
  { name: 'fish', size: 16, color: '#6B5C8E', top: 12, right: 30, rotate: '12deg', bg: '#ECE6F6' },
  { name: 'cafe', size: 14, color: '#5E7F52', top: 98, right: 78, rotate: '-8deg', bg: 'rgba(255,255,255,0.8)' },
  { name: 'egg', size: 14, color: '#A0606A', top: 94, right: 16, rotate: '16deg', bg: '#F8E4E6' },
];

function DiscoverHero({ mode }) {
  return (
    <View style={styles.hero}>
      <Svg style={StyleSheet.absoluteFill} viewBox="0 0 360 140" preserveAspectRatio="xMidYMid slice">
        <Defs>
          <LinearGradient id="heroBg" x1="0" y1="0" x2="1" y2="1">
            <Stop offset="0" stopColor="#DCEBD3" />
            <Stop offset="0.6" stopColor="#EEF3E2" />
            <Stop offset="1" stopColor="#FBF6EC" />
          </LinearGradient>
          <LinearGradient id="heroBlob" x1="0" y1="0" x2="1" y2="1">
            <Stop offset="0" stopColor="#E9E2F5" stopOpacity="0.95" />
            <Stop offset="1" stopColor="#F6EAD7" stopOpacity="0.9" />
          </LinearGradient>
        </Defs>
        <Rect x="0" y="0" width="360" height="140" fill="url(#heroBg)" />
        <Path d="M232 -10 C 300 -6 372 20 370 80 C 368 130 318 156 262 146 C 214 138 196 100 206 62 C 214 30 200 -12 232 -10 Z" fill="url(#heroBlob)" />
        <Circle cx="300" cy="76" r="38" fill="#FFFFFF" fillOpacity="0.55" />
        <Ellipse cx="300" cy="80" rx="26" ry="9" fill="#CFE2C4" fillOpacity="0.9" />
        <Path d="M276 78 Q 300 104 324 78 Z" fill="#FFFFFF" />
        <Circle cx="290" cy="74" r="5" fill="#A8C69A" />
        <Circle cx="303" cy="71" r="4" fill="#F2B8B5" />
        <Circle cx="312" cy="76" r="4.5" fill="#E8C98F" />
        <Circle cx="24" cy="130" r="34" fill="#FFFFFF" fillOpacity="0.35" />
        <Circle cx="190" cy="10" r="3" fill="#B9A9D9" fillOpacity="0.7" />
        <Circle cx="206" cy="124" r="2.5" fill="#A8C69A" />
      </Svg>
      {HERO_ICONS.map((icon) => (
        <View
          key={icon.name}
          style={[styles.heroBadge, { top: icon.top, right: icon.right, backgroundColor: icon.bg, transform: [{ rotate: icon.rotate }] }]}
          accessibilityElementsHidden
          importantForAccessibility="no-hide-descendants"
        >
          <Ionicons name={icon.name} size={icon.size} color={icon.color} />
        </View>
      ))}
      <View style={styles.heroText} accessible accessibilityRole="header">
        <Text style={styles.heroTitle}>Discover your next favorite meal</Text>
        <Text style={styles.heroSubtitle}>Find dishes and restaurants that fit your lifestyle</Text>
        <View style={styles.heroChip}>
          <Ionicons name="sparkles" size={11} color={TONES.sage.ink} />
          <Text style={styles.heroChipText}>{mode}</Text>
        </View>
      </View>
    </View>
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
  hero: { minHeight: 140, paddingVertical: 12, borderRadius: 24, overflow: 'hidden', justifyContent: 'center', borderWidth: 1, borderColor: 'rgba(94,127,82,0.12)' },
  heroBadge: { position: 'absolute', width: 32, height: 32, borderRadius: 11, alignItems: 'center', justifyContent: 'center', shadowColor: '#000', shadowOpacity: 0.06, shadowRadius: 4, shadowOffset: { width: 0, height: 2 }, elevation: 1 },
  heroText: { width: '62%', paddingLeft: 18, gap: 5 },
  heroTitle: { fontFamily: font.bold, fontSize: 20, lineHeight: 25, color: ui.ink, letterSpacing: -0.4 },
  heroSubtitle: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.inkSoft },
  heroChip: { flexDirection: 'row', alignItems: 'center', alignSelf: 'flex-start', gap: 4, marginTop: 2, paddingHorizontal: 9, paddingVertical: 3, borderRadius: 999, backgroundColor: 'rgba(255,255,255,0.8)' },
  heroChipText: { fontFamily: font.semibold, fontSize: 10, color: TONES.sage.ink },
  searchCard: { flexDirection: 'row', alignItems: 'center', gap: 8, padding: 6, borderRadius: 999, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line, shadowColor: '#000', shadowOpacity: 0.05, shadowRadius: 8, shadowOffset: { width: 0, height: 2 }, elevation: 2 },
  search: { flex: 1, flexDirection: 'row', alignItems: 'center', gap: 8, paddingLeft: 12 },
  searchInput: { flex: 1, fontFamily: font.regular, fontSize: 14, color: ui.ink, paddingVertical: 8 },
  areaButton: { width: 40, height: 40, borderRadius: 20, backgroundColor: ui.sage, alignItems: 'center', justifyContent: 'center' },
  areaOn: { borderWidth: 1, borderColor: TONES.sage.ink },
  areaChip: { flexDirection: 'row', alignItems: 'center', alignSelf: 'flex-start', gap: 4, maxWidth: '80%', marginTop: -4, paddingHorizontal: 10, paddingVertical: 4, borderRadius: 999, backgroundColor: ui.sage },
  areaChipText: { flexShrink: 1, fontFamily: font.semibold, fontSize: 12, color: TONES.sage.ink },
  tabs: { flexDirection: 'row', gap: 8 },
  tab: { flex: 1, flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 6, minHeight: 42, borderRadius: 999, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  tabOn: { backgroundColor: ui.sage, borderColor: TONES.sage.ink },
  tabText: { fontFamily: font.medium, fontSize: 14, color: ui.inkSoft },
  tabTextOn: { fontFamily: font.semibold, color: TONES.sage.ink },
  tabCount: { minWidth: 22, textAlign: 'center', fontFamily: font.semibold, fontSize: 11, color: ui.muted, backgroundColor: ui.page, borderRadius: 999, paddingHorizontal: 6, paddingVertical: 1, overflow: 'hidden' },
  tabCountOn: { color: TONES.sage.ink, backgroundColor: 'rgba(255,255,255,0.7)' },
  emptyCard: { alignItems: 'center', gap: 6, paddingVertical: 22, paddingHorizontal: 22, borderRadius: 22, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  emptyIcon: { width: 54, height: 54, borderRadius: 27, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.sand, marginBottom: 4 },
  emptyTitle: { fontFamily: font.bold, fontSize: 16, color: ui.ink },
  emptyBody: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted, textAlign: 'center' },
  list: { gap: 10 },
  card: { flexDirection: 'row', gap: 12, padding: 10, borderRadius: 20, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  placeCard: { alignItems: 'center', paddingVertical: 12 },
  thumb: { width: 76, height: 76, borderRadius: 16 },
  thumbIcon: { alignItems: 'center', justifyContent: 'center', backgroundColor: ui.sand },
  placeIcon: { width: 46, height: 46, borderRadius: 15, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.sand },
  cardBody: { flex: 1, minWidth: 0, gap: 4, justifyContent: 'center' },
  titleRow: { flexDirection: 'row', alignItems: 'flex-start', gap: 8 },
  cardTitle: { flex: 1, fontFamily: font.bold, fontSize: 15, lineHeight: 20, color: ui.ink, letterSpacing: -0.2 },
  metaRow: { flexDirection: 'row', alignItems: 'center', gap: 4 },
  metaText: { flexShrink: 1, fontFamily: font.regular, fontSize: 12, color: ui.muted },
  pills: { flexDirection: 'row', flexWrap: 'wrap', gap: 6, marginTop: 2 },
  pill: { flexDirection: 'row', alignItems: 'center', gap: 4, paddingHorizontal: 8, paddingVertical: 3, borderRadius: 999 },
  pillText: { fontFamily: font.semibold, fontSize: 11 },
  premium: { flexDirection: 'row', alignItems: 'flex-start', gap: 6, paddingVertical: 7, paddingHorizontal: 10, borderRadius: 12, backgroundColor: ui.lavender },
  premiumText: { flex: 1, fontFamily: font.medium, fontSize: 11, lineHeight: 15, color: TONES.lavender.ink },
  about: { borderRadius: 16, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card, paddingBottom: 10 },
  aboutHead: { flexDirection: 'row', alignItems: 'center', gap: 8, paddingTop: 10, paddingHorizontal: 12 },
  aboutTitle: { flex: 1, fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  aboutSummary: { paddingHorizontal: 12, paddingTop: 4, fontFamily: font.regular, fontSize: 11, lineHeight: 16, color: ui.muted },
  aboutBody: { gap: 7, paddingHorizontal: 12, paddingTop: 8 },
  aboutLine: { flexDirection: 'row', alignItems: 'flex-start', gap: 8 },
  aboutDot: { width: 5, height: 5, borderRadius: 3, marginTop: 7, backgroundColor: TONES.sage.ink },
  aboutText: { flex: 1, fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.inkSoft },
  sheetInput: { backgroundColor: ui.card, borderRadius: 16, borderWidth: 1, borderColor: ui.line, paddingHorizontal: 14, paddingVertical: 12, fontFamily: font.regular, fontSize: 15, color: ui.ink },
  attribution: { fontFamily: font.regular, fontSize: 11, color: ui.muted, textAlign: 'center', textDecorationLine: 'underline' },
  fitRow: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  grow: { flex: 1 },
  reason: { fontFamily: font.medium, fontSize: 13, lineHeight: 19, color: ui.ink },
  warning: { fontFamily: font.medium, fontSize: 13, lineHeight: 19, color: ui.blushInk },
  rtl: { writingDirection: 'rtl', textAlign: 'right' },
});
