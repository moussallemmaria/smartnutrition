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
import { FilterChips, SoftNote, TopTitle, Footnote } from '../../components/calmPage';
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
        <GroceryHero title="Your grocery list" subtitle="Built from the meals you cook at home" />
        <View style={styles.emptyCard}>
          <View style={styles.emptyIcon}>
            <Ionicons
              name={view === 'no-plan' ? 'calendar-outline' : needsConfirm ? 'checkmark-done-outline' : view === 'empty-items' ? 'leaf-outline' : 'basket-outline'}
              size={26}
              color={ui.sageInk}
            />
          </View>
          <Text style={styles.emptyTitle}>{emptyTitle}</Text>
          <Text style={[styles.muted, styles.centerText]}>{emptyBody}</Text>
          <View style={styles.steps}>
            {GROCERY_STEPS.map((step, index) => (
              <View key={step.text} style={styles.step}>
                <View style={[styles.stepIcon, { backgroundColor: TONES[step.tone].bg }]}>
                  <Ionicons name={step.icon} size={15} color={TONES[step.tone].ink} />
                </View>
                <Text style={styles.stepText}>
                  <Text style={styles.stepNumber}>{index + 1}. </Text>
                  {step.text}
                </Text>
              </View>
            ))}
          </View>
        </View>
        {noticeNote}
        {view === 'no-plan' || needsConfirm ? (
          <MainButton title="Open my plan" icon="restaurant-outline" onPress={() => router.push('/plan')} />
        ) : (
          <>
            <MainButton
              title={view === 'empty-items' ? 'Update list' : 'Make my list'}
              icon="sparkles-outline"
              onPress={generate}
              loading={busy}
            />
            <Pressable
              accessibilityRole="button"
              onPress={() => router.push('/plan')}
              style={({ pressed }) => [styles.secondary, pressed && styles.pressed]}
            >
              <Ionicons name="create-outline" size={17} color={ui.sageInk} />
              <Text style={styles.secondaryText}>Edit meal choices</Text>
            </Pressable>
          </>
        )}
      </ScreenShell>
    );
  }

  return (
    <ScreenShell variant="modern" topTitle={title} onBack={back}>
      <GroceryHero>
        <View style={styles.heroCard}>
          <Ring percent={boughtPercent} size={56} stroke={6} label={`${boughtPercent}%`} />
          <View>
            <Text style={styles.heroKicker}>This week</Text>
            <Text style={styles.heroBig}>
              {checkedCount} of {items.length} <Text style={styles.heroUnit}>bought</Text>
            </Text>
          </View>
        </View>
      </GroceryHero>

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

// How the list is made (the existing flow, not data).
const GROCERY_STEPS = [
  { icon: 'checkmark-circle-outline', tone: 'sage', text: 'Confirm the meals you will cook on your plan' },
  { icon: 'list-outline', tone: 'sand', text: 'Make your list from those meals' },
  { icon: 'cart-outline', tone: 'blush', text: 'Tick items off as you shop' },
];

// Pastel banner: layered soft shapes and a basket mark; children sit on top (e.g. the bought ring).
function GroceryHero({ title, subtitle, children }) {
  return (
    <View style={styles.hero}>
      <View style={[styles.blob, styles.blobMint]} />
      <View style={[styles.blob, styles.blobBlush]} />
      <View style={[styles.blob, styles.blobCream]} />
      <View style={[styles.floatIcon, { right: 104, top: 16 }]}>
        <Ionicons name="leaf" size={13} color={ui.sageInk} />
      </View>
      <View style={[styles.floatIcon, { right: 22, bottom: 16 }]}>
        <Ionicons name="nutrition" size={13} color={TONES.blush.ink} />
      </View>
      <View style={styles.heroMark}>
        <Ionicons name="basket" size={30} color={ui.sageInk} />
      </View>
      {title ? (
        <View style={styles.heroText}>
          <Text style={styles.heroTitle}>{title}</Text>
          {subtitle ? <Text style={styles.heroSubtitle}>{subtitle}</Text> : null}
        </View>
      ) : null}
      {children}
    </View>
  );
}

function MainButton({ title, icon, onPress, loading = false }) {
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ busy: loading, disabled: loading }}
      disabled={loading}
      onPress={onPress}
      style={({ pressed }) => [styles.main, (pressed || loading) && styles.pressed]}
    >
      {loading ? <ActivityIndicator color={ui.card} /> : <Ionicons name={icon} size={18} color={ui.card} />}
      <Text style={styles.mainText}>{title}</Text>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  hero: { minHeight: 150, borderRadius: 26, backgroundColor: ui.sage, overflow: 'hidden', justifyContent: 'flex-end', padding: 16 },
  blob: { position: 'absolute', borderRadius: 999 },
  blobMint: { width: 190, height: 190, right: -50, top: -70, backgroundColor: '#E6F2E8' },
  blobBlush: { width: 110, height: 110, right: 70, bottom: -60, backgroundColor: ui.blush },
  blobCream: { width: 80, height: 80, left: -24, top: -26, backgroundColor: ui.sand, opacity: 0.9 },
  floatIcon: { position: 'absolute', width: 26, height: 26, borderRadius: 13, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.card },
  heroMark: {
    position: 'absolute',
    right: 30,
    top: 30,
    width: 64,
    height: 64,
    borderRadius: 32,
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: ui.card,
    shadowColor: ui.ink,
    shadowOpacity: 0.08,
    shadowRadius: 10,
    shadowOffset: { width: 0, height: 4 },
    elevation: 2,
  },
  heroText: { maxWidth: '65%', gap: 2 },
  heroTitle: { fontFamily: font.bold, fontSize: 21, color: ui.ink, letterSpacing: -0.3 },
  heroSubtitle: { fontFamily: font.regular, fontSize: 13, color: ui.inkSoft },
  centerText: { textAlign: 'center' },
  emptyIcon: { width: 58, height: 58, borderRadius: 29, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.sage, marginBottom: 4 },
  steps: { alignSelf: 'stretch', gap: 8, marginTop: 8, paddingTop: 12, borderTopWidth: 1, borderTopColor: ui.line },
  step: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  stepIcon: { width: 30, height: 30, borderRadius: 15, alignItems: 'center', justifyContent: 'center' },
  stepText: { flex: 1, fontFamily: font.regular, fontSize: 13, lineHeight: 18, color: ui.inkSoft },
  stepNumber: { fontFamily: font.semibold, color: ui.ink },
  main: {
    minHeight: 54,
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'center',
    gap: 8,
    borderRadius: 999,
    backgroundColor: ui.sageInk,
    shadowColor: ui.sageInk,
    shadowOpacity: 0.25,
    shadowRadius: 10,
    shadowOffset: { width: 0, height: 5 },
    elevation: 3,
  },
  mainText: { fontFamily: font.semibold, fontSize: 16, color: ui.card },
  secondary: { minHeight: 48, flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 8, borderRadius: 999, backgroundColor: ui.sage },
  secondaryText: { fontFamily: font.semibold, fontSize: 15, color: ui.sageInk },
  pressed: { opacity: 0.85 },
  center: { paddingVertical: 80, alignItems: 'center', gap: 12 },
  muted: { fontFamily: font.regular, fontSize: 14, lineHeight: 20, color: ui.muted },
  emptyCard: { alignItems: 'center', backgroundColor: ui.card, borderRadius: 24, borderWidth: 1, borderColor: ui.line, padding: 18, gap: 6, shadowColor: ui.ink, shadowOpacity: 0.05, shadowRadius: 10, shadowOffset: { width: 0, height: 3 }, elevation: 1 },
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
