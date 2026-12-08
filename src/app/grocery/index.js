import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import {
  generateGroceryList,
  getCurrentGroceryList,
  getGroceryAccess,
  setGroceryItemChecked,
} from '../../api/grocery';
import { getCurrentMealPlan } from '../../api/mealPlan';
import { ScreenShell } from '../../components/ScreenShell';
import { BigNumber, Chip, PillButton, Ring, SectionHeader, Tile, TileLabel } from '../../components/modern';
import { MessageBox } from '../../components/ui';
import {
  countConfirmedHomeMeals,
  describeListState,
  describeOutdatedList,
  formatUsedIn,
  formatCost,
  formatGrams,
  premiumOptimizedPrompt,
  withItemChecked,
} from '../../lib/groceryUi';
import { clearSession, loadSession } from '../../session';
import { font, ui, uiRadius } from '../../theme';

export default function GroceryScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState(null);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }

      setState({ status: 'loading' });
      setNotice(null);

      // Sequential on device: parallel calls through the flaky tunnel often hit
      // 408/502 when one account's DB work is slower (e.g. larger Gmail plans).
      const accessResult = await getGroceryAccess(session.accessToken);
      if (accessResult.unauthorized) {
        await expired();
        return;
      }
      if (!accessResult.ok) {
        setState({ status: 'error', message: accessResult });
        return;
      }

      const planResult = await getCurrentMealPlan(session.accessToken);
      if (planResult.unauthorized) {
        await expired();
        return;
      }
      if (!planResult.ok) {
        setState({ status: 'error', message: planResult });
        return;
      }

      const plan = planResult.plan;
      if (!plan) {
        setState({
          status: 'ready',
          access: accessResult.access,
          list: null,
          noPlan: true,
          confirmedMeals: 0,
        });
        return;
      }

      const confirmedMeals = countConfirmedHomeMeals(plan);
      const listResult = await getCurrentGroceryList(session.accessToken);
      if (listResult.unauthorized) {
        await expired();
        return;
      }

      if (listResult.ok) {
        setState({
          status: 'ready',
          access: listResult.list?.access ?? accessResult.access,
          list: listResult.list,
          noPlan: false,
          confirmedMeals,
        });
        return;
      }

      if (listResult.missing) {
        setState({
          status: 'ready',
          access: accessResult.access,
          list: null,
          noPlan: listResult.noPlan === true,
          confirmedMeals,
        });
        return;
      }

      setState({ status: 'error', message: listResult });
    } catch (error) {
      setState({
        status: 'error',
        message: {
          kind: 'danger',
          title: error?.message || 'The grocery list screen could not be loaded.',
          errors: [],
        },
      });
    }
  }, [expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const generate = async () => {
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }
      if ((state.confirmedMeals ?? 0) < 1) {
        setNotice({
          kind: 'warning',
          title:
            'Confirm at least one meal on your plan first (tap Confirm Breakfast / Lunch / Dinner / Drink), then generate the grocery list.',
        });
        return;
      }
      setBusy(true);
      setNotice(null);
      const result = await generateGroceryList(session.accessToken);
      setBusy(false);
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setNotice(result);
        return;
      }
      setState({
        status: 'ready',
        access: result.list?.access ?? state.access,
        list: result.list,
        noPlan: false,
        confirmedMeals: state.confirmedMeals ?? 0,
      });
      setNotice({
        kind: 'success',
        title:
          result.list?.listType === 'Optimized'
            ? 'Your optimized grocery list is ready.'
            : 'Your grocery list is ready.',
      });
    } catch (error) {
      setBusy(false);
      setNotice({
        kind: 'danger',
        title: error?.message || 'The grocery list could not be generated.',
      });
    }
  };

  const toggleChecked = async (item) => {
    if (busy || !state.list) return;
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    const nextChecked = !item.isChecked;
    setState((current) => ({
      ...current,
      list: withItemChecked(current.list, item.itemId, nextChecked),
    }));
    const result = await setGroceryItemChecked(session.accessToken, item.itemId, nextChecked);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setState((current) => ({
        ...current,
        list: withItemChecked(current.list, item.itemId, item.isChecked),
      }));
      setNotice(result);
    }
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const view = describeListState({
    loading: state.status === 'loading',
    error: state.status === 'error' ? state.message : null,
    list: state.list,
    noPlan: state.noPlan,
  });
  const upgradeHint = premiumOptimizedPrompt(state.access);
  const outdated = describeOutdatedList(state.list);
  const needsConfirm = view === 'empty' && (state.confirmedMeals ?? 0) < 1;

  if (view === 'loading') {
    return (
      <ScreenShell variant="modern" title="Grocery list" onBack={back}>
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} />
          <Text style={styles.muted}>Loading grocery list…</Text>
        </View>
      </ScreenShell>
    );
  }

  if (view === 'error') {
    return (
      <ScreenShell variant="modern" title="Grocery list" onBack={back}>
        <MessageBox {...(state.message || { title: 'Something went wrong.' })} />
        <PillButton title="Try again" onPress={load} />
        <PillButton light title="Back to home" onPress={() => router.replace('/home')} />
      </ScreenShell>
    );
  }

  const items = state.list?.items ?? [];
  const checkedCount = items.filter((item) => item.isChecked).length;
  const boughtPercent = items.length ? Math.round((checkedCount / items.length) * 100) : 0;

  return (
    <ScreenShell
      variant="modern"
      title="Grocery list"
      subtitle="Built from meals you confirmed on your plan. Pending taps without Confirm are not included."
      onBack={back}
    >
      <View style={styles.typeRow}>
        <Chip
          label={state.access?.isOptimized ? '✨ Optimized list' : 'Basic list'}
          tone={state.access?.isOptimized ? 'lavender' : 'white'}
        />
      </View>
      {upgradeHint ? (
        <Tile tone="lavender">
          <Text style={styles.hintText}>{upgradeHint}</Text>
        </Tile>
      ) : null}

      {notice ? <MessageBox {...notice} /> : null}

      {view === 'no-plan' ? (
        <Tile style={styles.card}>
          <Text style={styles.cardTitle}>🗓️ Create a meal plan first</Text>
          <Text style={styles.muted}>A grocery list needs an active plan with confirmed home-cooking meals.</Text>
          <PillButton title="Open meal plan" onPress={() => router.push('/plan')} />
        </Tile>
      ) : null}

      {view === 'empty' || view === 'empty-items' ? (
        <Tile style={styles.card}>
          <Text style={styles.cardTitle}>
            {view === 'empty-items' ? '🥕 No ingredients found' : '🛒 No list yet'}
          </Text>
          <Text style={styles.muted}>
            {needsConfirm
              ? 'Open your meal plan, choose options, tap Confirm for each meal, then come back and generate.'
              : view === 'empty-items'
                ? 'Confirm meals that have catalog ingredients, then regenerate.'
                : `You have ${state.confirmedMeals} confirmed meal${state.confirmedMeals === 1 ? '' : 's'}. Generate a consolidated shopping list.`}
          </Text>
          {needsConfirm ? (
            <PillButton title="Confirm meals on my plan" onPress={() => router.push('/plan')} />
          ) : (
            <PillButton
              title={view === 'empty-items' ? 'Regenerate list' : 'Generate grocery list'}
              onPress={generate}
              loading={busy}
            />
          )}
          <PillButton light title="Review meal choices" onPress={() => router.push('/plan')} />
        </Tile>
      ) : null}

      {view === 'ready' && state.list ? (
        <>
          {outdated ? (
            <Tile tone="sand" style={styles.card}>
              <View accessibilityRole="alert" style={styles.outdatedText}>
                <Text style={styles.outdatedTitle}>{outdated.title}</Text>
                <Text style={styles.outdatedBody}>{outdated.body}</Text>
              </View>
              <PillButton title="Regenerate now" onPress={generate} loading={busy} />
            </Tile>
          ) : null}

          <Tile tone="sage" style={styles.progressTile}>
            <View style={styles.progressText}>
              <TileLabel tone="sage">Bought</TileLabel>
              <BigNumber value={checkedCount} unit={`of ${items.length} items`} size={30} tone="sage" />
            </View>
            <Ring percent={boughtPercent} size={64} stroke={7} label={`${boughtPercent}%`} />
          </Tile>

          <View style={styles.statRow}>
            <Tile tone="lavender" style={styles.statTile}>
              <TileLabel tone="lavender">Meals</TileLabel>
              <Text style={styles.statValue}>{state.list.selectedMealCount}</Text>
            </Tile>
            {state.list.estimatedTotalCost != null ? (
              <Tile tone="sand" style={styles.statTile}>
                <TileLabel tone="sand">Est. total</TileLabel>
                <Text style={styles.statValue} numberOfLines={1}>
                  {formatCost(state.list.estimatedTotalCost, state.list.currency)}
                </Text>
              </Tile>
            ) : null}
          </View>

          <SectionHeader title="Items" />
          <View style={styles.list}>
            {items.map((item) => (
              <Pressable
                key={item.itemId}
                accessibilityRole="checkbox"
                accessibilityState={{ checked: item.isChecked }}
                accessibilityLabel={`${item.name}, ${formatGrams(item.quantityGrams)}`}
                onPress={() => toggleChecked(item)}
                style={({ pressed }) => [styles.item, item.isChecked && styles.itemChecked, pressed && { opacity: 0.85 }]}
              >
                <View style={[styles.check, item.isChecked && styles.checkOn]}>
                  {item.isChecked ? <Text style={styles.checkMark}>✓</Text> : null}
                </View>
                <View style={styles.itemText}>
                  <Text style={[styles.itemName, item.isChecked && styles.itemNameDone]}>{item.name}</Text>
                  <Text style={styles.itemMeta}>
                    {formatGrams(item.quantityGrams)}
                    {item.mealCount > 1 ? ` · ${item.mealCount} meals` : ''}
                  </Text>
                  {formatUsedIn(item) ? <Text style={styles.usedIn}>{formatUsedIn(item)}</Text> : null}
                </View>
                {item.estimatedCost != null ? (
                  <Text style={styles.itemCost}>{formatCost(item.estimatedCost, item.currency)}</Text>
                ) : null}
              </Pressable>
            ))}
          </View>

          {(state.list.notes ?? []).map((note) => (
            <Text key={note} style={styles.footnote}>
              {note}
            </Text>
          ))}

          {outdated ? null : <PillButton title="Regenerate list" onPress={generate} loading={busy} />}
          <PillButton light title="Edit meal choices" onPress={() => router.push('/plan')} />
        </>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  center: { paddingVertical: 80, alignItems: 'center', gap: 12 },
  card: { gap: 10, padding: 16 },
  cardTitle: { fontFamily: font.bold, fontSize: 17, color: ui.ink },
  muted: { fontFamily: font.regular, fontSize: 14, lineHeight: 20, color: ui.muted },
  footnote: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  typeRow: { flexDirection: 'row', marginTop: -4 },
  hintText: { fontFamily: font.regular, fontSize: 13, lineHeight: 18, color: ui.lavenderInk },
  outdatedText: { gap: 4 },
  outdatedTitle: { fontFamily: font.bold, fontSize: 16, color: ui.sandInk },
  outdatedBody: { fontFamily: font.regular, fontSize: 14, lineHeight: 20, color: ui.inkSoft },
  progressTile: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 16 },
  progressText: { flex: 1, gap: 2 },
  statRow: { flexDirection: 'row', gap: 8 },
  statTile: { flex: 1, paddingVertical: 12 },
  statValue: { fontFamily: font.bold, fontSize: 20, color: ui.ink },
  list: { gap: 8 },
  item: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
    backgroundColor: ui.card,
    borderRadius: uiRadius.row,
    borderWidth: 1,
    borderColor: ui.line,
    paddingVertical: 10,
    paddingHorizontal: 12,
  },
  itemChecked: { backgroundColor: ui.page },
  itemText: { flex: 1, gap: 1 },
  itemName: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  itemNameDone: { textDecorationLine: 'line-through', color: ui.faint },
  itemMeta: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  itemCost: { fontFamily: font.semibold, fontSize: 13, color: ui.inkSoft },
  usedIn: { fontFamily: font.regular, fontSize: 11, lineHeight: 16, color: ui.faint },
  check: {
    width: 26,
    height: 26,
    borderRadius: 13,
    borderWidth: 1.5,
    borderColor: ui.lineStrong,
    backgroundColor: ui.card,
    alignItems: 'center',
    justifyContent: 'center',
  },
  checkOn: { borderColor: ui.sageInk, backgroundColor: ui.sageInk },
  checkMark: { fontFamily: font.bold, fontSize: 13, color: ui.card },
});
