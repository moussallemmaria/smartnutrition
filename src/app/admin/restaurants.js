import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import { ActivityIndicator, Alert, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import { changeAdminRestaurant, listAdminRestaurants } from '../../api/adminRestaurants';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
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
import { colors, radius } from '../../theme';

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
    <View style={styles.card}>
      <Text style={styles.name}>{form.mode === ACTIONS.create ? 'New restaurant' : `Edit ${form.restaurant?.name || 'restaurant'}`}</Text>
      <Field label="Restaurant name" value={form.name} onChangeText={edit('name')} maxLength={RESTAURANT_LIMITS.nameMax} error={form.errors.name} />
      <Field label="Location (optional)" value={form.location} onChangeText={edit('location')} error={form.errors.location} />
      {form.mode === ACTIONS.update && form.restaurant?.externalReference ? (
        <Text style={styles.note}>Import reference {form.restaurant.externalReference} is set by the catalog import and cannot be edited.</Text>
      ) : null}
      <PrimaryButton
        title={form.mode === ACTIONS.create ? 'Create restaurant' : 'Save changes'}
        onPress={() => perform(form.mode, form.restaurant, { name: form.name, location: form.location })}
        loading={busy}
        disabled={busy}
        showArrow={false}
      />
      <GhostButton title="Cancel" onPress={() => setForm(CLOSED_FORM)} disabled={busy} />
    </View>
  ) : null;

  return (
    <ScreenShell title="Restaurants" onBack={back}>
      <Text style={styles.lead}>Every restaurant in the catalog. Retired restaurants are kept with their dishes and history, but their dishes are no longer offered.</Text>
      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}

      {form.mode === ACTIONS.create ? formCard : !forbidden && !form.mode ? <GhostButton title="Create restaurant" onPress={openCreate} /> : null}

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
      <GhostButton title="Search" onPress={search} disabled={data.loading} />
      <Chips label="Catalog status filter" options={STATUS_FILTERS} selected={query.status} onSelect={chooseStatus} />

      {forbidden ? <MessageBox kind="warning" title={RESTAURANT_MESSAGES.forbidden} /> : null}
      {data.loading && !list ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading restaurants" /> : null}
      {data.error && !forbidden ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={data.error.title || RESTAURANT_MESSAGES.listFailed} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}
      {list ? <Text style={styles.subhead}>{restaurantPageLabel(list)}</Text> : null}
      {list && list.items.length === 0 ? <Text style={styles.empty}>{emptyRestaurantMessage(query)}</Text> : null}

      {list?.items.map((restaurant) => (
        <View key={restaurant.restaurantId} style={styles.card}>
          <View style={styles.nameRow}>
            <Text style={styles.name}>{restaurant.name}</Text>
            <Text style={[styles.tag, styles[`tag_${restaurantTone(restaurant)}`]]}>{restaurant.catalogStatus}</Text>
          </View>
          {restaurantRows(restaurant).map(([label, value]) => (
            <View key={label} style={styles.line} accessible accessibilityLabel={`${label}: ${value}`}>
              <Text style={styles.lineLabel}>{label}</Text>
              <Text style={styles.lineValue}>{value}</Text>
            </View>
          ))}
          {form.mode === ACTIONS.update && form.restaurant?.restaurantId === restaurant.restaurantId ? formCard : (
            <View style={styles.actions}>
              {restaurantActions(restaurant).map((action) => (
                <GhostButton
                  key={action}
                  title={ACTION_LABELS[action]}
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
          <GhostButton title="Previous page" onPress={() => goToPage(list.page - 1)} disabled={!list.hasPrevious || data.loading} />
          <GhostButton title="Next page" onPress={() => goToPage(list.page + 1)} disabled={!list.hasNext || data.loading} />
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
            <Text style={[styles.chipText, on ? styles.chipTextSelected : null]}>{option.label}</Text>
          </Pressable>
        );
      })}
    </View>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 8 },
  note: { fontSize: 13, lineHeight: 18, color: colors.muted },
  subhead: { fontSize: 13, fontWeight: '700', color: colors.muted, marginTop: 4 },
  empty: { fontSize: 14, lineHeight: 20, color: colors.muted, marginVertical: 8 },
  card: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.input, padding: 12, gap: 6, marginVertical: 4, backgroundColor: colors.white },
  nameRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8, flexWrap: 'wrap' },
  name: { flexShrink: 1, fontSize: 15, fontWeight: '700', color: colors.text },
  tag: { fontSize: 12, fontWeight: '700', color: colors.text, borderRadius: radius.pill, paddingHorizontal: 8, paddingVertical: 2, overflow: 'hidden' },
  tag_success: { backgroundColor: colors.green },
  tag_failed: { backgroundColor: colors.yellow, color: colors.warning },
  line: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'baseline', gap: 12 },
  lineLabel: { flexShrink: 0, fontSize: 14, color: colors.text },
  lineValue: { flexShrink: 1, fontSize: 14, fontWeight: '700', color: colors.text, textAlign: 'right' },
  actions: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  pager: { flexDirection: 'row', justifyContent: 'space-between', gap: 8, marginTop: 8 },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginVertical: 6 },
  chip: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.card, paddingHorizontal: 12, paddingVertical: 8, backgroundColor: colors.white },
  chipSelected: { borderColor: colors.focus, backgroundColor: colors.green },
  chipText: { fontSize: 14, color: colors.text },
  chipTextSelected: { fontWeight: '600' },
});
