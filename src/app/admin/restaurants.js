import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Alert, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import { changeAdminRestaurant, listAdminRestaurants } from '../../api/adminRestaurants';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox } from '../../components/ui';
import { TONES } from '../../components/modern';
import {
  ACTIONS,
  ACTION_LABELS,
  RESTAURANT_LIMITS,
  RESTAURANT_MESSAGES,
  STATUS_FILTERS,
  createRestaurantRunner,
  emptyRestaurantMessage,
  restaurantActions,
  restaurantPageLabel,
  restaurantRows,
  restaurantTone,
} from '../../lib/adminRestaurantsUi';
import { LIMITS, validateSearch } from '../../lib/adminUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

const ACTION_LOOKS = {
  update: { tone: 'white', iconName: 'create-outline' },
  retire: { tone: 'blush', iconName: 'archive-outline' },
  reactivate: { tone: 'sage', iconName: 'refresh-outline' },
};

// A compact pastel pill button for this screen (sage = primary, white = secondary).
function Pill({ title, iconName, tone = 'white', onPress, disabled = false, loading = false, iconAfter = false }) {
  const look = TONES[tone] ?? TONES.white;
  const off = disabled || loading;
  const icon = iconName ? <Ionicons name={iconName} size={15} color={look.ink} /> : null;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={title}
      accessibilityState={{ disabled: off, busy: loading }}
      onPress={onPress}
      disabled={off}
      style={({ pressed }) => [
        styles.pill,
        { backgroundColor: look.bg },
        tone === 'white' ? styles.pillOutline : null,
        off && styles.pillOff,
        pressed && { opacity: 0.85 },
      ]}
    >
      {loading ? <ActivityIndicator size="small" color={look.ink} /> : iconAfter ? null : icon}
      <Text style={[styles.pillText, { color: look.ink }]}>{title}</Text>
      {!loading && iconAfter ? icon : null}
    </Pressable>
  );
}

/** Asks before retiring or reactivating; resolves true only when confirmed (as on the Users and Clinics screens). */
function confirmAction({ title, body, confirm }) {
  if (Platform.OS === 'web') {
    return Promise.resolve(typeof window !== 'undefined' && window.confirm(body));
  }
  return new Promise((resolve) => {
    Alert.alert(title, body, [
      { text: 'Go back', style: 'cancel', onPress: () => resolve(false) },
      { text: confirm, style: 'destructive', onPress: () => resolve(true) },
    ], { cancelable: true, onDismiss: () => resolve(false) });
  });
}

const CLOSED_FORM = { mode: null, restaurant: null, name: '', location: '', errors: {} };

