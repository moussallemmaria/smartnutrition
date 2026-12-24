import { Ionicons } from '@expo/vector-icons';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useMemo, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import {
  generateGroceryList,
  getCurrentGroceryList,
  getGroceryAccess,
  setGroceryItemChecked,
} from '../../api/grocery';
import { getCurrentMealPlan } from '../../api/mealPlan';
import { ScreenShell } from '../../components/ScreenShell';
import { FilterChips, PhotoHero, SoftNote, TopTitle, Footnote } from '../../components/calmPage';
import { IconBadge, PillButton, Ring, TextLink, TextLinks, TONES } from '../../components/modern';
import {
  countConfirmedHomeMeals,
  describeListState,
  describeOutdatedList,
  formatCost,
  formatGrams,
  groupByAisle,
  withItemChecked,
} from '../../lib/groceryUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

const HERO = require('../../../assets/images/food/harvest-vegetable-flatlay.jpg');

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
  const outdated = describeOutdatedList(state.list);
  const needsConfirm = view === 'empty' && (state.confirmedMeals ?? 0) < 1;
  const items = state.list?.items ?? [];
  const groups = useMemo(() => groupByAisle(items), [items]);
  const [aisle, setAisle] = useState('all');

  const title = <TopTitle>Groceries</TopTitle>;

  if (view === 'loading') {
    return (
      <ScreenShell variant="modern" topTitle={title} onBack={back}>
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} />
          <Text style={styles.muted}>Loading your list…</Text>
        </View>
      </ScreenShell>
    );
  }

  if (view === 'error') {
    return (
      <ScreenShell variant="modern" topTitle={title} onBack={back}>
        <SoftNote iconName="alert-circle-outline" tone="blush">
          {state.message?.title || 'Something went wrong.'}
        </SoftNote>
        <PillButton title="Try again" onPress={load} />
      </ScreenShell>
    );
  }

  const checkedCount = items.filter((item) => item.isChecked).length;
  const boughtPercent = items.length ? Math.round((checkedCount / items.length) * 100) : 0;
  const total = formatCost(state.list?.estimatedTotalCost, state.list?.currency);
  const mealCount = state.list?.selectedMealCount ?? 0;
  const shownGroups = groups.filter((group) => aisle === 'all' || group.key === aisle);
  const noticeNote = notice ? (
    <SoftNote iconName="alert-circle-outline" tone={notice.kind === 'danger' ? 'blush' : 'sand'}>
      {notice.title}
    </SoftNote>
  ) : null;

  if (view !== 'ready' || !state.list) {
    const emptyTitle =
      view === 'no-plan' ? 'Make a meal plan first' : view === 'empty-items' ? 'No ingredients found' : 'No list yet';
    const emptyBody =
      view === 'no-plan'
        ? 'Your grocery list is built from the meals you confirm on your plan.'
        : needsConfirm
          ? 'Confirm the meals you will cook on your plan, then come back here.'
          : view === 'empty-items'
            ? 'Your confirmed meals have no ingredients to buy. Confirm other meals, then update the list.'
            : `You have ${state.confirmedMeals} confirmed meal${state.confirmedMeals === 1 ? '' : 's'}. Make your list from them.`;
    return (
      <ScreenShell variant="modern" topTitle={title} onBack={back}>
        <PhotoHero source={HERO} height={150} />
        <View style={styles.emptyCard}>
          <Text style={styles.emptyTitle}>{emptyTitle}</Text>
          <Text style={styles.muted}>{emptyBody}</Text>
        </View>
        {noticeNote}
        {view === 'no-plan' || needsConfirm ? (
          <PillButton title="Open my plan" onPress={() => router.push('/plan')} />
        ) : (
          <>
            <PillButton
              title={view === 'empty-items' ? 'Update list' : 'Make my list'}
              onPress={generate}
              loading={busy}
            />
            <TextLinks>
              <TextLink title="Edit meal choices" onPress={() => router.push('/plan')} />
            </TextLinks>
          </>
        )}
      </ScreenShell>
    );
  }

  return (
    <ScreenShell variant="modern" topTitle={title} onBack={back}>
      <PhotoHero source={HERO} height={130}>
        <View style={styles.heroCard}>
          <Ring percent={boughtPercent} size={52} stroke={6} label={`${boughtPercent}%`} />
          <View>
            <Text style={styles.heroKicker}>This week</Text>
            <Text style={styles.heroBig}>
              {checkedCount} of {items.length} <Text style={styles.heroUnit}>bought</Text>
            </Text>
          </View>
        </View>
      </PhotoHero>

      <Text style={styles.from}>
        From {mealCount} confirmed meal{mealCount === 1 ? '' : 's'}
        {total ? ` · about ${total}` : ''}
      </Text>

      {outdated ? (
        <Pressable accessibilityRole="button" onPress={generate} disabled={busy} style={styles.outdated}>
          <Ionicons name="refresh" size={18} color={TONES.sand.ink} />
          <View style={styles.outdatedText}>
            <Text style={styles.outdatedTitle}>{outdated.title}</Text>
            <Text style={styles.outdatedBody}>{busy ? 'Updating…' : 'Tap to update the list.'}</Text>
          </View>
        </Pressable>
      ) : null}
      {noticeNote}

      {groups.length > 1 ? (
        <FilterChips
          options={[{ value: 'all', label: 'All' }, ...groups.map((group) => ({ value: group.key, label: group.label }))]}
          value={aisle}
          onChange={setAisle}
        />
      ) : null}

      {shownGroups.map((group) => {
        const left = group.items.filter((item) => !item.isChecked).length;
        const ink = TONES[group.tone].ink;
        return (
          <View key={group.key} style={styles.group}>
            <View style={styles.groupHead}>
              <IconBadge iconName={group.iconName} tone={group.tone} size={30} />
              <Text style={styles.groupTitle}>{group.label}</Text>
              <Text style={styles.groupCount}>{left ? `${left} left` : 'All bought'}</Text>
            </View>
            <View style={styles.card}>
              {group.items.map((item, index) => {
                const cost = formatCost(item.estimatedCost, item.currency);
                return (
                  <Pressable
                    key={item.itemId}
                    accessibilityRole="checkbox"
                    accessibilityState={{ checked: item.isChecked }}
                    accessibilityLabel={`${item.name}, ${formatGrams(item.quantityGrams)}`}
                    onPress={() => toggleChecked(item)}
                    style={({ pressed }) => [styles.row, index > 0 && styles.rowLine, pressed && { opacity: 0.7 }]}
                  >
                    <View style={[styles.check, item.isChecked && { backgroundColor: ink, borderColor: ink }]}>
                      {item.isChecked ? <Ionicons name="checkmark" size={15} color={ui.card} /> : null}
                    </View>
                    <View style={styles.rowText}>
                      <Text style={[styles.name, item.isChecked && styles.nameDone]}>{item.name}</Text>
                      <Text style={styles.meta}>
                        {formatGrams(item.quantityGrams)}
                        {item.mealCount > 1 ? ` · ${item.mealCount} meals` : ''}
                      </Text>
                    </View>
                    {cost ? <Text style={styles.cost}>{cost}</Text> : null}
                  </Pressable>
                );
              })}
            </View>
          </View>
        );
      })}

      {(state.list.notes ?? []).map((note) => (
        <Footnote key={note}>{note}</Footnote>
      ))}

      <TextLinks>
        {outdated ? null : <TextLink title={busy ? 'Updating…' : 'Update list'} icon="refresh" onPress={generate} disabled={busy} />}
        <TextLink title="Edit meal choices" onPress={() => router.push('/plan')} />
      </TextLinks>
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  center: { paddingVertical: 80, alignItems: 'center', gap: 12 },
  muted: { fontFamily: font.regular, fontSize: 14, lineHeight: 20, color: ui.muted },
  emptyCard: { backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, padding: 16, gap: 6 },
  emptyTitle: { fontFamily: font.bold, fontSize: 17, color: ui.ink },
  heroCard: {
    position: 'absolute',
    left: 12,
    bottom: 12,
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
    backgroundColor: ui.card,
    borderRadius: 18,
    paddingVertical: 8,
    paddingLeft: 8,
    paddingRight: 16,
  },
  heroKicker: { fontFamily: font.medium, fontSize: 12, color: ui.sageInk },
  heroBig: { fontFamily: font.heavy, fontSize: 22, color: ui.ink },
  heroUnit: { fontFamily: font.regular, fontSize: 14, color: ui.inkSoft },
  from: { fontFamily: font.regular, fontSize: 13, color: ui.muted, marginTop: -4 },
  outdated: { flexDirection: 'row', alignItems: 'center', gap: 10, backgroundColor: ui.sand, borderRadius: 18, padding: 12 },
  outdatedText: { flex: 1, gap: 1 },
  outdatedTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  outdatedBody: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  group: { gap: 8 },
  groupHead: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  groupTitle: { flex: 1, fontFamily: font.bold, fontSize: 16, color: ui.ink },
  groupCount: { fontFamily: font.medium, fontSize: 12, color: ui.muted },
  card: { backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, paddingHorizontal: 14 },
  row: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 11 },
  rowLine: { borderTopWidth: 1, borderTopColor: ui.line },
  check: {
    width: 26,
    height: 26,
    borderRadius: 13,
    borderWidth: 1.5,
    borderColor: ui.lineStrong,
    alignItems: 'center',
    justifyContent: 'center',
  },
  rowText: { flex: 1 },
  name: { fontFamily: font.semibold, fontSize: 15, color: ui.ink },
  nameDone: { textDecorationLine: 'line-through', color: ui.faint },
  meta: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  cost: { fontFamily: font.semibold, fontSize: 13, color: ui.inkSoft },
});
