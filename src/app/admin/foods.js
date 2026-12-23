import { ActivityIndicator, Text } from 'react-native';
import { AdminCatalogScreen, catalogStyles as styles } from '../../components/AdminCatalogScreen';
import { ChoiceChips, FieldError, FieldLabel } from '../../components/form';
import { Field, GhostButton } from '../../components/ui';
import { ACTIONS, CATALOG_LIMITS, FOOD_NUTRIENTS, foodFormValues, foodRows } from '../../lib/adminCatalogUi';
import { colors } from '../../theme';

// FR-077 Part 10: System Administrator food catalog (backend Part 9B, Controllers/AdminFoodsController.cs). Foods are
// never deleted; a retired food cannot be edited until reactivated and cannot be added to new or changed meal
// ingredients. Meals that already use it, plans and history keep it.
export default function AdminFoodsScreen() {
  return (
    <AdminCatalogScreen
      kindKey="food"
      title="Foods"
      lead="Every food in the catalog, with nutrition per 100 g and its allergens. Retired foods are kept with their history but cannot be added to meals."
      rows={(food) => foodRows(food)}
      formValues={foodFormValues}
      Form={FoodForm}
    />
  );
}

function FoodForm({ form, busy, options, onChange, onRetryOptions }) {
  const { values, errors } = form;
  const creating = form.mode === ACTIONS.create;
  return (
    <>
      <Field label="Food name" value={values.name} onChangeText={onChange('name')} maxLength={CATALOG_LIMITS.nameMax} error={errors.name} />
      {FOOD_NUTRIENTS.map((nutrient) => (
        <Field
          key={nutrient.key}
          label={`${nutrient.label} (optional)`}
          value={values[nutrient.key]}
          onChangeText={onChange(nutrient.key)}
          keyboardType="decimal-pad"
          error={errors[nutrient.key]}
        />
      ))}
      <FieldLabel>Allergens</FieldLabel>
      <Text style={styles.note}>
        {creating ? 'Declare every allergen in the food. Choose none if it has none.' : 'The current allergens are selected. They change only if you change the selection.'}
      </Text>
      {options.loading ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading allergens" /> : null}
      {options.value ? (
        <ChoiceChips options={options.value.allergens} value={values.allergenIds} onChange={onChange('allergenIds')} multiple disabled={busy} />
      ) : options.error ? <GhostButton title="Load allergens again" onPress={onRetryOptions} /> : null}
      <FieldError message={errors.allergenIds} />
    </>
  );
}