// FR-077 Part 9E: the System Administrator restaurant directory (search by name or location, Active/Retired filter,
// paged), Create restaurant (name and optional location), Edit an active restaurant's name and location, and Retire /
// Reactivate after a confirmation. Restaurants are never deleted; the import reference is shown, never edited. The
// server accepts only the stored Admin role and audits every change.
export default function AdminRestaurantsScreen() {
  const [draft, setDraft] = useState('');
  const [query, setQuery] = useState({ search: '', status: null, page: 1 });
  const [searchError, setSearchError] = useState(null);
  const [data, setData] = useState({ loading: true, value: null, error: null });
  const [form, setForm] = useState(CLOSED_FORM);
  const [message, setMessage] = useState(null);
  const [busy, setBusy] = useState(false);
  const generation = useRef(0);
  const loadRef = useRef(null);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    const run = ++generation.current;
    setData((current) => ({ ...current, loading: true, error: null }));
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    const result = await listAdminRestaurants(session.accessToken, { ...query, pageSize: LIMITS.pageSize });
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await expired();
      return;
    }
    setData({ loading: false, value: result.ok ? result.value : null, error: result.ok ? null : result });
  }, [query, expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );
  useEffect(() => {
    loadRef.current = load;
  }, [load]);

  const runner = useRef(null);
  if (!runner.current) {
    runner.current = createRestaurantRunner({
      confirm: confirmAction,
      submit: async (action, restaurant, body) => {
        const session = await loadSession();
        if (!session) return { status: 401, body: null, networkError: null };
        return changeAdminRestaurant(session.accessToken, action, restaurant?.restaurantId, body);
      },
      refresh: () => loadRef.current?.(),
      onBusyChange: setBusy,
    });
  }

  const perform = async (action, restaurant, values) => {
    setMessage(null);
    const result = await runner.current.run(action, restaurant, values);
    if (result.status === 'invalid') {
      setForm((current) => ({ ...current, errors: result.errors || {} }));
      return;
    }
    if (result.status !== 'done') return;
    const { outcome } = result;
    if (outcome.unauthorized) {
      await expired();
      return;
    }
    setMessage({ kind: outcome.kind, title: outcome.title });
    if (outcome.ok || outcome.notFound || outcome.conflict) setForm(CLOSED_FORM);
    else if (outcome.errors) setForm((current) => ({ ...current, errors: outcome.errors }));
  };

  const openCreate = () => {
    setMessage(null);
    setForm({ ...CLOSED_FORM, mode: ACTIONS.create });
  };
  const openEdit = (restaurant) => {
    setMessage(null);
    setForm({ mode: ACTIONS.update, restaurant, name: restaurant.name, location: restaurant.location || '', errors: {} });
  };
  const onAction = (action, restaurant) => (action === ACTIONS.update ? openEdit(restaurant) : perform(action, restaurant));

  const search = () => {
    const checked = validateSearch(draft);
    if (!checked.ok) {
      setSearchError(checked.error);
      return;
    }
    setSearchError(null);
    setQuery((current) => ({ ...current, search: checked.value, page: 1 }));
  };

  const edit = (key) => (value) => setForm((current) => ({ ...current, [key]: value, errors: { ...current.errors, [key]: undefined } }));
  const chooseStatus = (status) => setQuery((current) => ({ ...current, status, page: 1 }));
  const goToPage = (page) => setQuery((current) => ({ ...current, page }));
  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const list = data.value;
  const forbidden = data.error?.forbidden;

  const formCard = form.mode ? (
    <View style={[styles.formPanel, form.mode === ACTIONS.create ? null : styles.formInline]}>
      <View style={styles.panelHead}>
        <View style={styles.panelIcon}>
          <Ionicons name={form.mode === ACTIONS.create ? 'add' : 'create-outline'} size={18} color={TONES.sage.ink} />
        </View>
        <Text style={styles.panelTitle}>{form.mode === ACTIONS.create ? 'New restaurant' : `Edit ${form.restaurant?.name || 'restaurant'}`}</Text>
      </View>
      <Field label="Restaurant name" value={form.name} onChangeText={edit('name')} maxLength={RESTAURANT_LIMITS.nameMax} error={form.errors.name} />
      <Field label="Location (optional)" value={form.location} onChangeText={edit('location')} error={form.errors.location} />
      {form.mode === ACTIONS.update && form.restaurant?.externalReference ? (
        <Text style={styles.note}>Import reference {form.restaurant.externalReference} is set by the catalog import and cannot be edited.</Text>
      ) : null}
      <View style={styles.actionRow}>
        <Pill title="Cancel" onPress={() => setForm(CLOSED_FORM)} disabled={busy} />
        <Pill
          title={form.mode === ACTIONS.create ? 'Create restaurant' : 'Save changes'}
          iconName="checkmark"
          tone="sage"
          onPress={() => perform(form.mode, form.restaurant, { name: form.name, location: form.location })}
          loading={busy}
          disabled={busy}
        />
      </View>
    </View>
  ) : null;

  return (
    <ScreenShell title="Restaurants" onBack={back}>
      <View style={styles.hero}>
        <View style={styles.heroShape} />
        <View style={styles.heroIcon}>
          <Ionicons name="restaurant" size={22} color={TONES.sand.ink} />
        </View>
        <View style={{ flex: 1, gap: 2 }}>
          <Text style={styles.heroEyebrow}>RESTAURANT CATALOG</Text>
          <Text style={styles.lead}>Every restaurant in the catalog. Retired restaurants are kept with their dishes and history, but their dishes are no longer offered.</Text>
        </View>
        {list ? (
          <View style={styles.heroCount} accessible accessibilityLabel={`${list.totalCount} restaurants`}>
            <Text style={styles.heroCountValue}>{Number(list.totalCount ?? 0).toLocaleString()}</Text>
            <Text style={styles.heroCountLabel}>{query.search || query.status ? 'matching' : 'total'}</Text>
          </View>
        ) : null}
      </View>
      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}

      {form.mode === ACTIONS.create ? formCard : !forbidden && !form.mode ? (
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Create restaurant"
          onPress={openCreate}
          style={({ pressed }) => [styles.createTile, pressed && { opacity: 0.85 }]}
        >
          <View style={styles.panelIcon}>
            <Ionicons name="add" size={18} color={TONES.sage.ink} />
          </View>
          <View style={{ flex: 1 }}>
            <Text style={styles.panelTitle}>Create restaurant</Text>
            <Text style={styles.note}>Add a restaurant to the catalog.</Text>
          </View>
          <Ionicons name="chevron-forward" size={18} color={TONES.sage.ink} />
        </Pressable>
      ) : null}

      <View style={styles.toolbar}>
        <Field
          label="Search by name or location"
          value={draft}
          onChangeText={(value) => { setDraft(value); setSearchError(null); }}
          onSubmitEditing={search}
          returnKeyType="search"
          autoCorrect={false}
          maxLength={LIMITS.searchMax}
          error={searchError}
        />
        <View style={styles.toolbarRow}>
          <Chips label="Catalog status filter" options={STATUS_FILTERS} selected={query.status} onSelect={chooseStatus} />
          <Pill title="Search" iconName="search-outline" tone="mist" onPress={search} disabled={data.loading} />
        </View>
      </View>

      {forbidden ? <MessageBox kind="warning" title={RESTAURANT_MESSAGES.forbidden} /> : null}
      {data.loading && !list ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading restaurants" /> : null}
      {data.error && !forbidden ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={data.error.title || RESTAURANT_MESSAGES.listFailed} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}
      {list ? <Text style={styles.subhead}>{restaurantPageLabel(list)}</Text> : null}
      {list && list.items.length === 0 ? (
        <View style={styles.emptyCard}>
          <Ionicons name="restaurant-outline" size={20} color={TONES.sand.ink} />
          <Text style={styles.empty}>{emptyRestaurantMessage(query)}</Text>
        </View>
      ) : null}

      {list?.items.map((restaurant) => (
        <View key={restaurant.restaurantId} style={styles.card}>
          {(() => {
            const retired = restaurantTone(restaurant) === 'failed';
            const look = retired ? TONES.blush : TONES.sage;
            const rows = restaurantRows(restaurant);
            const value = (label) => rows.find(([key]) => key === label)?.[1];
            const extra = rows.filter(([label]) => !['Location', 'Status', 'Dishes', 'Retired on'].includes(label));
            return (
              <>
                <View style={styles.nameRow}>
                  <View style={[styles.cardIcon, { backgroundColor: retired ? ui.page : ui.sand }]}>
                    <Ionicons name="restaurant-outline" size={19} color={retired ? ui.muted : TONES.sand.ink} />
                  </View>
                  <View style={{ flex: 1, minWidth: 0, gap: 2 }}>
                    <Text style={[styles.name, retired ? styles.nameRetired : null]}>{restaurant.name}</Text>
                    <View style={styles.locationRow} accessible accessibilityLabel={`Location: ${value('Location')}`}>
                      <Ionicons name="location-outline" size={12} color={ui.muted} />
                      <Text style={styles.location}>{value('Location')}</Text>
                    </View>
                  </View>
                  <Text style={[styles.tag, { backgroundColor: look.bg, color: look.ink }]} accessibilityLabel={`Status: ${value('Status')}`}>
                    {value('Status')}
                  </Text>
                </View>
                <View style={styles.stats}>
                  <View style={styles.stat} accessible accessibilityLabel={`Dishes: ${value('Dishes')}`}>
                    <Ionicons name="fast-food-outline" size={14} color={TONES.lavender.ink} />
                    <Text style={styles.statValue}>{value('Dishes')}</Text>
                    <Text style={styles.statLabel}>{value('Dishes') === '1' ? 'dish' : 'dishes'}</Text>
                  </View>
                  {value('Retired on') ? (
                    <View style={[styles.stat, { backgroundColor: ui.blush }]} accessible accessibilityLabel={`Retired on: ${value('Retired on')}`}>
                      <Ionicons name="archive-outline" size={14} color={TONES.blush.ink} />
                      <Text style={[styles.statLabel, { color: TONES.blush.ink }]}>Retired {value('Retired on')}</Text>
                    </View>
                  ) : null}
                </View>
                {extra.map(([label, text]) => (
                  <Text key={label} style={styles.note} accessible accessibilityLabel={`${label}: ${text}`}>
                    {label}: {text}
                  </Text>
                ))}
              </>
            );
          })()}
          {form.mode === ACTIONS.update && form.restaurant?.restaurantId === restaurant.restaurantId ? formCard : (
            <View style={styles.actions}>
              {restaurantActions(restaurant).map((action) => (
                <Pill
                  key={action}
                  title={ACTION_LABELS[action]}
                  iconName={ACTION_LOOKS[action]?.iconName}
                  tone={ACTION_LOOKS[action]?.tone}
                  onPress={() => onAction(action, restaurant)}
                  disabled={busy || data.loading || Boolean(form.mode)}
                />
              ))}
            </View>
          )}
        </View>
      ))}

      {list && (list.hasPrevious || list.hasNext) ? (
        <View style={styles.pager}>
          <Pill title="Previous page" iconName="chevron-back" onPress={() => goToPage(list.page - 1)} disabled={!list.hasPrevious || data.loading} />
          <Text style={styles.pageNumber}>Page {list.page}</Text>
          <Pill title="Next page" iconName="chevron-forward" iconAfter onPress={() => goToPage(list.page + 1)} disabled={!list.hasNext || data.loading} />
        </View>
      ) : null}
    </ScreenShell>
  );
}

