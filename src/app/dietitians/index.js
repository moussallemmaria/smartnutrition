import { router, useFocusEffect } from 'expo-router';
import { useCallback, useMemo, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import { listDietitians } from '../../api/dietitians';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  describeDietitianBrowseState,
  selectionLabel,
} from '../../lib/dietitianBrowseUi';
import {
  clearSelectedDietitian,
  getSelectedDietitian,
  subscribeSelectedDietitian,
} from '../../lib/dietitianSelection';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

const EMPTY_FILTERS = {
  q: '',
  specialty: '',
  language: '',
  clinic: '',
  offersOnline: null,
  offersInPerson: null,
  hasOpenAvailability: null,
};

export default function DietitiansBrowseScreen() {
  const [filters, setFilters] = useState(EMPTY_FILTERS);
  const [draft, setDraft] = useState(EMPTY_FILTERS);
  const [state, setState] = useState({ status: 'loading' });
  const [selected, setSelected] = useState(() => getSelectedDietitian());
  const hasReadyRef = useRef(false);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async ({ soft = false, force = false, nextFilters = filters } = {}) => {
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }
      if (!soft || !hasReadyRef.current) {
        setState({ status: 'loading' });
      }
      const result = await listDietitians(session.accessToken, nextFilters, { force });
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setState({ status: 'error', message: result });
        return;
      }
      hasReadyRef.current = true;
      setState({
        status: 'ready',
        session,
        items: result.items,
        totalVerified: result.totalVerified,
      });
    } catch (error) {
      setState({
        status: 'error',
        message: {
          kind: 'error',
          title: error?.message || 'Dietitians could not be loaded.',
        },
      });
    }
  }, [expired, filters]);

  useFocusEffect(
    useCallback(() => {
      setSelected(getSelectedDietitian());
      const unsubscribe = subscribeSelectedDietitian(setSelected);
      load({ soft: hasReadyRef.current });
      return unsubscribe;
    }, [load]),
  );

  const applyFilters = () => {
    setFilters(draft);
    load({ force: true, nextFilters: draft });
  };

  const clearFilters = () => {
    setDraft(EMPTY_FILTERS);
    setFilters(EMPTY_FILTERS);
    load({ force: true, nextFilters: EMPTY_FILTERS });
  };

  const view = describeDietitianBrowseState({
    loading: state.status === 'loading',
    error: state.status === 'error' ? state.message : null,
    items: state.items,
    query: filters,
    totalVerified: state.totalVerified,
  });

  const selectedText = useMemo(() => selectionLabel(selected), [selected]);
  const back = () => (router.canGoBack() ? router.back() : router.replace('/profile'));

  return (
    <ScreenShell
      title="Find a dietitian"
      onBack={back}
      right={
        selected ? (
          <GhostButton title="Clear" onPress={() => clearSelectedDietitian()} />
        ) : null
      }
    >
      <Text style={styles.lead}>
        Browse verified dietitians. Choosing one here is temporary for this session and does not start a
        consultation.
      </Text>

      {selectedText ? (
        <View style={styles.selectedBanner}>
          <Text style={styles.selectedLabel}>Temporarily selected</Text>
          <Text style={styles.selectedValue}>{selectedText}</Text>
        </View>
      ) : null}

      <View style={styles.filters}>
        <TextInput
          value={draft.q}
          onChangeText={(q) => setDraft((current) => ({ ...current, q }))}
          placeholder="Search name, specialty, clinic"
          placeholderTextColor={colors.muted}
          style={styles.input}
        />
        <TextInput
          value={draft.specialty}
          onChangeText={(specialty) => setDraft((current) => ({ ...current, specialty }))}
          placeholder="Specialty"
          placeholderTextColor={colors.muted}
          style={styles.input}
        />
        <TextInput
          value={draft.language}
          onChangeText={(language) => setDraft((current) => ({ ...current, language }))}
          placeholder="Language"
          placeholderTextColor={colors.muted}
          style={styles.input}
        />
        <TextInput
          value={draft.clinic}
          onChangeText={(clinic) => setDraft((current) => ({ ...current, clinic }))}
          placeholder="Clinic"
          placeholderTextColor={colors.muted}
          style={styles.input}
        />
        <View style={styles.chipRow}>
          <FilterChip
            label="Online"
            active={draft.offersOnline === true}
            onPress={() =>
              setDraft((current) => ({
                ...current,
                offersOnline: current.offersOnline === true ? null : true,
              }))
            }
          />
          <FilterChip
            label="In person"
            active={draft.offersInPerson === true}
            onPress={() =>
              setDraft((current) => ({
                ...current,
                offersInPerson: current.offersInPerson === true ? null : true,
              }))
            }
          />
          <FilterChip
            label="Open slots"
            active={draft.hasOpenAvailability === true}
            onPress={() =>
              setDraft((current) => ({
                ...current,
                hasOpenAvailability: current.hasOpenAvailability === true ? null : true,
              }))
            }
          />
        </View>
        <View style={styles.actions}>
          <PrimaryButton title="Apply filters" onPress={applyFilters} showArrow={false} />
          <GhostButton title="Clear filters" onPress={clearFilters} />
        </View>
      </View>

      {view.kind === 'loading' ? (
        <ActivityIndicator color={colors.focus} style={{ marginTop: 24 }} />
      ) : null}

      {view.kind === 'error' ? (
        <View style={{ gap: 12, marginTop: 12 }}>
          <MessageBox kind="error" title={view.title} />
          <PrimaryButton title="Retry" onPress={() => load({ force: true })} showArrow={false} />
        </View>
      ) : null}

      {view.kind === 'empty' ? (
        <View style={styles.empty}>
          <Text style={styles.emptyTitle}>{view.title}</Text>
          {view.hint ? <Text style={styles.muted}>{view.hint}</Text> : null}
        </View>
      ) : null}

      {view.kind === 'ready'
        ? view.items.map((item) => {
            const isSelected = selected?.dietitianId === item.dietitianId;
            return (
              <Pressable
                key={item.dietitianId}
                accessibilityRole="button"
                accessibilityLabel={`Open ${item.displayName}`}
                onPress={() => router.push(`/dietitians/${item.dietitianId}`)}
                style={[styles.card, isSelected && styles.cardSelected]}
              >
                <Text style={styles.cardTitle}>{item.displayName}</Text>
                {item.specialization ? <Text style={styles.muted}>{item.specialization}</Text> : null}
                {item.languagesLabel ? <Text style={styles.meta}>Languages: {item.languagesLabel}</Text> : null}
                {item.clinicName ? <Text style={styles.meta}>Clinic: {item.clinicName}</Text> : null}
                {item.modesLabel ? <Text style={styles.meta}>{item.modesLabel}</Text> : null}
                {item.priceLabel ? <Text style={styles.meta}>Consultation {item.priceLabel}</Text> : null}
                <Text style={styles.meta}>
                  {item.hasOpenAvailability ? 'Has upcoming open availability' : 'No upcoming open slots listed'}
                </Text>
                {isSelected ? <Text style={styles.selectedMark}>Temporarily selected</Text> : null}
              </Pressable>
            );
          })
        : null}
    </ScreenShell>
  );
}

