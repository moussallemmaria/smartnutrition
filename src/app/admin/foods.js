import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { AdminCatalogScreen, catalogStyles as styles } from '../../components/AdminCatalogScreen';
import { ChoiceChips, FieldError, FieldLabel } from '../../components/form';
import { Field, GhostButton } from '../../components/ui';
import { ACTIONS, CATALOG_LIMITS, FOOD_NUTRIENTS, foodFormValues, foodRows } from '../../lib/adminCatalogUi';
import { TONES } from '../../components/modern';
import { font, ui } from '../../theme';

const NUTRIENT_TONES = ['sand', 'sage', 'lavender', 'mist'];
// "Calories per 100 g (kcal)" -> ["Calories", "kcal"]; display only, the labels come from FOOD_NUTRIENTS.
const shortLabel = (label) => {
  const match = /^(\S+).*?\((.*)\)$/.exec(label);
  return match ? [match[1], match[2]] : [label, ''];
};

// The card body: four pastel nutrition tiles (per 100 g), then retirement date and allergens, all from foodRows.
function FoodBody({ food, rows }) {
  const value = (label) => rows.find(([key]) => key === label)?.[1];
  const retiredOn = value('Retired on');
  return (
    <>
      <View style={local.nutrients}>
        {FOOD_NUTRIENTS.map((nutrient, index) => {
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
      <View style={local.footer}>
        <Text style={local.per100}>Per 100 g</Text>
        {retiredOn ? (
          <View style={local.metaItem} accessible accessibilityLabel={`Retired on: ${retiredOn}`}>
            <Ionicons name="archive-outline" size={12} color={TONES.blush.ink} />
            <Text style={[local.metaText, { color: TONES.blush.ink }]}>Retired {retiredOn}</Text>
          </View>
        ) : null}
      </View>
      <View style={local.allergens} accessible accessibilityLabel={`Allergens: ${value('Allergens')}`}>
        <Ionicons name={food.allergens.length ? 'warning-outline' : 'checkmark-circle-outline'} size={13} color={food.allergens.length ? TONES.sand.ink : ui.muted} />
        {food.allergens.length ? (
          food.allergens.map((allergen) => (
            <Text key={allergen.name} style={local.allergen}>
              {allergen.name}
            </Text>
          ))
        ) : (
          <Text style={local.metaText}>{value('Allergens')}</Text>
        )}
      </View>
    </>
  );
}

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
      modern={{
        iconName: 'nutrition',
        tone: 'sage',
        eyebrow: 'FOOD CATALOG',
        steps: { titles: ['Food name', 'Nutrition per 100 g', 'Allergens'], fields: [['name'], FOOD_NUTRIENTS.map((nutrient) => nutrient.key), ['allergenIds']] },
      }}
      renderBody={(food, rows) => <FoodBody food={food} rows={rows} />}
    />
  );
}

// step: 1 (name), 2 (nutrition) or 3 (allergens) while creating with the wizard; null shows the whole form (editing).
function FoodForm({ form, busy, options, onChange, onRetryOptions, step = null }) {
  const { values, errors } = form;
  const creating = form.mode === ACTIONS.create;
  return (
    <>
      {step === null || step === 1 ? (
        <Field label="Food name" value={values.name} onChangeText={onChange('name')} maxLength={CATALOG_LIMITS.nameMax} error={errors.name} />
      ) : null}
      {step === null || step === 2 ? (
      <>
      <Text style={local.groupLabel}>Nutrition per 100 g</Text>
      <View style={local.grid}>
        {FOOD_NUTRIENTS.map((nutrient) => (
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
      {step === null || step === 3 ? (
      <View style={local.allergenPanel}>
      <FieldLabel>Allergens</FieldLabel>
      <Text style={styles.note}>
        {creating ? 'Declare every allergen in the food. Choose none if it has none.' : 'The current allergens are selected. They change only if you change the selection.'}
      </Text>
      {options.loading ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading allergens" /> : null}
      {options.value ? (
        <ChoiceChips options={options.value.allergens} value={values.allergenIds} onChange={onChange('allergenIds')} multiple disabled={busy} />
      ) : options.error ? <GhostButton title="Load allergens again" onPress={onRetryOptions} /> : null}
      <FieldError message={errors.allergenIds} />
      </View>
      ) : null}
    </>
  );
}

const local = StyleSheet.create({
  groupLabel: { fontFamily: font.semibold, fontSize: 11, color: ui.muted, letterSpacing: 0.5, textTransform: 'uppercase', marginTop: 4 },
  grid: { flexDirection: 'row', flexWrap: 'wrap', columnGap: 10 },
  gridCell: { flexGrow: 1, flexBasis: '45%', minWidth: 140 },
  allergenPanel: { gap: 6, padding: 12, borderRadius: 16, backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  nutrients: { flexDirection: 'row', gap: 6 },
  nutrient: { flex: 1, alignItems: 'center', gap: 1, paddingVertical: 8, paddingHorizontal: 4, borderRadius: 14 },
  nutrientValue: { fontFamily: font.bold, fontSize: 15, letterSpacing: -0.3 },
  nutrientLabel: { fontFamily: font.medium, fontSize: 9 },
  footer: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8, marginTop: -4 },
  per100: { fontFamily: font.medium, fontSize: 10, color: ui.muted },
  metaItem: { flexDirection: 'row', alignItems: 'center', gap: 4 },
  metaText: { fontFamily: font.medium, fontSize: 12, color: ui.inkSoft },
  allergens: { flexDirection: 'row', flexWrap: 'wrap', alignItems: 'center', gap: 6 },
  allergen: { fontFamily: font.semibold, fontSize: 11, color: TONES.sand.ink, backgroundColor: ui.sand, borderRadius: 999, paddingHorizontal: 8, paddingVertical: 2, overflow: 'hidden' },
});
