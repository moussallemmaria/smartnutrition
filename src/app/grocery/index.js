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
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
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
import { colors, radius } from '../../theme';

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
      <ScreenShell title="Grocery list" onBack={back}>
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
          <Text style={styles.muted}>Loading grocery list…</Text>
        </View>
      </ScreenShell>
    );
  }

  if (view === 'error') {
    return (
      <ScreenShell title="Grocery list" onBack={back}>
        <MessageBox {...(state.message || { title: 'Something went wrong.' })} />
        <GhostButton title="Try again" onPress={load} />
        <GhostButton title="Back to home" onPress={() => router.replace('/home')} />
      </ScreenShell>
    );
  }

  return (
    <ScreenShell title="Grocery list" onBack={back}>
      <View style={styles.card}>
        <Text style={styles.cardTitle}>
          {state.access?.isOptimized ? 'Optimized grocery list' : 'Basic grocery list'}
        </Text>
        <Text style={styles.muted}>
          Built from meals you confirmed on your plan. Pending taps without Confirm are not included.
        </Text>
        {upgradeHint ? (
          <View style={styles.hintBox}>
            <Text style={styles.hintText}>{upgradeHint}</Text>
          </View>
        ) : null}
      </View>

      {notice ? <MessageBox {...notice} /> : null}

      {view === 'no-plan' ? (
        <View style={styles.card}>
          <Text style={styles.cardTitle}>Create a meal plan first</Text>
          <Text style={styles.muted}>A grocery list needs an active plan with confirmed home-cooking meals.</Text>
          <PrimaryButton title="Open meal plan" onPress={() => router.push('/plan')} showArrow={false} />
        </View>
      ) : null}

      {view === 'empty' || view === 'empty-items' ? (
        <View style={styles.card}>
          <Text style={styles.cardTitle}>
            {view === 'empty-items' ? 'No ingredients found' : 'No list yet'}
          </Text>
          <Text style={styles.muted}>
            {needsConfirm
              ? 'Open your meal plan, choose options, tap Confirm for each meal, then come back and generate.'
              : view === 'empty-items'
                ? 'Confirm meals that have catalog ingredients, then regenerate.'
                : `You have ${state.confirmedMeals} confirmed meal${state.confirmedMeals === 1 ? '' : 's'}. Generate a consolidated shopping list.`}
          </Text>
          {needsConfirm ? (
            <PrimaryButton title="Confirm meals on my plan" onPress={() => router.push('/plan')} showArrow={false} />
          ) : (
            <PrimaryButton
              title={view === 'empty-items' ? 'Regenerate list' : 'Generate grocery list'}
              onPress={generate}
              loading={busy}
              showArrow={false}
            />
          )}
          <GhostButton title="Review meal choices" onPress={() => router.push('/plan')} />
        </View>
      ) : null}

      {view === 'ready' && state.list ? (
        <>
          {outdated ? (
            <View style={styles.outdated} accessibilityRole="alert">
              <Text style={styles.outdatedTitle}>{outdated.title}</Text>
              <Text style={styles.outdatedBody}>{outdated.body}</Text>
              <PrimaryButton title="Regenerate now" onPress={generate} loading={busy} showArrow={false} />
            </View>
          ) : null}

          <View style={styles.summary}>
            <View style={styles.summaryItem}>
              <Text style={styles.summaryLabel}>Items</Text>
              <Text style={styles.summaryValue}>{state.list.items.length}</Text>
            </View>
            <View style={styles.summaryItem}>
              <Text style={styles.summaryLabel}>Meals</Text>
              <Text style={styles.summaryValue}>{state.list.selectedMealCount}</Text>
            </View>
            {state.list.estimatedTotalCost != null ? (
              <View style={styles.summaryItem}>
                <Text style={styles.summaryLabel}>Est. total</Text>
                <Text style={styles.summaryValue}>
                  {formatCost(state.list.estimatedTotalCost, state.list.currency)}
                </Text>
              </View>
            ) : null}
          </View>

          {state.list.items.map((item) => (
            <Pressable
              key={item.itemId}
              accessibilityRole="checkbox"
              accessibilityState={{ checked: item.isChecked }}
              accessibilityLabel={`${item.name}, ${formatGrams(item.quantityGrams)}`}
              onPress={() => toggleChecked(item)}
              style={({ pressed }) => [
                styles.item,
                item.isChecked && styles.itemChecked,
                pressed && { opacity: 0.85 },
              ]}
            >
              <View style={[styles.check, item.isChecked && styles.checkOn]}>
                {item.isChecked ? <Text style={styles.checkMark}>✓</Text> : null}
              </View>
              <View style={styles.itemText}>
                <Text style={[styles.itemName, item.isChecked && styles.itemNameDone]}>{item.name}</Text>
                <Text style={styles.itemMeta}>
                  {formatGrams(item.quantityGrams)}
                  {item.mealCount > 1 ? ` · ${item.mealCount} meals` : ''}
                  {item.estimatedCost != null
                    ? ` · ${formatCost(item.estimatedCost, item.currency)}`
                    : ''}
                </Text>
                {formatUsedIn(item) ? <Text style={styles.usedIn}>{formatUsedIn(item)}</Text> : null}
              </View>
            </Pressable>
          ))}

          {(state.list.notes ?? []).map((note) => (
            <Text key={note} style={styles.footnote}>
              {note}
            </Text>
          ))}

          {outdated ? null : (
            <PrimaryButton title="Regenerate list" onPress={generate} loading={busy} showArrow={false} />
          )}
          <GhostButton title="Edit meal choices" onPress={() => router.push('/plan')} />
        </>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  center: {
    paddingVertical: 80,
    alignItems: 'center',
    gap: 12,
  },
  card: {
    backgroundColor: 'rgba(255,255,255,0.92)',
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 16,
    gap: 10,
  },
  cardTitle: {
    fontSize: 17,
    fontWeight: '800',
    color: colors.text,
  },
  muted: {
    fontSize: 14,
    lineHeight: 20,
    color: colors.muted,
  },
  hintBox: {
    backgroundColor: colors.lavender,
    borderRadius: radius.pill,
    paddingHorizontal: 12,
    paddingVertical: 8,
  },
  hintText: {
    fontSize: 13,
    lineHeight: 18,
    color: colors.text,
  },
  summary: {
    flexDirection: 'row',
    gap: 10,
    backgroundColor: colors.yellow,
    borderRadius: radius.card,
    padding: 14,
  },
  summaryItem: {
    flex: 1,
    gap: 2,
  },
  summaryLabel: {
    fontSize: 11,
    fontWeight: '700',
    color: colors.muted,
    textTransform: 'uppercase',
    letterSpacing: 0.6,
  },
  summaryValue: {
    fontSize: 18,
    fontWeight: '800',
    color: colors.text,
  },
  item: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
    backgroundColor: colors.white,
    borderRadius: 18,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 12,
  },
  itemChecked: {
    backgroundColor: colors.green,
    borderColor: colors.focus,
  },
  itemText: {
    flex: 1,
    gap: 2,
  },
  itemName: {
    fontSize: 15,
    fontWeight: '700',
    color: colors.text,
  },
  itemNameDone: {
    textDecorationLine: 'line-through',
    color: colors.muted,
  },
  itemMeta: {
    fontSize: 13,
    color: colors.muted,
  },
  check: {
    width: 26,
    height: 26,
    borderRadius: 13,
    borderWidth: 2,
    borderColor: colors.inputBorder,
    alignItems: 'center',
    justifyContent: 'center',
  },
  checkOn: {
    borderColor: colors.success,
    backgroundColor: colors.success,
  },
  checkMark: {
    color: colors.white,
    fontWeight: '800',
    fontSize: 14,
  },
  outdated: {
    backgroundColor: colors.yellow,
    borderRadius: radius.card,
    padding: 16,
    gap: 8,
  },
  outdatedTitle: {
    fontSize: 16,
    fontWeight: '800',
    color: colors.warning,
  },
  outdatedBody: {
    fontSize: 14,
    lineHeight: 20,
    color: colors.text,
  },
  usedIn: {
    fontSize: 12,
    lineHeight: 17,
    color: colors.muted,
    fontStyle: 'italic',
  },
  footnote: {
    fontSize: 12,
    lineHeight: 17,
    color: colors.muted,
  },
});
