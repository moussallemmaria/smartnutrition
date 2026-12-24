import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Image, Pressable, StyleSheet, Text, View } from 'react-native';
import { listFavorites, removeFavorite } from '../../api/favorites';
import { ScreenShell } from '../../components/ScreenShell';
import { FilterChips, PhotoHero, TopTitle, calmPageStyles as page } from '../../components/calmPage';
import { dishPhotoFor } from '../../components/mealPhotos';
import { PillButton } from '../../components/modern';
import { MessageBox } from '../../components/ui';
import {
  describeFavoritesState,
  isArabicText,
} from '../../lib/favoritesUi';
import { startTimer } from '../../lib/perf';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

const EMPTY_PHOTO = require('../../../assets/images/food/harvest-vegetable-flatlay.jpg');
const TYPE_ORDER = ['Breakfast', 'Lunch', 'Dinner', 'Snack', 'Drink'];

export default function FavoritesScreen() {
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
        <Text style={[page.muted, styles.centerText]}>
          Saved meals show up here, and future plans can pick them when they still fit you.
        </Text>
        <PillButton title="Open my plan" onPress={() => router.push('/plan')} />
      </ScreenShell>
    );
  }

  const types = TYPE_ORDER.filter((name) => state.items.some((item) => item.mealType === name));
  const shown = type === 'all' ? state.items : state.items.filter((item) => item.mealType === type);

  return (
    <ScreenShell variant="modern" topTitle={<TopTitle>Favorites</TopTitle>} onBack={back}>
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
            <View key={item.mealId} style={[styles.card, !item.isAvailable && styles.cardMuted]}>
              <Pressable
                accessibilityRole="button"
                accessibilityLabel={`${item.name}, open recipe`}
                disabled={!item.isAvailable}
                onPress={() => router.push(`/recipe/${encodeURIComponent(item.mealId)}`)}
                style={({ pressed }) => [styles.cardBody, pressed && page.pressed]}
              >
                <Image source={dishPhotoFor(item.name, item.mealType)} style={styles.photo} accessibilityIgnoresInvertColors />
                <Text style={[styles.name, arabic && styles.rtl]} numberOfLines={1}>
                  {item.name}
                </Text>
                <Text style={styles.sub} numberOfLines={1}>
                  {item.isAvailable ? sub || 'Saved meal' : 'No longer available'}
                </Text>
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
                  <Ionicons name="heart" size={15} color={ui.blushInk} />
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
  grid: { flexDirection: 'row', flexWrap: 'wrap', gap: 10 },
  card: { flexBasis: '47%', flexGrow: 1, maxWidth: '50%', backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, padding: 8 },
  cardBody: { gap: 2 },
  cardMuted: { opacity: 0.6 },
  photo: { width: '100%', height: 120, borderRadius: 14, backgroundColor: ui.sage },
  heart: { position: 'absolute', right: 14, top: 14, width: 28, height: 28, borderRadius: 14, backgroundColor: ui.card, alignItems: 'center', justifyContent: 'center' },
  name: { fontFamily: font.semibold, fontSize: 14, color: ui.ink, marginTop: 4 },
  sub: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  rtl: { writingDirection: 'rtl', textAlign: 'right' },
});