function Chips({ label, options, selected, onSelect }) {
  return (
    <View style={styles.chips} accessibilityRole="radiogroup" accessibilityLabel={label}>
      {options.map((option) => {
        const on = option.value === selected;
        return (
          <Pressable
            key={option.label}
            accessibilityRole="radio"
            accessibilityState={{ selected: on }}
            onPress={() => onSelect(option.value)}
            style={[styles.chip, on ? styles.chipSelected : null]}
          >
            {on ? <Ionicons name="checkmark" size={13} color={TONES.lavender.ink} /> : null}
            <Text style={[styles.chipText, on ? styles.chipTextSelected : null]}>{option.label}</Text>
          </Pressable>
        );
      })}
    </View>
  );
}

const styles = StyleSheet.create({
  hero: { flexDirection: 'row', alignItems: 'center', gap: 12, padding: 16, borderRadius: 24, backgroundColor: ui.sand, overflow: 'hidden' },
  heroShape: { position: 'absolute', right: -40, top: -50, width: 160, height: 160, borderRadius: 80, backgroundColor: 'rgba(255,255,255,0.45)' },
  heroIcon: { width: 44, height: 44, borderRadius: 15, backgroundColor: 'rgba(255,255,255,0.8)', alignItems: 'center', justifyContent: 'center' },
  heroEyebrow: { fontFamily: font.bold, fontSize: 10, letterSpacing: 0.8, color: TONES.sand.ink },
  lead: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.ink },
  heroCount: { alignItems: 'center', minWidth: 60, paddingVertical: 8, paddingHorizontal: 10, borderRadius: 18, backgroundColor: ui.card },
  heroCountValue: { fontFamily: font.bold, fontSize: 22, color: TONES.sand.ink, letterSpacing: -0.5 },
  heroCountLabel: { fontFamily: font.medium, fontSize: 10, color: ui.muted },
  createTile: { flexDirection: 'row', alignItems: 'center', gap: 12, padding: 14, borderRadius: 20, borderWidth: 1, borderColor: ui.sage, backgroundColor: '#F6FAF3' },
  formPanel: { gap: 10, padding: 14, borderRadius: 20, borderWidth: 1, borderColor: ui.sage, backgroundColor: '#F6FAF3' },
  formInline: { padding: 12, borderRadius: 16 },
  panelHead: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  panelIcon: { width: 34, height: 34, borderRadius: 12, backgroundColor: ui.sage, alignItems: 'center', justifyContent: 'center' },
  panelTitle: { flex: 1, fontFamily: font.bold, fontSize: 15, color: ui.ink },
  actionRow: { flexDirection: 'row', justifyContent: 'flex-end', flexWrap: 'wrap', gap: 8 },
  pill: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 6, minHeight: 38, paddingHorizontal: 14, borderRadius: 999 },
  pillOutline: { borderWidth: 1, borderColor: ui.lineStrong },
  pillOff: { opacity: 0.4 },
  pillText: { fontFamily: font.semibold, fontSize: 13 },
  toolbar: { gap: 8, padding: 14, borderRadius: 20, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  toolbarRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap', gap: 8 },
  note: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  subhead: { fontFamily: font.semibold, fontSize: 12, color: ui.muted, paddingHorizontal: 2 },
  emptyCard: { alignItems: 'center', gap: 8, padding: 20, borderRadius: 20, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  empty: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted, textAlign: 'center' },
  card: { gap: 12, padding: 14, borderRadius: 22, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  nameRow: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  cardIcon: { width: 44, height: 44, borderRadius: 15, alignItems: 'center', justifyContent: 'center' },
  name: { fontFamily: font.bold, fontSize: 15, color: ui.ink, letterSpacing: -0.2 },
  nameRetired: { color: ui.inkSoft },
  locationRow: { flexDirection: 'row', alignItems: 'center', gap: 4 },
  location: { flex: 1, fontFamily: font.regular, fontSize: 12, color: ui.muted },
  tag: { alignSelf: 'flex-start', fontFamily: font.semibold, fontSize: 11, borderRadius: 999, paddingHorizontal: 9, paddingVertical: 3, overflow: 'hidden' },
  stats: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  stat: { flexDirection: 'row', alignItems: 'center', gap: 5, paddingVertical: 6, paddingHorizontal: 10, borderRadius: 12, backgroundColor: ui.lavender },
  statValue: { fontFamily: font.bold, fontSize: 13, color: TONES.lavender.ink },
  statLabel: { fontFamily: font.medium, fontSize: 12, color: TONES.lavender.ink },
  actions: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, paddingTop: 10, borderTopWidth: 1, borderTopColor: ui.line },
  pager: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8, marginTop: 4 },
  pageNumber: { fontFamily: font.semibold, fontSize: 13, color: ui.inkSoft },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 6, flexShrink: 1 },
  chip: { flexDirection: 'row', alignItems: 'center', gap: 4, paddingHorizontal: 12, paddingVertical: 7, borderRadius: 999, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.page },
  chipSelected: { borderColor: TONES.lavender.ink, backgroundColor: ui.lavender },
  chipText: { fontFamily: font.medium, fontSize: 12, color: ui.inkSoft },
  chipTextSelected: { fontFamily: font.semibold, color: TONES.lavender.ink },
});
