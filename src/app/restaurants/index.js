import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, TextInput, View } from 'react-native';
import { getRestaurantAccess, recommendRestaurants } from '../../api/restaurants';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { describeEmpty, formatPrice } from '../../lib/restaurantUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

export default function RestaurantsScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [locationQuery, setLocationQuery] = useState('');
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState(null);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const runRecommend = useCallback(
    async (area) => {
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
        });
        if (recommendResult.unauthorized) {
          await expired();
          return;
        }
        if (!recommendResult.ok) {
          setState({ status: 'error', message: recommendResult });
          return;
        }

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
      setState({ status: 'loading' });
      runRecommend('');
    }, [runRecommend]),
  );

  if (state.status === 'loading' || (busy && state.status !== 'ready')) {
    return (
      <ScreenShell>
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
          <Text style={styles.muted}>Finding restaurant recommendations…</Text>
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'error') {
    return (
      <ScreenShell>
        <Text style={styles.title}>Restaurants</Text>
        <MessageBox kind={state.message.kind || 'danger'} title={state.message.title} />
        {(state.message.errors || []).map((item) => (
          <Text key={item} style={styles.muted}>
            {item}
          </Text>
        ))}
        <PrimaryButton title="Try again" onPress={() => runRecommend(locationQuery)} />
        <GhostButton title="Back to home" onPress={() => router.replace('/home')} />
      </ScreenShell>
    );
  }

  const { access, result } = state;
  const empty = result.restaurants.length === 0 && result.dishes.length === 0;

  return (
    <ScreenShell>
      <Text style={styles.title}>Restaurants</Text>
      <Text style={styles.lede}>
        {access.isAdvanced ? 'Advanced recommendations' : 'Limited recommendations'} for your profile, allergens,
        and food preferences.
      </Text>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Search area</Text>
        <Text style={styles.muted}>
          Optional. Matches the restaurant location text in the catalog. Device location is not required.
        </Text>
        <TextInput
          value={locationQuery}
          onChangeText={setLocationQuery}
          placeholder="e.g. Beirut"
          placeholderTextColor={colors.muted}
          style={styles.input}
          autoCapitalize="words"
          autoCorrect={false}
        />
        <PrimaryButton title={busy ? 'Searching…' : 'Update recommendations'} onPress={() => runRecommend(locationQuery)} />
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

      {result.mode === 'Advanced' && result.dishes.length > 0 ? (
        <View style={styles.card}>
          <Text style={styles.cardTitle}>Ranked dishes</Text>
          {result.dishes.map((dish) => (
            <View key={dish.dishId} style={styles.item}>
              <Text style={styles.itemTitle}>{dish.dishName}</Text>
              <Text style={styles.muted}>
                {dish.restaurantName}
                {dish.restaurantLocation ? ` · ${dish.restaurantLocation}` : ''}
              </Text>
              <Text style={styles.muted}>
                {dish.estimatedCalories != null ? `${dish.estimatedCalories} kcal` : 'Calories not recorded'}
                {' · '}
                {formatPrice(dish.price, dish.currency)}
                {dish.budgetCompatible === true ? ' · Within daily budget' : ''}
                {dish.budgetCompatible === false ? ' · Over daily budget' : ''}
              </Text>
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
          {result.restaurants.map((restaurant) => (
            <View key={restaurant.restaurantId} style={styles.item}>
              <Text style={styles.itemTitle}>{restaurant.name}</Text>
              {restaurant.location ? <Text style={styles.muted}>{restaurant.location}</Text> : null}
              <Text style={styles.muted}>
                {restaurant.compatibleDishCount} compatible dish
                {restaurant.compatibleDishCount === 1 ? '' : 'es'}
                {restaurant.compatibleDishCount === 0 ? ' · menu unknown' : ''}
              </Text>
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
            </View>
          ))}
        </View>
      ) : null}

      <GhostButton title="Back to home" onPress={() => router.replace('/home')} />
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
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
  },
  item: { paddingVertical: 10, borderTopWidth: StyleSheet.hairlineWidth, borderTopColor: colors.border, gap: 4 },
  itemTitle: { fontSize: 16, fontWeight: '600', color: colors.text },
  reason: { color: colors.text, lineHeight: 18 },
  missing: { color: colors.muted, fontStyle: 'italic', lineHeight: 18 },
});
