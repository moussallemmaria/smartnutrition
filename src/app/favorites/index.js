import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { listFavorites, removeFavorite } from '../../api/favorites';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  describeFavoritesState,
  favoriteHeartGlyph,
  isArabicText,
  mealTypeIcon,
  nutritionLine,
} from '../../lib/favoritesUi';
import { startTimer } from '../../lib/perf';
import { clearSession, loadSession } from '../../session';
import { calmColors as colors, calmRadius as radius } from '../../theme';
import { calmSheet } from '../../components/calm';

export default function FavoritesScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [busyMealId, setBusyMealId] = useState(null);
  const [notice, setNotice] = useState(null);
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
      <ScreenShell variant="modern" title="Favorites" onBack={back}>
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
          <Text style={styles.muted}>Loading your favorite meals…</Text>
        </View>
      </ScreenShell>
    );
  }

  if (view === 'error') {
    return (
      <ScreenShell variant="modern" title="Favorites" onBack={back}>
        <MessageBox {...(state.message || { title: 'Something went wrong.' })} />
        <GhostButton title="Try again" onPress={() => load({ soft: false, force: true })} />
        <GhostButton title="Back to home" onPress={() => router.replace('/home')} />
      </ScreenShell>
    );
  }

  if (view === 'empty') {
    return (
      <ScreenShell variant="modern" title="Favorites" onBack={back}>
        <View style={styles.emptyCard}>
          <Text style={styles.emptyIcon}>♡</Text>
          <Text style={styles.emptyTitle}>No favorites yet</Text>
          <Text style={styles.muted}>
            Save meals you love from your plan. They stay here so you can find them later, and future plans can prefer
            them when they still fit your nutrition and restrictions.
          </Text>
          <PrimaryButton title="Open my plan" onPress={() => router.push('/plan')} showArrow />
          <GhostButton title="Back to home" onPress={() => router.replace('/home')} />
        </View>
      </ScreenShell>
    );
  }

  return (
    <ScreenShell variant="modern" title="Favorites" onBack={back}>
      <Text style={styles.lead}>
        Meals you saved for later. Future plans may prefer these when they still match your calories, allergies, and
        preferences.
      </Text>
      {notice ? <MessageBox {...notice} /> : null}

      {state.items.map((item) => {
        const removing = busyMealId === item.mealId;
        const arabic = isArabicText(item.name);
        return (
          <View key={item.mealId} style={[styles.card, !item.isAvailable && styles.cardMuted]}>
            <View style={styles.cardHeader}>
              <View style={[styles.typeIcon, { backgroundColor: colors.pink }]}>
                <Text style={styles.typeIconText}>{mealTypeIcon(item.mealType)}</Text>
              </View>
              <View style={styles.cardText}>
                <Text style={[styles.cardTitle, arabic && styles.rtl]} accessibilityRole="header">
                  {item.name}
                </Text>
                <Text style={styles.meta}>
                  {[item.mealType, item.servingSize, ...(item.cuisines || [])].filter(Boolean).join(' · ') || 'Saved meal'}
                </Text>
                {nutritionLine(item) ? <Text style={styles.nutrition}>{nutritionLine(item)}</Text> : null}
                {!item.isAvailable ? (
                  <Text style={styles.unavailable}>This meal is no longer in the catalog.</Text>
                ) : null}
              </View>
              <Pressable
                accessibilityRole="button"
                accessibilityLabel={`Remove ${item.name} from favorites`}
                disabled={removing || busyMealId != null}
                onPress={() => onRemove(item)}
                hitSlop={8}
                style={({ pressed }) => [styles.heartButton, pressed && { opacity: 0.7 }]}
              >
                {removing ? (
                  <ActivityIndicator color={colors.danger} />
                ) : (
                  <Text style={styles.heartFilled}>{favoriteHeartGlyph(true)}</Text>
                )}
              </Pressable>
            </View>
            {item.isAvailable ? (
              <GhostButton title="Open my plan" onPress={() => router.push('/plan')} />
            ) : null}
          </View>
        );
      })}
    </ScreenShell>
  );
}

const styles = calmSheet({
  center: { alignItems: 'center', gap: 12, paddingVertical: 40 },
  lead: { color: colors.muted, fontSize: 15, lineHeight: 22, marginBottom: 8 },
  muted: { color: colors.muted, fontSize: 14, lineHeight: 21 },
  emptyCard: {
    backgroundColor: colors.pink,
    borderRadius: radius.card,
    padding: 22,
    gap: 12,
  },
  emptyIcon: { fontSize: 36, color: colors.danger },
  emptyTitle: { fontSize: 22, fontWeight: '700', color: colors.text },
  card: {
    backgroundColor: colors.white,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 16,
    marginBottom: 12,
    gap: 10,
  },
  cardMuted: { opacity: 0.85, backgroundColor: colors.yellow },
  cardHeader: { flexDirection: 'row', alignItems: 'flex-start', gap: 12 },
  typeIcon: {
    width: 44,
    height: 44,
    borderRadius: 14,
    alignItems: 'center',
    justifyContent: 'center',
  },
  typeIconText: { fontSize: 20 },
  cardText: { flex: 1, gap: 4 },
  cardTitle: { fontSize: 17, fontWeight: '700', color: colors.text },
  meta: { color: colors.muted, fontSize: 13 },
  nutrition: { color: colors.text, fontSize: 13, marginTop: 2 },
  unavailable: { color: colors.warning, fontSize: 13, marginTop: 4 },
  heartButton: {
    width: 40,
    height: 40,
    borderRadius: 20,
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: colors.pink,
  },
  heartFilled: { fontSize: 22, color: colors.danger },
  rtl: { writingDirection: 'rtl', textAlign: 'right' },
});
