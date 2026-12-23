import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import { ActivityIndicator, Alert, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import { changeAdminDish, listAdminDishes } from '../../api/adminDishes';
import { listAdminRestaurants } from '../../api/adminRestaurants';
import { getProfileOptions } from '../../api/profile';
import { ScreenShell } from '../../components/ScreenShell';
import { ChoiceChips, FieldError, FieldLabel } from '../../components/form';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  ACTIONS,
  ACTION_LABELS,
  DISH_LIMITS,
  DISH_MESSAGES,
  NUTRIENTS,
  STATUS_FILTERS,
  allergenChoices,
  createDishRunner,
  dishActions,
  dishFormValues,
  dishPageLabel,
  dishRows,
  dishTone,
  emptyDishMessage,
} from '../../lib/adminDishesUi';
import { LIMITS, validateSearch } from '../../lib/adminUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

/** Asks before retiring or reactivating; resolves true only when confirmed (as on the Restaurants screen). */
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

const CLOSED_FORM = { mode: null, dish: null, values: null, errors: {} };

// FR-077 Part 9E: the System Administrator restaurant dish directory (search by dish name, restaurant and
// Active/Retired filters, paged), Create dish under an active restaurant, Edit an active dish's nutrition, price,
// currency and allergens, and Retire / Reactivate after a confirmation. A dish's name and restaurant never change;
// dishes are never deleted. The server accepts only the stored Admin role and audits every change.
export default function AdminDishesScreen() {
  const [draft, setDraft] = useState('');
  const [query, setQuery] = useState({ search: '', restaurant: null, status: null, page: 1 });
  const [searchError, setSearchError] = useState(null);
  const [filterPicker, setFilterPicker] = useState(false);
  const [data, setData] = useState({ loading: true, value: null, error: null });
  const [allergens, setAllergens] = useState({ loading: true, choices: null, error: null });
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
    const result = await listAdminDishes(session.accessToken, {
      search: query.search,
      restaurantId: query.restaurant?.restaurantId,
      status: query.status,
      page: query.page,
      pageSize: LIMITS.pageSize,
    });
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await expired();
      return;
    }
    setData({ loading: false, value: result.ok ? result.value : null, error: result.ok ? null : result });
  }, [query, expired]);

  const loadAllergens = useCallback(async () => {
    setAllergens({ loading: true, choices: null, error: null });
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    const result = await getProfileOptions(session.accessToken);
    if (result.unauthorized || result.status === 401) {
      await expired();
      return;
    }
    setAllergens(result.ok ? { loading: false, choices: allergenChoices(result.options), error: null } : { loading: false, choices: null, error: DISH_MESSAGES.allergensFailed });
  }, [expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );
  useEffect(() => {
    loadRef.current = load;
  }, [load]);
  useEffect(() => {
    loadAllergens();
  }, [loadAllergens]);

  const runner = useRef(null);
  if (!runner.current) {
    runner.current = createDishRunner({
      confirm: confirmAction,
      submit: async (action, dish, body) => {
        const session = await loadSession();
        if (!session) return { status: 401, body: null, networkError: null };
        return changeAdminDish(session.accessToken, action, dish?.dishId, body);
      },
      refresh: () => loadRef.current?.(),
      onBusyChange: setBusy,
    });
  }

  const perform = async (action, dish, values) => {
    setMessage(null);
    const result = await runner.current.run(action, dish, values);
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
    const values = dishFormValues(null);
    // Start under the filtered restaurant when it is active; otherwise the administrator chooses one.
    if (query.restaurant?.catalogStatus === 'Active') values.restaurant = query.restaurant;
    setForm({ mode: ACTIONS.create, dish: null, values, errors: {} });
  };
  const openEdit = (dish) => {
    setMessage(null);
    setForm({ mode: ACTIONS.update, dish, values: dishFormValues(dish), errors: {} });
  };
  const onAction = (action, dish) => (action === ACTIONS.update ? openEdit(dish) : perform(action, dish));

  const search = () => {
    const checked = validateSearch(draft);
    if (!checked.ok) {
      setSearchError(checked.error);
      return;
    }
    setSearchError(null);
    setQuery((current) => ({ ...current, search: checked.value, page: 1 }));
  };

  const set = (key) => (value) => setForm((current) => ({ ...current, values: { ...current.values, [key]: value }, errors: { ...current.errors, [key]: undefined } }));
  const chooseStatus = (status) => setQuery((current) => ({ ...current, status, page: 1 }));
  const chooseRestaurant = (restaurant) => {
    setFilterPicker(false);
    setQuery((current) => ({ ...current, restaurant, page: 1 }));
  };
  const goToPage = (page) => setQuery((current) => ({ ...current, page }));
  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const list = data.value;
  const forbidden = data.error?.forbidden;
  const canChange = Boolean(allergens.choices);

  const formCard = form.mode ? (
    <DishForm
      form={form}
      busy={busy}
      allergens={allergens}
      onChange={set}
      onRetryAllergens={loadAllergens}
      onSubmit={() => perform(form.mode, form.dish, form.values)}
      onCancel={() => setForm(CLOSED_FORM)}
      onExpired={expired}
    />
  ) : null;

  return (
    <ScreenShell title="Dishes" onBack={back}>
      <Text style={styles.lead}>Every restaurant dish in the catalog. Retired dishes are kept with their history but are no longer offered.</Text>
      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
      {allergens.error && !forbidden ? (
        <>
          <MessageBox kind="warning" title={allergens.error} />
          <GhostButton title="Load allergens again" onPress={loadAllergens} />
        </>
      ) : null}

      {form.mode === ACTIONS.create ? formCard : !forbidden && !form.mode && canChange ? <GhostButton title="Create dish" onPress={openCreate} /> : null}

      <Field
        label="Search by dish name"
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

      <View style={styles.line}>
        <Text style={styles.lineLabel}>Restaurant</Text>
        <Text style={styles.lineValue}>{query.restaurant ? query.restaurant.name : 'All restaurants'}</Text>
      </View>
      {filterPicker ? (
        <RestaurantPicker label="Filter by restaurant" activeOnly={false} onChoose={chooseRestaurant} onCancel={() => setFilterPicker(false)} onExpired={expired} />
      ) : (
        <View style={styles.actions}>
          <GhostButton title={query.restaurant ? 'Change restaurant' : 'Filter by restaurant'} onPress={() => setFilterPicker(true)} disabled={data.loading} />
          {query.restaurant ? <GhostButton title="All restaurants" onPress={() => chooseRestaurant(null)} disabled={data.loading} /> : null}
        </View>
      )}

      {forbidden ? <MessageBox kind="warning" title={DISH_MESSAGES.forbidden} /> : null}
      {data.loading && !list ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading dishes" /> : null}
      {data.error && !forbidden ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={data.error.title || DISH_MESSAGES.listFailed} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}
      {list ? <Text style={styles.subhead}>{dishPageLabel(list)}</Text> : null}
      {list && list.items.length === 0 ? <Text style={styles.empty}>{emptyDishMessage({ ...query, restaurantId: query.restaurant?.restaurantId })}</Text> : null}

      {list?.items.map((dish) => (
        <View key={dish.dishId} style={styles.card}>
          <View style={styles.nameRow}>
            <Text style={styles.name}>{dish.name}</Text>
            <Text style={[styles.tag, styles[`tag_${dishTone(dish)}`]]}>{dish.catalogStatus}</Text>
          </View>
          {dishRows(dish).map(([label, value]) => (
            <View key={label} style={styles.line} accessible accessibilityLabel={`${label}: ${value}`}>
              <Text style={styles.lineLabel}>{label}</Text>
              <Text style={styles.lineValue}>{value}</Text>
            </View>
          ))}
          {form.mode === ACTIONS.update && form.dish?.dishId === dish.dishId ? formCard : (
            <View style={styles.actions}>
              {dishActions(dish).map((action) => (
                <GhostButton
                  key={action}
                  title={ACTION_LABELS[action]}
                  onPress={() => onAction(action, dish)}
                  disabled={busy || data.loading || Boolean(form.mode) || (action === ACTIONS.update && !canChange)}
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

// Create: choose an active restaurant and a name. Edit: the name and restaurant are shown, not editable.
function DishForm({ form, busy, allergens, onChange, onRetryAllergens, onSubmit, onCancel, onExpired }) {
  const [picking, setPicking] = useState(false);
  const creating = form.mode === ACTIONS.create;
  const { values, errors } = form;
  return (
    <View style={styles.card}>
      <Text style={styles.name}>{creating ? 'New dish' : `Edit ${form.dish?.name || 'dish'}`}</Text>
      {creating ? (
        <>
          <View style={styles.line}>
            <Text style={styles.lineLabel}>Restaurant</Text>
            <Text style={styles.lineValue}>{values.restaurant ? values.restaurant.name : 'Not chosen'}</Text>
          </View>
          <FieldError message={errors.restaurantId} />
          {picking ? (
            <RestaurantPicker
              label="Choose an active restaurant"
              activeOnly
              onChoose={(restaurant) => { setPicking(false); onChange('restaurant')(restaurant); onChange('restaurantId')(undefined); }}
              onCancel={() => setPicking(false)}
              onExpired={onExpired}
            />
          ) : (
            <GhostButton title={values.restaurant ? 'Change restaurant' : 'Choose restaurant'} onPress={() => setPicking(true)} disabled={busy} />
          )}
          <Field label="Dish name" value={values.name} onChangeText={onChange('name')} maxLength={DISH_LIMITS.nameMax} error={errors.name} />
        </>
      ) : (
        <>
          <View style={styles.line}>
            <Text style={styles.lineLabel}>Restaurant</Text>
            <Text style={styles.lineValue}>{form.dish?.restaurantName}</Text>
          </View>
          <Text style={styles.note}>{DISH_MESSAGES.restaurantLocked}</Text>
          <View style={styles.line}>
            <Text style={styles.lineLabel}>Dish name</Text>
            <Text style={styles.lineValue}>{form.dish?.name}</Text>
          </View>
          <Text style={styles.note}>{DISH_MESSAGES.nameLocked}</Text>
          <FieldError message={errors.name} />
        </>
      )}
      {NUTRIENTS.map((nutrient) => (
        <Field
          key={nutrient.key}
          label={`${nutrient.label} (optional)`}
          value={values[nutrient.key]}
          onChangeText={onChange(nutrient.key)}
          keyboardType="decimal-pad"
          error={errors[nutrient.key]}
        />
      ))}
      <Field label="Price (optional)" value={values.price} onChangeText={onChange('price')} keyboardType="decimal-pad" error={errors.price} />
      <Field
        label="Currency"
        hint="Three upper-case letters, such as USD. Required with a price; leave empty without one."
        value={values.currency}
        onChangeText={onChange('currency')}
        autoCapitalize="characters"
        autoCorrect={false}
        maxLength={3}
        error={errors.currency}
      />
      <FieldLabel>Allergens</FieldLabel>
      <Text style={styles.note}>
        {creating ? 'Declare every allergen in the dish. Choose none if it has none.' : 'The current allergens are selected. They change only if you change the selection.'}
      </Text>
      {allergens.loading ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading allergens" /> : null}
      {allergens.choices ? (
        <ChoiceChips options={allergens.choices} value={values.allergenIds} onChange={onChange('allergenIds')} multiple disabled={busy} />
      ) : allergens.error ? (
        <GhostButton title="Load allergens again" onPress={onRetryAllergens} />
      ) : null}
      <FieldError message={errors.allergenIds} />
      <PrimaryButton
        title={creating ? 'Create dish' : 'Save changes'}
        onPress={onSubmit}
        loading={busy}
        disabled={busy || !allergens.choices}
        showArrow={false}
      />
      <GhostButton title="Cancel" onPress={onCancel} disabled={busy} />
    </View>
  );
}

// Chooses one restaurant from GET /api/admin/restaurants (active only for a new dish).
function RestaurantPicker({ label, activeOnly, onChoose, onCancel, onExpired }) {
  const [draft, setDraft] = useState('');
  const [query, setQuery] = useState({ search: '', page: 1 });
  const [searchError, setSearchError] = useState(null);
  const [data, setData] = useState({ loading: true, value: null, error: null });
  const generation = useRef(0);

  const load = useCallback(async () => {
    const run = ++generation.current;
    setData((current) => ({ ...current, loading: true, error: null }));
    const session = await loadSession();
    if (!session) {
      await onExpired();
      return;
    }
    const result = await listAdminRestaurants(session.accessToken, { ...query, status: activeOnly ? 'Active' : null, pageSize: LIMITS.pageSize });
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await onExpired();
      return;
    }
    setData({ loading: false, value: result.ok ? result.value : null, error: result.ok ? null : result });
  }, [query, activeOnly, onExpired]);

  useEffect(() => {
    load();
  }, [load]);

  const search = () => {
    const checked = validateSearch(draft);
    if (!checked.ok) {
      setSearchError(checked.error);
      return;
    }
    setSearchError(null);
    setQuery({ search: checked.value, page: 1 });
  };

  const list = data.value;
  const restaurants = (list?.items || []).filter((restaurant) => !activeOnly || restaurant.catalogStatus === 'Active');

  return (
    <View style={styles.picker}>
      <Field
        label={label}
        value={draft}
        onChangeText={(value) => { setDraft(value); setSearchError(null); }}
        onSubmitEditing={search}
        returnKeyType="search"
        autoCorrect={false}
        maxLength={LIMITS.searchMax}
        error={searchError}
      />
      <GhostButton title="Search restaurants" onPress={search} disabled={data.loading} />
      {data.loading ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading restaurants" /> : null}
      {data.error ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={data.error.title || 'The restaurant list could not be loaded.'} />
          {data.error.forbidden ? null : <GhostButton title="Try again" onPress={load} />}
        </>
      ) : null}
      {list && restaurants.length === 0 ? <Text style={styles.empty}>{activeOnly ? 'No active restaurants match.' : 'No restaurants match.'}</Text> : null}
      <View style={styles.choices} accessibilityRole="radiogroup" accessibilityLabel={label}>
        {restaurants.map((restaurant) => (
          <Pressable
            key={restaurant.restaurantId}
            accessibilityRole="radio"
            accessibilityLabel={`${restaurant.name}, ${restaurant.catalogStatus}`}
            onPress={() => onChoose(restaurant)}
            style={styles.choice}
          >
            <Text style={styles.choiceName}>{restaurant.name}</Text>
            <Text style={styles.choiceDetail}>{[restaurant.location, restaurant.catalogStatus].filter(Boolean).join(' · ')}</Text>
          </Pressable>
        ))}
      </View>
      {list && (list.hasPrevious || list.hasNext) ? (
        <View style={styles.pager}>
          <GhostButton title="Previous" onPress={() => setQuery((current) => ({ ...current, page: current.page - 1 }))} disabled={!list.hasPrevious || data.loading} />
          <GhostButton title="Next" onPress={() => setQuery((current) => ({ ...current, page: current.page + 1 }))} disabled={!list.hasNext || data.loading} />
        </View>
      ) : null}
      <GhostButton title="Cancel" onPress={onCancel} />
    </View>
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
  picker: { borderTopWidth: 1, borderTopColor: colors.border, paddingTop: 8, gap: 6, marginTop: 4 },
  choices: { gap: 6 },
  choice: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.input, padding: 10, backgroundColor: colors.white },
  choiceName: { fontSize: 14, fontWeight: '700', color: colors.text },
  choiceDetail: { fontSize: 13, color: colors.muted },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginVertical: 6 },
  chip: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.card, paddingHorizontal: 12, paddingVertical: 8, backgroundColor: colors.white },
  chipSelected: { borderColor: colors.focus, backgroundColor: colors.green },
  chipText: { fontSize: 14, color: colors.text },
  chipTextSelected: { fontWeight: '600' },
});
