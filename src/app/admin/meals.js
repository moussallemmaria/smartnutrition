import { useCallback, useEffect, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { listAdminCatalog } from '../../api/adminCatalog';
import { AdminCatalogScreen } from '../../components/AdminCatalogScreen';
import { ChoiceChips, FieldError, FieldLabel } from '../../components/form';
import { Field, GhostButton, MessageBox } from '../../components/ui';
import { TONES } from '../../components/modern';
import {
  ACTIONS,
  CATALOG_LIMITS,
  CATALOG_STATUSES,
  KINDS,
  MEAL_NUTRIENTS,
  MEAL_TYPES,
  mealFormValues,
  mealRows,
} from '../../lib/adminCatalogUi';
import { LIMITS, validateSearch } from '../../lib/adminUi';
import { loadSession } from '../../session';
import { font, ui } from '../../theme';

const MEAL_TYPE_OPTIONS = MEAL_TYPES.map((value) => ({ value, label: value }));
// The New meal wizard: short steps so each fits on a phone screen without scrolling.
const MEAL_STEPS = {
  titles: ['Meal basics', 'Nutrition', 'Recipe', 'Ingredients', 'Dietary preferences', 'Cuisines'],
  fields: [['name', 'mealType'], MEAL_NUTRIENTS.map((nutrient) => nutrient.key), ['servingSize', 'instructions'], ['ingredients'], ['dietaryPreferenceIds'], ['cuisineIds']],
};
const { messages } = KINDS.meal;
const NUTRIENT_TONES = ['sand', 'sage', 'lavender', 'mist'];
// "Calories (kcal)" -> ["Calories", "kcal"]; display only, the labels come from MEAL_NUTRIENTS.
const shortLabel = (label) => {
  const match = /^(\S+).*?\((.*)\)$/.exec(label);
  return match ? [match[1], match[2]] : [label, ''];
};

// A compact pastel pill button (sage = primary, white = secondary), as on the Foods page.
function Pill({ title, iconName, tone = 'white', onPress, disabled = false, iconAfter = false }) {
  const look = TONES[tone] ?? TONES.white;
  const icon = iconName ? <Ionicons name={iconName} size={15} color={look.ink} /> : null;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={title}
      accessibilityState={{ disabled }}
      onPress={onPress}
      disabled={disabled}
      style={({ pressed }) => [local.pill, { backgroundColor: look.bg }, tone === 'white' ? local.pillOutline : null, disabled && local.pillOff, pressed && { opacity: 0.85 }]}
    >
      {iconAfter ? null : icon}
      <Text style={[local.pillText, { color: look.ink }]}>{title}</Text>
      {iconAfter ? icon : null}
    </Pressable>
  );
}

// Single choice (meal type) as pastel chips.
function TypeChips({ label, options, selected, onSelect, disabled }) {
  return (
    <View style={local.chips} accessibilityRole="radiogroup" accessibilityLabel={label}>
      {options.map((option) => {
        const on = option.value === selected;
        return (
          <Pressable
            key={option.label}
            accessibilityRole="radio"
            accessibilityState={{ selected: on, disabled }}
            onPress={() => onSelect(option.value)}
            disabled={disabled}
            style={[local.chip, on ? local.chipOn : null]}
          >
            {on ? <Ionicons name="checkmark" size={13} color={TONES.sage.ink} /> : null}
            <Text style={[local.chipText, on ? local.chipTextOn : null]}>{option.label}</Text>
          </Pressable>
        );
      })}
    </View>
  );
}

function TagRow({ iconName, label, items, tone, empty }) {
  const look = TONES[tone];
  return (
    <View style={local.tagRow} accessible accessibilityLabel={`${label}: ${items.length ? items.join(', ') : empty}`}>
      <Ionicons name={iconName} size={13} color={items.length ? look.ink : ui.muted} style={{ marginTop: 2 }} />
      <View style={local.tagWrap}>
        {items.length ? (
          items.map((item) => (
            <Text key={item} style={[local.tag, { backgroundColor: look.bg, color: look.ink }]}>
              {item}
            </Text>
          ))
        ) : (
          <Text style={local.muted}>{empty}</Text>
        )}
      </View>
    </View>
  );
}

