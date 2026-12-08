import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from 'react-native';
import { searchDietitians } from '../../api/dietitians';
import { ChoiceChips } from '../../components/form';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox } from '../../components/ui';
import {
  AVAILABILITY_FILTERS,
  MODE_FILTERS,
  activeFilterCount,
  describeAvailability,
  displayName,
  formatModes,
  formatPrice,
} from '../../lib/dietitianUi';
import { loadSelectedDietitian } from '../../selectedDietitianStore';
import { clearSession, loadSession } from '../../session';
import { calmColors as colors, calmRadius as radius } from '../../theme';
import { calmSheet } from '../../components/calm';

// FR-060. Browse verified dietitians and filter by specialty, language, visit type,
// clinic and availability.
export default function DietitiansScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [filters, setFilters] = useState({});
  const [selected, setSelected] = useState(null);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(
    async (nextFilters) => {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }
      setState((current) => ({ ...current, status: current.result ? 'refreshing' : 'loading' }));
      const result = await searchDietitians(session.accessToken, nextFilters);
      if (result.unauthorized) {
        await expired();
        return;
      }
      setState(result.ok ? { status: 'ready', result: result.result } : { status: 'error', message: result });
    },
    [expired],
  );

  useFocusEffect(
    useCallback(() => {
      load(filters);
      loadSelectedDietitian().then(setSelected);
      // Filters reload explicitly through setFilter.
      // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [load]),
  );

  const setFilter = (key, value) => {
    const next = { ...filters, [key]: value ?? null };
    setFilters(next);
    load(next);
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/profile'));
  const result = state.result;
  const choices = result?.filters;

  return (
    <ScreenShell variant="modern" title="Find a dietitian" subtitle="Verified dietitians" onBack={back}>
      {selected ? (
        <View style={[styles.card, styles.selectedCard]}>
          <Text style={styles.cardTitle}>Your selected dietitian</Text>
          <Text style={styles.muted}>{selected.label}</Text>
          <GhostButton title="View profile" onPress={() => router.push(`/dietitians/${selected.dietitianId}`)} />
        </View>
      ) : null}

      <View style={styles.card}>
        <Text style={styles.cardTitle}>
          Filters{activeFilterCount(filters) ? ` · ${activeFilterCount(filters)} on` : ''}
        </Text>
        <Text style={styles.label}>Visit type</Text>
        <ChoiceChips options={MODE_FILTERS} value={filters.mode ?? null} onChange={(value) => setFilter('mode', value)} allowClear />
        <Text style={styles.label}>Availability</Text>
        <ChoiceChips
          options={AVAILABILITY_FILTERS}
          value={filters.availableWithinDays ?? null}
          onChange={(value) => setFilter('availableWithinDays', value)}
          allowClear
        />
        {choices?.specialties?.length ? (
          <>
            <Text style={styles.label}>Specialty</Text>
            <ChoiceChips
              options={choices.specialties.map((value) => ({ value, label: value }))}
              value={filters.specialty ?? null}
              onChange={(value) => setFilter('specialty', value)}
              allowClear
            />
          </>
        ) : null}
        {choices?.languages?.length ? (
          <>
            <Text style={styles.label}>Language</Text>
            <ChoiceChips
              options={choices.languages.map((value) => ({ value, label: value }))}
              value={filters.language ?? null}
              onChange={(value) => setFilter('language', value)}
              allowClear
            />
          </>
        ) : null}
        {choices?.clinics?.length ? (
          <>
            <Text style={styles.label}>Clinic</Text>
            <ChoiceChips
              options={choices.clinics.map((item) => ({ value: item.clinicId, label: item.name }))}
              value={filters.clinicId ?? null}
              onChange={(value) => setFilter('clinicId', value)}
              allowClear
            />
          </>
        ) : null}
      </View>

      {state.status === 'loading' ? (
        <View style={styles.center}>
          <ActivityIndicator color={colors.buttonText} />
        </View>
      ) : null}
      {state.status === 'error' ? <MessageBox {...state.message} /> : null}

      {result
        ? result.dietitians.map((dietitian) => (
            <Pressable
              key={dietitian.dietitianId}
              accessibilityRole="button"
              accessibilityLabel={`Open ${displayName(dietitian)}`}
              onPress={() => router.push(`/dietitians/${dietitian.dietitianId}`)}
              style={({ pressed }) => [styles.card, pressed && { opacity: 0.85 }]}
            >
              <Text style={styles.cardTitle}>{displayName(dietitian)}</Text>
              {dietitian.specialization && dietitian.name ? <Text style={styles.meta}>{dietitian.specialization}</Text> : null}
              <Text style={styles.muted}>
                {[formatModes(dietitian), dietitian.languages.join(', '), dietitian.clinicName].filter(Boolean).join(' · ')}
              </Text>
              <Text style={styles.muted}>{formatPrice(dietitian)}</Text>
              <Text style={styles.availability}>{describeAvailability(dietitian)}</Text>
            </Pressable>
          ))
        : null}

      {(result?.notes ?? []).map((note) => (
        <Text key={note} style={styles.muted}>
          {note}
        </Text>
      ))}
    </ScreenShell>
  );
}

const styles = calmSheet({
  center: { paddingVertical: 40, alignItems: 'center' },
  card: {
    backgroundColor: colors.white,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 16,
    gap: 6,
  },
  selectedCard: { backgroundColor: colors.green },
  cardTitle: { fontSize: 17, fontWeight: '800', color: colors.text },
  meta: { fontSize: 14, fontWeight: '600', color: colors.buttonText },
  label: { fontSize: 12, fontWeight: '700', color: colors.muted, textTransform: 'uppercase', marginTop: 6 },
  muted: { fontSize: 14, lineHeight: 20, color: colors.muted },
  availability: { fontSize: 13, fontWeight: '600', color: colors.success },
});
