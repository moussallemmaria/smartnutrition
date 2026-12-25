import { router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Alert, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import { changeAdminDish, listAdminDishes } from '../../api/adminDishes';
import { listAdminRestaurants } from '../../api/adminRestaurants';
import { getProfileOptions } from '../../api/profile';
import { ScreenShell } from '../../components/ScreenShell';
import { WizardSteps } from '../../components/AdminCatalogScreen';
import { ChoiceChips, FieldError, FieldLabel } from '../../components/form';
import { Field, GhostButton, MessageBox } from '../../components/ui';
import { TONES } from '../../components/modern';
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
import { font, ui } from '../../theme';

const ACTION_LOOKS = {
  update: { tone: 'white', iconName: 'create-outline' },
  retire: { tone: 'blush', iconName: 'archive-outline' },
  reactivate: { tone: 'sage', iconName: 'refresh-outline' },
};
const NUTRIENT_TONES = ['sand', 'sage', 'lavender', 'mist'];
// The New dish wizard: short steps so each fits on a phone screen. Done returns to the first step with an error.
const DISH_STEPS = {
  titles: ['Restaurant and name', 'Nutrition', 'Price', 'Allergens'],
  fields: [['restaurantId', 'name'], NUTRIENTS.map((nutrient) => nutrient.key), ['price', 'currency'], ['allergenIds']],
};
// "Calories (kcal)" -> ["Calories", "kcal"]; only the display is split, the labels come from NUTRIENTS.
const splitLabel = (label) => {
  const match = /^(.*?)\s*\((.*)\)$/.exec(label);
  return match ? [match[1], match[2]] : [label, ''];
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

// Shows the chosen restaurant (or that none is chosen) with an icon.
function RestaurantSlot({ label, value, empty }) {
  return (
    <View style={[styles.slot, value ? styles.slotOn : null]} accessible accessibilityLabel={`${label}: ${value || empty}`}>
      <View style={[styles.slotIcon, { backgroundColor: value ? ui.card : ui.page }]}>
        <Ionicons name="restaurant-outline" size={16} color={value ? TONES.sand.ink : ui.muted} />
      </View>
      <View style={{ flex: 1, minWidth: 0 }}>
        <Text style={styles.slotLabel}>{label}</Text>
        <Text style={[styles.slotValue, value ? null : styles.slotEmpty]}>{value || empty}</Text>
      </View>
    </View>
  );
}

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
      <View style={styles.hero}>
        <View style={styles.heroShape} />
        <View style={styles.heroIcon}>
          <Ionicons name="fast-food" size={22} color={TONES.blush.ink} />
        </View>
        <View style={{ flex: 1, gap: 2 }}>
          <Text style={styles.heroEyebrow}>DISH CATALOG</Text>
          <Text style={styles.lead}>Every restaurant dish in the catalog. Retired dishes are kept with their history but are no longer offered.</Text>
        </View>
        {list ? (
          <View style={styles.heroCount} accessible accessibilityLabel={`${list.totalCount} dishes`}>
            <Text style={styles.heroCountValue}>{Number(list.totalCount ?? 0).toLocaleString()}</Text>
            <Text style={styles.heroCountLabel}>{query.search || query.status || query.restaurant ? 'matching' : 'total'}</Text>
          </View>
        ) : null}
      </View>
      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
      {allergens.error && !forbidden ? (
        <>
          <MessageBox kind="warning" title={allergens.error} />
          <GhostButton title="Load allergens again" onPress={loadAllergens} />
        </>
      ) : null}

      {form.mode === ACTIONS.create ? formCard : !forbidden && !form.mode && canChange ? (
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Create dish"
          onPress={openCreate}
          style={({ pressed }) => [styles.createTile, pressed && { opacity: 0.85 }]}
        >
          <View style={styles.panelIcon}>
            <Ionicons name="add" size={18} color={TONES.sage.ink} />
          </View>
          <View style={{ flex: 1 }}>
            <Text style={styles.panelTitle}>Create dish</Text>
            <Text style={styles.note}>Add a dish to an active restaurant.</Text>
          </View>
          <Ionicons name="chevron-forward" size={18} color={TONES.sage.ink} />
        </Pressable>
      ) : null}

      <View style={styles.toolbar}>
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
        <View style={styles.toolbarRow}>
          <Chips label="Catalog status filter" options={STATUS_FILTERS} selected={query.status} onSelect={chooseStatus} />
          <Pill title="Search" iconName="search-outline" tone="mist" onPress={search} disabled={data.loading} />
        </View>
        <View style={styles.divider} />
        <RestaurantSlot label="Restaurant" value={query.restaurant ? query.restaurant.name : null} empty="All restaurants" />
        {filterPicker ? (
          <RestaurantPicker label="Filter by restaurant" activeOnly={false} onChoose={chooseRestaurant} onCancel={() => setFilterPicker(false)} onExpired={expired} />
        ) : (
          <View style={styles.actionRow}>
            {query.restaurant ? <Pill title="All restaurants" onPress={() => chooseRestaurant(null)} disabled={data.loading} /> : null}
            <Pill title={query.restaurant ? 'Change restaurant' : 'Filter by restaurant'} iconName="funnel-outline" tone="sand" onPress={() => setFilterPicker(true)} disabled={data.loading} />
          </View>
        )}
      </View>

      {forbidden ? <MessageBox kind="warning" title={DISH_MESSAGES.forbidden} /> : null}
      {data.loading && !list ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading dishes" /> : null}
      {data.error && !forbidden ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={data.error.title || DISH_MESSAGES.listFailed} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}
      {list ? <Text style={styles.subhead}>{dishPageLabel(list)}</Text> : null}
      {list && list.items.length === 0 ? (
        <View style={styles.emptyCard}>
          <Ionicons name="fast-food-outline" size={20} color={TONES.blush.ink} />
          <Text style={styles.empty}>{emptyDishMessage({ ...query, restaurantId: query.restaurant?.restaurantId })}</Text>
        </View>
      ) : null}

      {list?.items.map((dish) => (
        <View key={dish.dishId} style={styles.card}>
          {(() => {
            const retired = dishTone(dish) === 'failed';
            const look = retired ? TONES.blush : TONES.sage;
            const rows = dishRows(dish);
            const value = (label) => rows.find(([key]) => key === label)?.[1];
            return (
              <>
                <View style={styles.nameRow}>
                  <View style={[styles.cardIcon, { backgroundColor: retired ? ui.page : ui.blush }]}>
                    <Ionicons name="fast-food-outline" size={19} color={retired ? ui.muted : TONES.blush.ink} />
                  </View>
                  <View style={{ flex: 1, minWidth: 0, gap: 2 }}>
                    <Text style={[styles.name, retired ? styles.nameRetired : null]}>{dish.name}</Text>
                    <View style={styles.subRow} accessible accessibilityLabel={`Restaurant: ${value('Restaurant')}`}>
                      <Ionicons name="restaurant-outline" size={12} color={ui.muted} />
                      <Text style={styles.subText}>{value('Restaurant')}</Text>
                    </View>
                  </View>
                  <Text style={[styles.tag, { backgroundColor: look.bg, color: look.ink }]} accessibilityLabel={`Status: ${value('Status')}`}>
                    {value('Status')}
                  </Text>
                </View>
                <View style={styles.nutrients}>
                  {NUTRIENTS.map((nutrient, index) => {
                    const [name, unit] = splitLabel(nutrient.label);
                    const tone = TONES[NUTRIENT_TONES[index % NUTRIENT_TONES.length]];
                    const shownValue = value(nutrient.label);
                    return (
                      <View key={nutrient.key} style={[styles.nutrient, { backgroundColor: tone.bg }]} accessible accessibilityLabel={`${nutrient.label}: ${shownValue}`}>
                        <Text style={[styles.nutrientValue, { color: tone.ink }]} numberOfLines={1} adjustsFontSizeToFit>
                          {shownValue}
                        </Text>
                        <Text style={[styles.nutrientLabel, { color: tone.ink }]} numberOfLines={1}>
                          {name}
                          {unit ? ` · ${unit}` : ''}
                        </Text>
                      </View>
                    );
                  })}
                </View>
                <View style={styles.metaRow}>
                  <View style={styles.metaItem} accessible accessibilityLabel={`Price: ${value('Price')}`}>
                    <Ionicons name="pricetag-outline" size={13} color={ui.muted} />
                    <Text style={styles.metaText}>{value('Price')}</Text>
                  </View>
                  {value('Retired on') ? (
                    <View style={styles.metaItem} accessible accessibilityLabel={`Retired on: ${value('Retired on')}`}>
                      <Ionicons name="archive-outline" size={13} color={TONES.blush.ink} />
                      <Text style={[styles.metaText, { color: TONES.blush.ink }]}>Retired {value('Retired on')}</Text>
                    </View>
                  ) : null}
                  <View style={styles.metaItem} accessible accessibilityLabel={`Last updated: ${value('Last updated')}`}>
                    <Ionicons name="time-outline" size={13} color={ui.muted} />
                    <Text style={styles.metaText}>Updated {value('Last updated')}</Text>
                  </View>
                </View>
                <View style={styles.allergens} accessible accessibilityLabel={`Allergens: ${value('Allergens')}`}>
                  <Ionicons name="warning-outline" size={13} color={TONES.sand.ink} />
                  {dish.allergens.length ? (
                    dish.allergens.map((allergen) => (
                      <Text key={allergen.name} style={styles.allergen}>
                        {allergen.name}
                      </Text>
                    ))
                  ) : (
                    <Text style={styles.metaText}>{value('Allergens')}</Text>
                  )}
                </View>
              </>
            );
          })()}
          {form.mode === ACTIONS.update && form.dish?.dishId === dish.dishId ? formCard : (
            <View style={styles.actions}>
              {dishActions(dish).map((action) => (
                <Pill
                  key={action}
                  title={ACTION_LABELS[action]}
                  iconName={ACTION_LOOKS[action]?.iconName}
                  tone={ACTION_LOOKS[action]?.tone}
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
          <Pill title="Previous page" iconName="chevron-back" onPress={() => goToPage(list.page - 1)} disabled={!list.hasPrevious || data.loading} />
          <Text style={styles.pageNumber}>Page {list.page}</Text>
          <Pill title="Next page" iconName="chevron-forward" iconAfter onPress={() => goToPage(list.page + 1)} disabled={!list.hasNext || data.loading} />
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
  // Creating uses the DISH_STEPS wizard; editing keeps the single form. Values live in `form`, so moving between
  // steps keeps them; the dish is created only by Done.
  const [step, setStep] = useState(1);
  const last = DISH_STEPS.titles.length;
  const show = (n) => !creating || step === n;
  useEffect(() => {
    if (!creating) return;
    const bad = Object.keys(errors || {}).filter((key) => errors[key]);
    const at = DISH_STEPS.fields.findIndex((keys) => keys.some((key) => bad.includes(key)));
    if (at >= 0) setStep(at + 1);
  }, [errors, creating]);
  return (
    <View style={[styles.formPanel, creating ? null : styles.formInline]}>
      <View style={styles.panelHead}>
        <View style={styles.panelIcon}>
          <Ionicons name={creating ? 'add' : 'create-outline'} size={18} color={TONES.sage.ink} />
        </View>
        <Text style={styles.panelTitle}>{creating ? 'New dish' : `Edit ${form.dish?.name || 'dish'}`}</Text>
      </View>
      {creating ? <WizardSteps step={step} titles={DISH_STEPS.titles} /> : null}
      {show(1) ? (
      <>
      {creating ? (
        <>
          <RestaurantSlot label="Restaurant" value={values.restaurant ? values.restaurant.name : null} empty="Not chosen" />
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
            <View style={styles.actionRow}>
              <Pill title={values.restaurant ? 'Change restaurant' : 'Choose restaurant'} iconName="restaurant-outline" tone="sand" onPress={() => setPicking(true)} disabled={busy} />
            </View>
          )}
          <Field label="Dish name" value={values.name} onChangeText={onChange('name')} maxLength={DISH_LIMITS.nameMax} error={errors.name} />
        </>
      ) : (
        <>
          <RestaurantSlot label="Restaurant" value={form.dish?.restaurantName} empty="Not chosen" />
          <Text style={styles.note}>{DISH_MESSAGES.restaurantLocked}</Text>
          <View style={styles.lockedRow} accessible accessibilityLabel={`Dish name: ${form.dish?.name}`}>
            <Ionicons name="lock-closed-outline" size={14} color={ui.muted} />
            <Text style={styles.lockedLabel}>Dish name</Text>
            <Text style={styles.lockedValue}>{form.dish?.name}</Text>
          </View>
          <Text style={styles.note}>{DISH_MESSAGES.nameLocked}</Text>
          <FieldError message={errors.name} />
        </>
      )}
      </>
      ) : null}
      {show(2) ? (
      <>
      <Text style={styles.groupLabel}>Nutrition</Text>
      <View style={styles.grid}>
        {NUTRIENTS.map((nutrient) => (
          <View key={nutrient.key} style={styles.gridCell}>
            <Field
              label={`${nutrient.label} (optional)`}
              value={values[nutrient.key]}
              onChangeText={onChange(nutrient.key)}
              keyboardType="decimal-pad"
              error={errors[nutrient.key]}
            />
          </View>
        ))}
      </View>
      </>
      ) : null}
      {show(3) ? (
      <>
      <Text style={styles.groupLabel}>Price</Text>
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
      </>
      ) : null}
      {show(4) ? (
      <View style={styles.allergenPanel}>
      <FieldLabel>Allergens</FieldLabel>
      <Text style={styles.note}>
        {creating ? 'Declare every allergen in the dish. Choose none if it has none.' : 'The current allergens are selected. They change only if you change the selection.'}
      </Text>
      {allergens.loading ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading allergens" /> : null}
      {allergens.choices ? (
        <ChoiceChips options={allergens.choices} value={values.allergenIds} onChange={onChange('allergenIds')} multiple disabled={busy} />
      ) : allergens.error ? (
        <GhostButton title="Load allergens again" onPress={onRetryAllergens} />
      ) : null}
      <FieldError message={errors.allergenIds} />
      </View>
      ) : null}
      {creating && step < last ? (
        <View style={styles.actionRow}>
          {step > 1 ? <Pill title="Back" iconName="arrow-back" onPress={() => setStep(step - 1)} disabled={busy} /> : null}
          <Pill title="Cancel" onPress={onCancel} disabled={busy} />
          <Pill title="Next" iconName="arrow-forward" iconAfter tone="sage" onPress={() => setStep(step + 1)} disabled={busy} />
        </View>
      ) : (
        <View style={styles.actionRow}>
          {creating ? <Pill title="Back" iconName="arrow-back" onPress={() => setStep(step - 1)} disabled={busy} /> : null}
          <Pill title="Cancel" onPress={onCancel} disabled={busy} />
          <Pill title={creating ? 'Done — Create dish' : 'Save changes'} iconName="checkmark" tone="sage" onPress={onSubmit} loading={busy} disabled={busy || !allergens.choices} />
        </View>
      )}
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
      <Pill title="Search restaurants" iconName="search-outline" tone="mist" onPress={search} disabled={data.loading} />
      {data.loading ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading restaurants" /> : null}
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
            style={({ pressed }) => [styles.choice, pressed && { backgroundColor: ui.sand }]}
          >
            <Ionicons name="restaurant-outline" size={16} color={TONES.sand.ink} />
            <View style={{ flex: 1, minWidth: 0 }}>
              <Text style={styles.choiceName}>{restaurant.name}</Text>
              <Text style={styles.choiceDetail}>{[restaurant.location, restaurant.catalogStatus].filter(Boolean).join(' · ')}</Text>
            </View>
            <Ionicons name="chevron-forward" size={15} color={ui.muted} />
          </Pressable>
        ))}
      </View>
      {list && (list.hasPrevious || list.hasNext) ? (
        <View style={styles.pager}>
          <Pill title="Previous" iconName="chevron-back" onPress={() => setQuery((current) => ({ ...current, page: current.page - 1 }))} disabled={!list.hasPrevious || data.loading} />
          <Pill title="Next" iconName="chevron-forward" iconAfter onPress={() => setQuery((current) => ({ ...current, page: current.page + 1 }))} disabled={!list.hasNext || data.loading} />
        </View>
      ) : null}
      <View style={styles.actionRow}>
        <Pill title="Cancel" onPress={onCancel} />
      </View>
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
            {on ? <Ionicons name="checkmark" size={13} color={TONES.lavender.ink} /> : null}
            <Text style={[styles.chipText, on ? styles.chipTextSelected : null]}>{option.label}</Text>
          </Pressable>
        );
      })}
    </View>
  );
}

const styles = StyleSheet.create({
  hero: { flexDirection: 'row', alignItems: 'center', gap: 12, padding: 16, borderRadius: 24, backgroundColor: ui.blush, overflow: 'hidden' },
  heroShape: { position: 'absolute', right: -40, top: -50, width: 160, height: 160, borderRadius: 80, backgroundColor: 'rgba(255,255,255,0.45)' },
  heroIcon: { width: 44, height: 44, borderRadius: 15, backgroundColor: 'rgba(255,255,255,0.8)', alignItems: 'center', justifyContent: 'center' },
  heroEyebrow: { fontFamily: font.bold, fontSize: 10, letterSpacing: 0.8, color: TONES.blush.ink },
  lead: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.ink },
  heroCount: { alignItems: 'center', minWidth: 60, paddingVertical: 8, paddingHorizontal: 10, borderRadius: 18, backgroundColor: ui.card },
  heroCountValue: { fontFamily: font.bold, fontSize: 22, color: TONES.blush.ink, letterSpacing: -0.5 },
  heroCountLabel: { fontFamily: font.medium, fontSize: 10, color: ui.muted },
  createTile: { flexDirection: 'row', alignItems: 'center', gap: 12, padding: 14, borderRadius: 20, borderWidth: 1, borderColor: ui.sage, backgroundColor: '#F6FAF3' },
  formPanel: { gap: 10, padding: 14, borderRadius: 20, borderWidth: 1, borderColor: ui.sage, backgroundColor: '#F6FAF3' },
  formInline: { padding: 12, borderRadius: 16 },
  panelHead: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  panelIcon: { width: 34, height: 34, borderRadius: 12, backgroundColor: ui.sage, alignItems: 'center', justifyContent: 'center' },
  panelTitle: { flex: 1, fontFamily: font.bold, fontSize: 15, color: ui.ink },
  groupLabel: { fontFamily: font.semibold, fontSize: 11, color: ui.muted, letterSpacing: 0.5, textTransform: 'uppercase', marginTop: 4 },
  grid: { flexDirection: 'row', flexWrap: 'wrap', columnGap: 10 },
  gridCell: { flexGrow: 1, flexBasis: '45%', minWidth: 140 },
  allergenPanel: { gap: 6, padding: 12, borderRadius: 16, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  slot: { flexDirection: 'row', alignItems: 'center', gap: 10, padding: 10, borderRadius: 14, borderWidth: 1, borderStyle: 'dashed', borderColor: ui.lineStrong, backgroundColor: ui.card },
  slotOn: { borderStyle: 'solid', borderColor: ui.sand, backgroundColor: ui.sand },
  slotIcon: { width: 32, height: 32, borderRadius: 11, alignItems: 'center', justifyContent: 'center' },
  slotLabel: { fontFamily: font.medium, fontSize: 10, color: ui.muted, textTransform: 'uppercase', letterSpacing: 0.4 },
  slotValue: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  slotEmpty: { fontFamily: font.regular, color: ui.muted },
  lockedRow: { flexDirection: 'row', alignItems: 'center', gap: 8, padding: 10, borderRadius: 14, backgroundColor: ui.page, borderWidth: 1, borderColor: ui.line },
  lockedLabel: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  lockedValue: { flex: 1, fontFamily: font.semibold, fontSize: 13, color: ui.ink, textAlign: 'right' },
  actionRow: { flexDirection: 'row', justifyContent: 'flex-end', flexWrap: 'wrap', gap: 8 },
  pill: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 6, minHeight: 38, paddingHorizontal: 14, borderRadius: 999 },
  pillOutline: { borderWidth: 1, borderColor: ui.lineStrong },
  pillOff: { opacity: 0.4 },
  pillText: { fontFamily: font.semibold, fontSize: 13 },
  toolbar: { gap: 8, padding: 14, borderRadius: 20, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  toolbarRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap', gap: 8 },
  divider: { height: 1, backgroundColor: ui.line, marginVertical: 2 },
  note: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  subhead: { fontFamily: font.semibold, fontSize: 12, color: ui.muted, paddingHorizontal: 2 },
  emptyCard: { alignItems: 'center', gap: 8, padding: 20, borderRadius: 20, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  empty: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.muted, textAlign: 'center' },
  card: { gap: 12, padding: 14, borderRadius: 22, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  nameRow: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  cardIcon: { width: 44, height: 44, borderRadius: 15, alignItems: 'center', justifyContent: 'center' },
  name: { fontFamily: font.bold, fontSize: 15, color: ui.ink, letterSpacing: -0.2 },
  nameRetired: { color: ui.inkSoft },
  subRow: { flexDirection: 'row', alignItems: 'center', gap: 4 },
  subText: { flex: 1, fontFamily: font.regular, fontSize: 12, color: ui.muted },
  tag: { alignSelf: 'flex-start', fontFamily: font.semibold, fontSize: 11, borderRadius: 999, paddingHorizontal: 9, paddingVertical: 3, overflow: 'hidden' },
  nutrients: { flexDirection: 'row', gap: 6 },
  nutrient: { flex: 1, alignItems: 'center', gap: 1, paddingVertical: 8, paddingHorizontal: 4, borderRadius: 14 },
  nutrientValue: { fontFamily: font.bold, fontSize: 15, letterSpacing: -0.3 },
  nutrientLabel: { fontFamily: font.medium, fontSize: 9 },
  metaRow: { flexDirection: 'row', flexWrap: 'wrap', columnGap: 14, rowGap: 4 },
  metaItem: { flexDirection: 'row', alignItems: 'center', gap: 4 },
  metaText: { fontFamily: font.medium, fontSize: 12, color: ui.inkSoft },
  allergens: { flexDirection: 'row', flexWrap: 'wrap', alignItems: 'center', gap: 6 },
  allergen: { fontFamily: font.semibold, fontSize: 11, color: TONES.sand.ink, backgroundColor: ui.sand, borderRadius: 999, paddingHorizontal: 8, paddingVertical: 2, overflow: 'hidden' },
  actions: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, paddingTop: 10, borderTopWidth: 1, borderTopColor: ui.line },
  pager: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8, marginTop: 4 },
  pageNumber: { fontFamily: font.semibold, fontSize: 13, color: ui.inkSoft },
  picker: { gap: 8, padding: 12, borderRadius: 16, backgroundColor: '#FFFBF0', borderWidth: 1, borderColor: ui.sand },
  choices: { gap: 6 },
  choice: { flexDirection: 'row', alignItems: 'center', gap: 10, padding: 10, borderRadius: 14, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  choiceName: { fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  choiceDetail: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 6, flexShrink: 1 },
  chip: { flexDirection: 'row', alignItems: 'center', gap: 4, paddingHorizontal: 12, paddingVertical: 7, borderRadius: 999, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.page },
  chipSelected: { borderColor: TONES.lavender.ink, backgroundColor: ui.lavender },
  chipText: { fontFamily: font.medium, fontSize: 12, color: ui.inkSoft },
  chipTextSelected: { fontFamily: font.semibold, color: TONES.lavender.ink },
});