// The card body: type and serving, four nutrition tiles, then ingredients, allergens, preferences and cuisines.
// Every value comes from mealRows / the meal returned by the server.
function MealBody({ meal, rows }) {
  const value = (label) => rows.find(([key]) => key === label)?.[1];
  const nameList = (list) => (list || []).map((item) => item.name);
  const retiredOn = value('Retired on');
  return (
    <>
      <View style={local.metaRow}>
        <Text style={local.typePill} accessibilityLabel={`Meal type: ${value('Meal type')}`}>
          {value('Meal type')}
        </Text>
        <View style={local.metaItem} accessible accessibilityLabel={`Serving size: ${value('Serving size')}`}>
          <Ionicons name="scale-outline" size={12} color={ui.muted} />
          <Text style={local.metaText}>Serving {value('Serving size')}</Text>
        </View>
        {retiredOn ? (
          <View style={local.metaItem} accessible accessibilityLabel={`Retired on: ${retiredOn}`}>
            <Ionicons name="archive-outline" size={12} color={TONES.blush.ink} />
            <Text style={[local.metaText, { color: TONES.blush.ink }]}>Retired {retiredOn}</Text>
          </View>
        ) : null}
      </View>
      <View style={local.nutrients}>
        {MEAL_NUTRIENTS.map((nutrient, index) => {
          const [name, unit] = shortLabel(nutrient.label);
          const tone = TONES[NUTRIENT_TONES[index % NUTRIENT_TONES.length]];
          const shown = value(nutrient.label);
          return (
            <View key={nutrient.key} style={[local.nutrient, { backgroundColor: tone.bg }]} accessible accessibilityLabel={`${nutrient.label}: ${shown}`}>
              <Text style={[local.nutrientValue, { color: tone.ink }]} numberOfLines={1} adjustsFontSizeToFit>
                {shown}
              </Text>
              <Text style={[local.nutrientLabel, { color: tone.ink }]} numberOfLines={1}>
                {name}
                {unit ? ` · ${unit}` : ''}
              </Text>
            </View>
          );
        })}
      </View>
      <View style={local.details}>
        <View style={local.tagRow} accessible accessibilityLabel={`Ingredients: ${value('Ingredients')}`}>
          <Ionicons name="list-outline" size={13} color={ui.inkSoft} style={{ marginTop: 2 }} />
          <View style={local.tagWrap}>
            {meal.ingredients.length ? (
              meal.ingredients.map((item) => {
                const retired = item.foodCatalogStatus === CATALOG_STATUSES.retired;
                return (
                  <Text key={item.foodId ?? item.foodName} style={[local.ingredient, retired ? local.ingredientRetired : null]}>
                    {item.foodName} · {item.quantityGrams} g{retired ? ' (retired)' : ''}
                  </Text>
                );
              })
            ) : (
              <Text style={local.muted}>{value('Ingredients')}</Text>
            )}
          </View>
        </View>
        <TagRow iconName="warning-outline" label="Allergens (from ingredients)" items={nameList(meal.allergens)} tone="sand" empty={value('Allergens (from ingredients)')} />
        <TagRow iconName="leaf-outline" label="Dietary preferences" items={nameList(meal.dietaryPreferences)} tone="sage" empty={value('Dietary preferences')} />
        <TagRow iconName="globe-outline" label="Cuisines" items={nameList(meal.cuisines)} tone="mist" empty={value('Cuisines')} />
      </View>
      <View style={local.metaItem} accessible accessibilityLabel={`Used in plans or food logs: ${value('Used in plans or food logs')}`}>
        <Ionicons name={meal.usedInHistory ? 'lock-closed-outline' : 'lock-open-outline'} size={12} color={ui.muted} />
        <Text style={local.metaText}>Used in plans or food logs: {value('Used in plans or food logs')}</Text>
      </View>
    </>
  );
}

