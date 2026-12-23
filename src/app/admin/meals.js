import { useCallback, useEffect, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, Text, View } from 'react-native';
import { listAdminCatalog } from '../../api/adminCatalog';
import { AdminCatalogScreen, Chips, catalogStyles as styles } from '../../components/AdminCatalogScreen';
import { ChoiceChips, FieldError, FieldLabel } from '../../components/form';
import { Field, GhostButton, MessageBox } from '../../components/ui';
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
import { colors } from '../../theme';

const MEAL_TYPE_OPTIONS = MEAL_TYPES.map((value) => ({ value, label: value }));
const { messages } = KINDS.meal;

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
    />
  );
}

function MealForm({ form, busy, options, onChange, onRetryOptions, onExpired }) {
  const [picking, setPicking] = useState(false);
  const { values, errors } = form;
  const setIngredients = (next) => onChange('ingredients')(next);
  const addFood = (food) => {
    setPicking(false);
    if (values.ingredients.some((item) => item.foodId === food.foodId)) return;
    setIngredients([...values.ingredients, { foodId: food.foodId, foodName: food.name, foodCatalogStatus: food.catalogStatus, quantity: '' }]);
  };
  return (
    <>
      <Field label="Meal name" value={values.name} onChangeText={onChange('name')} maxLength={CATALOG_LIMITS.nameMax} error={errors.name} />
      <FieldLabel>Meal type</FieldLabel>
      <Chips label="Meal type" options={MEAL_TYPE_OPTIONS} selected={values.mealType} onSelect={onChange('mealType')} disabled={busy} />
      <FieldError message={errors.mealType} />
      {MEAL_NUTRIENTS.map((nutrient) => (
        <Field
          key={nutrient.key}
          label={`${nutrient.label} (optional)`}
          value={values[nutrient.key]}
          onChangeText={onChange(nutrient.key)}
          keyboardType="decimal-pad"
          error={errors[nutrient.key]}
        />
      ))}
      <Field label="Serving size (optional)" value={values.servingSize} onChangeText={onChange('servingSize')} maxLength={CATALOG_LIMITS.servingMax} error={errors.servingSize} />
      <Field label="Instructions (optional)" value={values.instructions} onChangeText={onChange('instructions')} multiline error={errors.instructions} />

      <FieldLabel>Ingredients</FieldLabel>
      <Text style={styles.note}>The meal's allergens come from its ingredients. New or changed ingredients must be active foods.</Text>
      {values.ingredients.map((item, index) => (
        <View key={item.foodId} style={styles.choice}>
          <Text style={styles.choiceName}>{item.foodCatalogStatus === CATALOG_STATUSES.retired ? `${item.foodName} (retired)` : item.foodName}</Text>
          <Field
            label="Quantity (g)"
            value={item.quantity}
            onChangeText={(quantity) => setIngredients(values.ingredients.map((row, at) => (at === index ? { ...row, quantity } : row)))}
            keyboardType="decimal-pad"
          />
          <GhostButton title="Remove" onPress={() => setIngredients(values.ingredients.filter((_, at) => at !== index))} disabled={busy} />
        </View>
      ))}
      <FieldError message={errors.ingredients} />
      {picking ? (
        <FoodPicker onChoose={addFood} onCancel={() => setPicking(false)} onExpired={onExpired} />
      ) : values.ingredients.length < CATALOG_LIMITS.ingredientsMax ? (
        <GhostButton title="Add ingredient" onPress={() => setPicking(true)} disabled={busy} />
      ) : null}

      {options.loading ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading lists" /> : null}
      {options.value ? (
        <>
          <FieldLabel>Dietary preferences</FieldLabel>
          <ChoiceChips options={options.value.dietaryPreferences} value={values.dietaryPreferenceIds} onChange={onChange('dietaryPreferenceIds')} multiple disabled={busy} />
          <FieldError message={errors.dietaryPreferenceIds} />
          <FieldLabel>Cuisines</FieldLabel>
          <ChoiceChips options={options.value.cuisines} value={values.cuisineIds} onChange={onChange('cuisineIds')} multiple disabled={busy} />
          <FieldError message={errors.cuisineIds} />
        </>
      ) : options.error ? <GhostButton title="Load the lists again" onPress={onRetryOptions} /> : null}
      {form.mode === ACTIONS.update ? <Text style={styles.note}>Lists you leave unchanged are kept as they are.</Text> : null}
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
    <View style={styles.picker}>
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
      <GhostButton title="Search foods" onPress={search} disabled={data.loading} />
      {data.loading ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading foods" /> : null}
      {data.error ? (
        <>
          <MessageBox kind={data.error.kind || 'danger'} title={data.error.title} />
          {data.error.forbidden ? null : <GhostButton title="Try again" onPress={load} />}
        </>
      ) : null}
      {list && foods.length === 0 ? <Text style={styles.empty}>No active foods match.</Text> : null}
      {foods.map((food) => (
        <Pressable key={food.foodId} accessibilityRole="button" accessibilityLabel={`Add ${food.name}`} onPress={() => onChoose(food)} style={styles.choice}>
          <Text style={styles.choiceName}>{food.name}</Text>
        </Pressable>
      ))}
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
