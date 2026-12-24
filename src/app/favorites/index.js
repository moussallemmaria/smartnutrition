import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Image, Pressable, StyleSheet, Text, View, useWindowDimensions } from 'react-native';
import { listFavorites, removeFavorite } from '../../api/favorites';
import { ScreenShell } from '../../components/ScreenShell';
import { FilterChips, PhotoHero, TopTitle, calmPageStyles as page } from '../../components/calmPage';
import { dishPhotoFor } from '../../components/mealPhotos';
import { Chip, IconBadge, PillButton, TONES, TileLabel } from '../../components/modern';
import { MessageBox } from '../../components/ui';
import {
  describeFavoritesState,
  isArabicText,
} from '../../lib/favoritesUi';
import { startTimer } from '../../lib/perf';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

// Display only: an accent per meal type.
const TYPE_TONE = Object.freeze({ Breakfast: 'sand', Lunch: 'sage', Dinner: 'lavender', Snack: 'blush' });

const EMPTY_PHOTO = require('../../../assets/images/food/harvest-vegetable-flatlay.jpg');
const TYPE_ORDER = ['Breakfast', 'Lunch', 'Dinner', 'Snack', 'Drink'];

export default function FavoritesScreen() {
  // Display only: two equal columns with a fixed 4:3 photo, so a photo can never take its own pixel height.
  const { width: windowWidth } = useWindowDimensions();
  const cardWidth = Math.floor((Math.min(windowWidth - 32, 520) - 12) / 2);
  const photoHeight = Math.round((cardWidth - 12) * 0.75);
  const [state, setState] = useState({ status: 'loading' });
  const [busyMealId, setBusyMealId] = useState(null);
  const [notice, setNotice] = useState(null);
  const [type, setType] = useState('all');
  const hasReadyRef = useRef(false);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async ({ soft = false, force = false } = {}) => {
    const timer = startTimer('favorites.load');
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }

      if (!soft || !hasReadyRef.current) {
        setState({ status: 'loading' });
      }

      const result = await listFavorites(session.accessToken, { force });
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setState({ status: 'error', message: result });
        return;
      }

      hasReadyRef.current = true;
      setState({ status: 'ready', session, items: result.items });
    } catch (error) {
      setState({
        status: 'error',
        message: {
          kind: 'error',
          title: error?.message || 'Favorites could not be loaded.',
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

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const view = describeFavoritesState({
    loading: state.status === 'loading',
    error: state.status === 'error' ? state.message : null,
    items: state.items,
  });

  const onRemove = async (item) => {
    if (!state.session || busyMealId) return;
    setNotice(null);
    setBusyMealId(item.mealId);
    try {
      const result = await removeFavorite(state.session.accessToken, item.mealId);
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
        items: (current.items || []).filter((row) => row.mealId !== item.mealId),
      }));
    } finally {
      setBusyMealId(null);
    }
  };

  if (view === 'loading') {
    return (
      <ScreenShell variant="modern" topTitle={<TopTitle>Favorites</TopTitle>} onBack={back}>
        <View style={page.center}>
          <ActivityIndicator color={ui.ink} />
        </View>
      </ScreenShell>
    );
  }

  if (view === 'error') {
    return (
      <ScreenShell variant="modern" topTitle={<TopTitle>Favorites</TopTitle>} onBack={back}>
        <MessageBox {...(state.message || { title: 'Something went wrong.' })} />
        <PillButton title="Try again" onPress={() => load({ soft: false, force: true })} />
      </ScreenShell>
    );
  }

  if (view === 'empty') {
    return (
      <ScreenShell variant="modern" topTitle={<TopTitle>Favorites</TopTitle>} onBack={back}>
        <PhotoHero source={EMPTY_PHOTO} title="No favorites yet" subtitle="Tap ♡ on a meal in your plan" height={170} />
        <View style={styles.emptyCard}>
          <View style={styles.emptyHeart}>
            <Ionicons name="heart-outline" size={22} color={ui.blushInk} />
          </View>
          <Text style={styles.emptyText}>
            Saved meals show up here, and future plans can pick them when they still fit you.
          </Text>
        </View>
        <PillButton title="Open my plan" onPress={() => router.push('/plan')} />
      </ScreenShell>
    );
  }

  const types = TYPE_ORDER.filter((name) => state.items.some((item) => item.mealType === name));
  const shown = type === 'all' ? state.items : state.items.filter((item) => item.mealType === type);

  return (
    <ScreenShell variant="modern" topTitle={<TopTitle>Favorites</TopTitle>} onBack={back}>
      <View style={styles.intro}>
        <IconBadge iconName="heart" tone="white" size={40} />
        <View style={{ flex: 1, minWidth: 0, gap: 2 }}>
          <TileLabel tone="blush">YOUR SAVED MEALS</TileLabel>
          <Text style={styles.introTitle}>Meals you love</Text>
          <Text style={styles.introText}>Future plans can pick these when they still fit you.</Text>
        </View>
        <Chip label={`${state.items.length} saved`} tone="white" />
      </View>
      {types.length > 1 ? (
        <FilterChips
          options={[{ value: 'all', label: 'All' }, ...types.map((name) => ({ value: name, label: name }))]}
          value={type}
          onChange={setType}
        />
      ) : null}
      {notice ? <MessageBox {...notice} /> : null}

      <View style={styles.grid}>
        {shown.map((item) => {
          const removing = busyMealId === item.mealId;
          const arabic = isArabicText(item.name);
          const sub = [item.mealType, item.calories != null ? `${Math.round(item.calories)} kcal` : null]
            .filter(Boolean)
            .join(' · ');
          return (
            <View key={item.mealId} style={[styles.card, { width: cardWidth }, !item.isAvailable && styles.cardMuted]}>
              <Pressable
                accessibilityRole="button"
                accessibilityLabel={`${item.name}, open recipe`}
                disabled={!item.isAvailable}
                onPress={() => router.push(`/recipe/${encodeURIComponent(item.mealId)}`)}
                style={({ pressed }) => [styles.cardBody, pressed && page.pressed]}
              >
                <View style={[styles.photoWrap, { height: photoHeight }]}>
                  <Image
                    source={dishPhotoFor(item.name, item.mealType)}
                    style={styles.photo}
                    resizeMode="cover"
                    accessibilityIgnoresInvertColors
                  />
                  {item.mealType ? (
                    <View style={[styles.type, { backgroundColor: TONES[TYPE_TONE[item.mealType] ?? 'mist'].bg }]}>
                      <Text style={[styles.typeText, { color: TONES[TYPE_TONE[item.mealType] ?? 'mist'].ink }]}>{item.mealType}</Text>
                    </View>
                  ) : null}
                </View>
                <View style={styles.info}>
                  <Text style={[styles.name, arabic && styles.rtl]} numberOfLines={2}>
                    {item.name}
                  </Text>
                  {item.isAvailable ? (
                    item.calories != null ? (
                      <View style={styles.kcalRow}>
                        <Ionicons name="flame-outline" size={13} color={ui.muted} />
                        <Text style={styles.sub}>{`${Math.round(item.calories)} kcal`}</Text>
                      </View>
                    ) : item.mealType ? null : (
                      <Text style={styles.sub}>{sub || 'Saved meal'}</Text>
                    )
                  ) : (
                    <Text style={styles.sub} numberOfLines={1}>No longer available</Text>
                  )}
                </View>
              </Pressable>
              <Pressable
                accessibilityRole="button"
                accessibilityLabel={`Remove ${item.name} from favorites`}
                disabled={busyMealId != null}
                onPress={() => onRemove(item)}
                hitSlop={8}
                style={({ pressed }) => [styles.heart, pressed && page.pressed]}
              >
                {removing ? (
                  <ActivityIndicator size="small" color={ui.blushInk} />
                ) : (
                  <Ionicons name="heart" size={17} color={ui.blushInk} />
                )}
              </Pressable>
            </View>
          );
        })}
      </View>
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  centerText: { textAlign: 'center' },
  intro: { flexDirection: 'row', alignItems: 'center', gap: 12, padding: 14, borderRadius: 20, backgroundColor: ui.blush },
  introTitle: { fontFamily: font.bold, fontSize: 17, color: ui.ink, letterSpacing: -0.3 },
  introText: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.ink, opacity: 0.75 },
  grid: { flexDirection: 'row', flexWrap: 'wrap', gap: 12 },
  card: {
    padding: 6,
    backgroundColor: ui.card,
    borderRadius: 20,
    borderWidth: 1,
    borderColor: ui.line,
    shadowColor: '#000',
    shadowOpacity: 0.05,
    shadowRadius: 8,
    shadowOffset: { width: 0, height: 2 },
    elevation: 1,
  },
  cardBody: {},
  cardMuted: { opacity: 0.6 },
  photoWrap: { width: '100%', borderRadius: 14, overflow: 'hidden', backgroundColor: ui.sage },
  photo: { width: '100%', height: '100%' },
  info: { paddingHorizontal: 6, paddingTop: 8, paddingBottom: 6, gap: 4 },
  type: { position: 'absolute', left: 8, bottom: 8, paddingHorizontal: 8, paddingVertical: 3, borderRadius: 999 },
  typeText: { fontFamily: font.semibold, fontSize: 10, letterSpacing: 0.3 },
  heart: {
    position: 'absolute',
    right: 12,
    top: 12,
    width: 32,
    height: 32,
    borderRadius: 16,
    backgroundColor: ui.card,
    alignItems: 'center',
    justifyContent: 'center',
    shadowColor: '#000',
    shadowOpacity: 0.12,
    shadowRadius: 4,
    shadowOffset: { width: 0, height: 1 },
    elevation: 2,
  },
  name: { fontFamily: font.semibold, fontSize: 14, lineHeight: 19, color: ui.ink, minHeight: 38 },
  kcalRow: { flexDirection: 'row', alignItems: 'center', gap: 4 },
  sub: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  rtl: { writingDirection: 'rtl', textAlign: 'right' },
  emptyCard: { flexDirection: 'row', alignItems: 'center', gap: 12, padding: 14, borderRadius: 20, backgroundColor: ui.blush },
  emptyHeart: { width: 40, height: 40, borderRadius: 20, backgroundColor: ui.card, alignItems: 'center', justifyContent: 'center' },
  emptyText: { flex: 1, fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.ink },
});