// FR-077 Part 10: System Administrator meals and home-cooking recipes (backend Part 9C, Controllers/AdminMealsController.cs).
// A meal used by a meal plan or food log cannot be edited (BR-115: retire it and create a new one); a new meal needs at
// least one ingredient (BR-116); new or changed ingredients must be active foods. A meal's allergens come only from its
// ingredients. Meals are never deleted.
export default function AdminMealsScreen() {
  return (
    <AdminCatalogScreen
      kindKey="meal"
      title="Meals and recipes"
      lead="Every meal and home-cooking recipe in the catalog. Retired meals are kept with their history but are no longer offered."
      rows={(meal) => mealRows(meal)}
      notes={(meal) => [
        meal.usedInHistory && meal.catalogStatus === CATALOG_STATUSES.active ? messages.usedInHistory : null,
        meal.hasRetiredIngredients ? messages.retiredIngredientsNote : null,
      ].filter(Boolean)}
      formValues={mealFormValues}
      Form={MealForm}
      modern={{
        iconName: 'book',
        tone: 'lavender',
        eyebrow: 'MEALS AND RECIPES',
        steps: MEAL_STEPS,
      }}
      renderBody={(meal, rows) => <MealBody meal={meal} rows={rows} />}
    />
  );
}

// step: the wizard step (1-6, see MEAL_STEPS) while creating; null shows the whole form (editing).
function MealForm({ form, busy, options, onChange, onRetryOptions, onExpired, step = null }) {
  const [picking, setPicking] = useState(false);
  const { values, errors } = form;
  const setIngredients = (next) => onChange('ingredients')(next);
  const addFood = (food) => {
    setPicking(false);
    if (values.ingredients.some((item) => item.foodId === food.foodId)) return;
    setIngredients([...values.ingredients, { foodId: food.foodId, foodName: food.name, foodCatalogStatus: food.catalogStatus, quantity: '' }]);
  };
  const show = (n) => step === null || step === n;
  return (
    <>
      {show(1) ? (
        <>
          <Field label="Meal name" value={values.name} onChangeText={onChange('name')} maxLength={CATALOG_LIMITS.nameMax} error={errors.name} />
          <FieldLabel>Meal type</FieldLabel>
          <TypeChips label="Meal type" options={MEAL_TYPE_OPTIONS} selected={values.mealType} onSelect={onChange('mealType')} disabled={busy} />
          <FieldError message={errors.mealType} />
        </>
      ) : null}
      {show(2) ? (
        <>
          <Text style={local.groupLabel}>Nutrition</Text>
          <View style={local.grid}>
            {MEAL_NUTRIENTS.map((nutrient) => (
              <View key={nutrient.key} style={local.gridCell}>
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
          <Text style={local.groupLabel}>Recipe</Text>
          <Field label="Serving size (optional)" value={values.servingSize} onChangeText={onChange('servingSize')} maxLength={CATALOG_LIMITS.servingMax} error={errors.servingSize} />
          <Field label="Instructions (optional)" value={values.instructions} onChangeText={onChange('instructions')} multiline error={errors.instructions} />
        </>
      ) : null}
      {show(4) ? (
        <View style={local.panel}>
          <View style={local.panelHead}>
            <Ionicons name="list-outline" size={15} color={TONES.lavender.ink} />
            <FieldLabel>Ingredients</FieldLabel>
            <Text style={local.count}>{values.ingredients.length}/{CATALOG_LIMITS.ingredientsMax}</Text>
          </View>
          <Text style={local.note}>The meal's allergens come from its ingredients. New or changed ingredients must be active foods.</Text>
          {values.ingredients.map((item, index) => (
            <View key={item.foodId} style={local.ingredientCard}>
              <Text style={[local.choiceName, local.ingredientName]} numberOfLines={2}>
                {item.foodCatalogStatus === CATALOG_STATUSES.retired ? `${item.foodName} (retired)` : item.foodName}
              </Text>
              <View style={local.quantity}>
                <Field
                  label="Quantity (g)"
                  value={item.quantity}
                  onChangeText={(quantity) => setIngredients(values.ingredients.map((row, at) => (at === index ? { ...row, quantity } : row)))}
                  keyboardType="decimal-pad"
                />
              </View>
              <Pressable
                accessibilityRole="button"
                accessibilityLabel="Remove"
                onPress={() => setIngredients(values.ingredients.filter((_, at) => at !== index))}
                disabled={busy}
                hitSlop={6}
                style={({ pressed }) => [local.removeButton, busy && local.pillOff, pressed && { opacity: 0.8 }]}
              >
                <Ionicons name="trash-outline" size={16} color={TONES.blush.ink} />
              </Pressable>
            </View>
          ))}
          <FieldError message={errors.ingredients} />
          {picking ? (
            <FoodPicker onChoose={addFood} onCancel={() => setPicking(false)} onExpired={onExpired} />
          ) : values.ingredients.length < CATALOG_LIMITS.ingredientsMax ? (
            <View style={local.rowEnd}>
              <Pill title="Add ingredient" iconName="add" tone="lavender" onPress={() => setPicking(true)} disabled={busy} />
            </View>
          ) : null}
        </View>
      ) : null}
      {show(5) || show(6) ? (
        <>
          {options.loading ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading lists" /> : null}
          {options.value ? (
            <View style={local.panel}>
              {show(5) ? (
                <>
                  <View style={local.panelHead}>
                    <Ionicons name="leaf-outline" size={15} color={TONES.sage.ink} />
                    <FieldLabel>Dietary preferences</FieldLabel>
                  </View>
                  <ChoiceChips options={options.value.dietaryPreferences} value={values.dietaryPreferenceIds} onChange={onChange('dietaryPreferenceIds')} multiple disabled={busy} />
                  <FieldError message={errors.dietaryPreferenceIds} />
                </>
              ) : null}
              {show(6) ? (
                <>
                  <View style={[local.panelHead, step === null ? local.panelDivider : null]}>
                    <Ionicons name="globe-outline" size={15} color={TONES.mist.ink} />
                    <FieldLabel>Cuisines</FieldLabel>
                  </View>
                  <ChoiceChips options={options.value.cuisines} value={values.cuisineIds} onChange={onChange('cuisineIds')} multiple disabled={busy} />
                  <FieldError message={errors.cuisineIds} />
                </>
              ) : null}
            </View>
          ) : options.error ? <GhostButton title="Load the lists again" onPress={onRetryOptions} /> : null}
          {form.mode === ACTIONS.update ? <Text style={local.note}>Lists you leave unchanged are kept as they are.</Text> : null}
        </>
      ) : null}
    </>
  );
}

// Chooses one active food from GET /api/admin/foods?status=Active.
function FoodPicker({ onChoose, onCancel, onExpired }) {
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
    const result = await listAdminCatalog(session.accessToken, 'food', { ...query, status: CATALOG_STATUSES.active, pageSize: LIMITS.pageSize });
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await onExpired();
      return;
    }
    setData({ loading: false, value: result.ok ? result.value : null, error: result.ok ? null : result });
  }, [query, onExpired]);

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
  const foods = (list?.items || []).filter((food) => food.catalogStatus === CATALOG_STATUSES.active);
  return (
    <View style={local.picker}>
      <Field
        label="Search active foods"
        value={draft}
        onChangeText={(value) => { setDraft(value); setSearchError(null); }}
        onSubmitEditing={search}
        returnKeyType="search"
        autoCorrect={false}
        maxLength={LIMITS.searchMax}
        error={searchError}
      />
      <Pill title="Search foods" iconName="search-outline" tone="mist" onPress={search} disabled={data.loading} />
      {data.loading ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading foods" /> : null}
      {data.error ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={data.error.title} />
          {data.error.forbidden ? null : <GhostButton title="Try again" onPress={load} />}
        </>
      ) : null}
      {list && foods.length === 0 ? <Text style={local.muted}>No active foods match.</Text> : null}
      {foods.map((food) => (
        <Pressable
          key={food.foodId}
          accessibilityRole="button"
          accessibilityLabel={`Add ${food.name}`}
          onPress={() => onChoose(food)}
          style={({ pressed }) => [local.choice, pressed && { backgroundColor: ui.sage }]}
        >
          <Ionicons name="nutrition-outline" size={16} color={TONES.sage.ink} />
          <Text style={[local.choiceName, { flex: 1 }]}>{food.name}</Text>
          <Ionicons name="add-circle-outline" size={17} color={TONES.sage.ink} />
        </Pressable>
      ))}
      {list && (list.hasPrevious || list.hasNext) ? (
        <View style={local.pager}>
          <Pill title="Previous" iconName="chevron-back" onPress={() => setQuery((current) => ({ ...current, page: current.page - 1 }))} disabled={!list.hasPrevious || data.loading} />
          <Pill title="Next" iconName="chevron-forward" iconAfter onPress={() => setQuery((current) => ({ ...current, page: current.page + 1 }))} disabled={!list.hasNext || data.loading} />
        </View>
      ) : null}
      <View style={local.rowEnd}>
        <Pill title="Cancel" onPress={onCancel} />
      </View>
    </View>
  );
}

const local = StyleSheet.create({
  pill: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 6, minHeight: 36, paddingHorizontal: 13, borderRadius: 999 },
  pillOutline: { borderWidth: 1, borderColor: ui.lineStrong },
  pillOff: { opacity: 0.4 },
  pillText: { fontFamily: font.semibold, fontSize: 13 },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 6 },
  chip: { flexDirection: 'row', alignItems: 'center', gap: 4, paddingHorizontal: 12, paddingVertical: 7, borderRadius: 999, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  chipOn: { backgroundColor: ui.sage, borderColor: TONES.sage.ink },
  chipText: { fontFamily: font.medium, fontSize: 12, color: ui.inkSoft },
  chipTextOn: { fontFamily: font.semibold, color: TONES.sage.ink },
  groupLabel: { fontFamily: font.semibold, fontSize: 11, color: ui.muted, letterSpacing: 0.5, textTransform: 'uppercase', marginTop: 4 },
  grid: { flexDirection: 'row', flexWrap: 'wrap', columnGap: 10 },
  gridCell: { flexGrow: 1, flexBasis: '45%', minWidth: 140 },
  panel: { gap: 8, padding: 12, borderRadius: 16, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  panelHead: { flexDirection: 'row', alignItems: 'center', gap: 6 },
  panelDivider: { marginTop: 4, paddingTop: 10, borderTopWidth: 1, borderTopColor: ui.line },
  count: { marginLeft: 'auto', fontFamily: font.medium, fontSize: 11, color: ui.muted },
  note: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted },
  muted: { fontFamily: font.regular, fontSize: 12, color: ui.muted },
  ingredientCard: { flexDirection: 'row', alignItems: 'center', gap: 8, paddingVertical: 4, paddingHorizontal: 10, borderRadius: 14, backgroundColor: '#F8F5FD', borderWidth: 1, borderColor: ui.lavender },
  ingredientName: { flex: 1, minWidth: 0 },
  quantity: { width: 112 },
  removeButton: { width: 34, height: 34, borderRadius: 17, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.blush },
  rowEnd: { flexDirection: 'row', justifyContent: 'flex-end', flexWrap: 'wrap', gap: 8 },
  picker: { gap: 8, padding: 12, borderRadius: 16, backgroundColor: '#F6FAF3', borderWidth: 1, borderColor: ui.sage },
  choice: { flexDirection: 'row', alignItems: 'center', gap: 10, padding: 10, borderRadius: 14, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  choiceName: { fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  pager: { flexDirection: 'row', justifyContent: 'space-between', gap: 8 },
  metaRow: { flexDirection: 'row', flexWrap: 'wrap', alignItems: 'center', columnGap: 12, rowGap: 4 },
  typePill: { fontFamily: font.semibold, fontSize: 11, color: TONES.lavender.ink, backgroundColor: ui.lavender, borderRadius: 999, paddingHorizontal: 9, paddingVertical: 3, overflow: 'hidden' },
  metaItem: { flexDirection: 'row', alignItems: 'center', gap: 4 },
  metaText: { fontFamily: font.medium, fontSize: 12, color: ui.inkSoft },
  nutrients: { flexDirection: 'row', gap: 6 },
  nutrient: { flex: 1, alignItems: 'center', gap: 1, paddingVertical: 8, paddingHorizontal: 4, borderRadius: 14 },
  nutrientValue: { fontFamily: font.bold, fontSize: 15, letterSpacing: -0.3 },
  nutrientLabel: { fontFamily: font.medium, fontSize: 9 },
  details: { gap: 7, padding: 10, borderRadius: 14, backgroundColor: ui.page, borderWidth: 1, borderColor: ui.line },
  tagRow: { flexDirection: 'row', alignItems: 'flex-start', gap: 8 },
  tagWrap: { flex: 1, flexDirection: 'row', flexWrap: 'wrap', gap: 5 },
  tag: { fontFamily: font.semibold, fontSize: 11, borderRadius: 999, paddingHorizontal: 8, paddingVertical: 2, overflow: 'hidden' },
  ingredient: { fontFamily: font.medium, fontSize: 11, color: ui.ink, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line, borderRadius: 999, paddingHorizontal: 8, paddingVertical: 2, overflow: 'hidden' },
  ingredientRetired: { color: TONES.blush.ink, borderColor: ui.blush },
});