function FilterChip({ label, active, onPress }) {
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ selected: active }}
      onPress={onPress}
      style={[styles.chip, active && styles.chipActive]}
    >
      <Text style={[styles.chipText, active && styles.chipTextActive]}>{label}</Text>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  lead: {
    fontSize: 14,
    lineHeight: 20,
    color: colors.muted,
    marginBottom: 12,
  },
  selectedBanner: {
    backgroundColor: colors.green,
    borderRadius: radius.card,
    padding: 14,
    marginBottom: 12,
  },
  selectedLabel: {
    fontSize: 12,
    color: colors.muted,
  },
  selectedValue: {
    fontSize: 16,
    fontWeight: '600',
    color: colors.text,
    marginTop: 2,
  },
  filters: {
    gap: 8,
    marginBottom: 16,
  },
  input: {
    borderWidth: 1,
    borderColor: colors.inputBorder,
    borderRadius: radius.input,
    paddingHorizontal: 14,
    paddingVertical: 12,
    backgroundColor: colors.white,
    color: colors.text,
  },
  chipRow: {
    flexDirection: 'row',
    flexWrap: 'wrap',
    gap: 8,
  },
  chip: {
    borderRadius: radius.pill,
    borderWidth: 1,
    borderColor: colors.inputBorder,
    paddingHorizontal: 12,
    paddingVertical: 8,
    backgroundColor: colors.white,
  },
  chipActive: {
    backgroundColor: colors.lavender,
    borderColor: colors.focus,
  },
  chipText: {
    color: colors.muted,
    fontSize: 13,
  },
  chipTextActive: {
    color: colors.text,
    fontWeight: '600',
  },
  actions: {
    gap: 8,
    marginTop: 4,
  },
  card: {
    backgroundColor: colors.white,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 16,
    marginBottom: 12,
    gap: 4,
  },
  cardSelected: {
    borderColor: colors.focus,
    backgroundColor: colors.yellow,
  },
  cardTitle: {
    fontSize: 17,
    fontWeight: '700',
    color: colors.text,
  },
  muted: {
    color: colors.muted,
    fontSize: 13,
    lineHeight: 18,
  },
  meta: {
    color: colors.text,
    fontSize: 13,
    marginTop: 2,
  },
  selectedMark: {
    marginTop: 8,
    color: colors.success,
    fontWeight: '600',
    fontSize: 13,
  },
  empty: {
    paddingVertical: 28,
    gap: 6,
  },
  emptyTitle: {
    fontSize: 16,
    fontWeight: '600',
    color: colors.text,
  },
});
