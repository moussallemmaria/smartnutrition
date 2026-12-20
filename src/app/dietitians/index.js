import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, Image, Modal, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import { searchDietitians } from '../../api/dietitians';
import { ScreenShell } from '../../components/ScreenShell';
import { TONES } from '../../components/modern';
import { MessageBox } from '../../components/ui';
import { displayName, formatModes, initialsOf, nextDay, shortPrice } from '../../lib/dietitianUi';
import { loadSelectedDietitian } from '../../selectedDietitianStore';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

const HERO = require('../../../assets/images/dietitians/notebook.jpg');
const AVATAR_TONES = ['sage', 'lavender', 'blush', 'mist', 'sand'];

// FR-060. Browse verified dietitians and filter by specialty, language, visit type,
// clinic and availability. Redesigned 2026-12-20: photo header, your dietitian on top,
// one row of filter chips (lists open in a sheet) and a compact list.
export default function DietitiansScreen() {
  const [state, setState] = useState({ status: 'loading' });
  const [filters, setFilters] = useState({});
  const [selected, setSelected] = useState(null);
  const [sheet, setSheet] = useState(null);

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
  const toggle = (key, value) => setFilter(key, filters[key] === value ? null : value);

  const back = () => (router.canGoBack() ? router.back() : router.replace('/profile'));
  const result = state.result;
  const choices = result?.filters;
  const dietitians = result?.dietitians ?? [];
  const selectedInList = selected ? dietitians.find((item) => item.dietitianId === selected.dietitianId) : null;

  const lists = {
    specialty: { title: 'Specialty', options: (choices?.specialties ?? []).map((value) => ({ value, label: value })) },
    language: { title: 'Language', options: (choices?.languages ?? []).map((value) => ({ value, label: value })) },
    clinicId: { title: 'Clinic', options: (choices?.clinics ?? []).map((item) => ({ value: item.clinicId, label: item.name })) },
  };
  const labelFor = (key) => lists[key].options.find((item) => item.value === filters[key])?.label;
  const openSheet = sheet ? lists[sheet] : null;

  return (
    <ScreenShell variant="modern" title="Dietitians" onBack={back}>
      <View style={styles.hero}>
        <Image source={HERO} style={styles.heroImage} resizeMode="cover" accessibilityIgnoresInvertColors />
        <View style={styles.heroLabel}>
          <Text style={styles.heroTitle}>Find a dietitian</Text>
          <Text style={styles.meta}>
            {result ? `${result.totalVerified} verified dietitian${result.totalVerified === 1 ? '' : 's'}` : 'Verified dietitians'}
          </Text>
        </View>
      </View>

      {selected ? (
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={`Open your dietitian, ${selected.label}`}
          onPress={() => router.push(`/dietitians/${selected.dietitianId}`)}
          style={({ pressed }) => [styles.selected, pressed && styles.pressed]}
        >
          <Avatar text={initialsOf(selectedInList ?? { name: selected.label })} tone="white" size={48} />
          <View style={styles.grow}>
            <Text style={styles.kicker}>Your dietitian</Text>
            <Text style={styles.selectedName} numberOfLines={1}>{selected.label}</Text>
            {selectedInList ? (
              <Text style={styles.meta}>
                {nextDay(selectedInList) ? `Next open time: ${nextDay(selectedInList)}` : 'No open times in the next 2 weeks'}
              </Text>
            ) : null}
          </View>
          <Ionicons name="chevron-forward" size={18} color={ui.inkSoft} />
        </Pressable>
      ) : null}

      <Text style={styles.section}>Browse dietitians</Text>
      <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerStyle={styles.chips} style={styles.chipScroll}>
        <FilterChip label="Online" on={filters.mode === 'Online'} onPress={() => toggle('mode', 'Online')} />
        <FilterChip label="In person" on={filters.mode === 'InPerson'} onPress={() => toggle('mode', 'InPerson')} />
        <FilterChip label="This week" on={filters.availableWithinDays === 7} onPress={() => toggle('availableWithinDays', 7)} />
        {Object.keys(lists).map((key) =>
          lists[key].options.length ? (
            <FilterChip
              key={key}
              label={labelFor(key) ?? lists[key].title}
              on={filters[key] != null}
              more
              onPress={() => setSheet(key)}
            />
          ) : null,
        )}
      </ScrollView>

      {state.status === 'loading' ? (
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} />
        </View>
      ) : null}
      {state.status === 'error' ? <MessageBox {...state.message} /> : null}

      {result && dietitians.length === 0 ? (
        <View style={styles.empty}>
          <Ionicons name="search-outline" size={22} color={ui.muted} />
          <Text style={styles.meta}>No dietitians match these filters.</Text>
        </View>
      ) : null}

      {dietitians.length ? (
        <View style={styles.group}>
          {dietitians.map((dietitian, index) => (
            <View key={dietitian.dietitianId}>
              {index ? <View style={styles.divider} /> : null}
              <Pressable
                accessibilityRole="button"
                accessibilityLabel={`Open ${displayName(dietitian)}`}
                onPress={() => router.push(`/dietitians/${dietitian.dietitianId}`)}
                style={({ pressed }) => [styles.row, pressed && styles.pressed]}
              >
                <Avatar text={initialsOf(dietitian)} tone={AVATAR_TONES[index % AVATAR_TONES.length]} />
                <View style={styles.grow}>
                  <Text style={styles.name} numberOfLines={1}>{displayName(dietitian)}</Text>
                  <Text style={styles.meta} numberOfLines={1}>
                    {[dietitian.name ? dietitian.specialization : null, shortPrice(dietitian)].filter(Boolean).join(' · ') || 'Price not published'}
                  </Text>
                </View>
                <View style={styles.rowEnd}>
                  <Text style={[styles.next, !nextDay(dietitian) && styles.nextNone]}>{nextDay(dietitian) ?? 'No times'}</Text>
                  <Text style={styles.tiny}>{formatModes(dietitian)}</Text>
                </View>
              </Pressable>
            </View>
          ))}
        </View>
      ) : null}

      {(result?.notes ?? []).map((note) => (
        <Text key={note} style={styles.tiny}>
          {note}
        </Text>
      ))}

      <Modal visible={Boolean(openSheet)} transparent animationType="slide" onRequestClose={() => setSheet(null)}>
        <View style={styles.sheetWrap}>
          <Pressable style={styles.sheetBackdrop} onPress={() => setSheet(null)} accessibilityLabel="Close" />
          <View style={styles.sheet} accessibilityViewIsModal>
            <View style={styles.sheetHandle} />
            <Text style={styles.sheetTitle}>{openSheet?.title}</Text>
            <ScrollView style={styles.sheetScroll} contentContainerStyle={styles.sheetContent}>
              <View style={styles.group}>
                {[{ value: null, label: 'Any' }, ...(openSheet?.options ?? [])].map((option, index) => {
                  const on = (filters[sheet] ?? null) === option.value;
                  return (
                    <View key={String(option.value)}>
                      {index ? <View style={styles.divider} /> : null}
                      <Pressable
                        accessibilityRole="radio"
                        accessibilityState={{ checked: on }}
                        onPress={() => {
                          setFilter(sheet, option.value);
                          setSheet(null);
                        }}
                        style={({ pressed }) => [styles.option, pressed && styles.pressed]}
                      >
                        <Text style={[styles.name, styles.grow]}>{option.label}</Text>
                        {on ? <Ionicons name="checkmark" size={18} color={TONES.sage.ink} /> : null}
                      </Pressable>
                    </View>
                  );
                })}
              </View>
            </ScrollView>
          </View>
        </View>
      </Modal>
    </ScreenShell>
  );
}

function Avatar({ text, tone = 'sage', size = 42 }) {
  const colors = TONES[tone] ?? TONES.sage;
  return (
    <View style={[styles.avatar, { width: size, height: size, borderRadius: size / 2, backgroundColor: colors.bg }]}>
      <Text style={[styles.avatarText, { color: tone === 'white' ? TONES.sage.ink : colors.ink, fontSize: size * 0.36 }]}>{text}</Text>
    </View>
  );
}

function FilterChip({ label, on, more = false, onPress }) {
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ selected: on }}
      onPress={onPress}
      style={({ pressed }) => [styles.chip, on && styles.chipOn, pressed && styles.pressed]}
    >
      <Text style={[styles.chipText, on && styles.chipTextOn]}>
        {on ? '✓  ' : ''}
        {label}
        {more ? '  ▾' : ''}
      </Text>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  center: { paddingVertical: 40, alignItems: 'center' },
  pressed: { opacity: 0.8 },
  grow: { flex: 1, gap: 2 },
  hero: { height: 150, borderRadius: 24, overflow: 'hidden', backgroundColor: ui.sage },
  heroImage: { position: 'absolute', top: 0, left: 0, width: '100%', height: '100%' },
  heroLabel: { position: 'absolute', left: 12, bottom: 12, backgroundColor: ui.card, borderRadius: 16, paddingVertical: 8, paddingHorizontal: 12, gap: 1 },
  heroTitle: { fontFamily: font.bold, fontSize: 16, color: ui.ink },
  selected: { flexDirection: 'row', alignItems: 'center', gap: 12, backgroundColor: ui.sage, borderRadius: 22, padding: 14 },
  kicker: { fontFamily: font.medium, fontSize: 12, color: ui.inkSoft },
  selectedName: { fontFamily: font.bold, fontSize: 17, color: ui.ink },
  section: { fontFamily: font.bold, fontSize: 16, color: ui.ink, marginTop: 4 },
  chipScroll: { flexGrow: 0, marginHorizontal: -2 },
  chips: { gap: 8, paddingHorizontal: 2 },
  chip: { borderRadius: 999, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card, paddingVertical: 7, paddingHorizontal: 12 },
  chipOn: { backgroundColor: ui.sage, borderColor: ui.sageTrack },
  chipText: { fontFamily: font.medium, fontSize: 13, color: ui.inkSoft },
  chipTextOn: { color: ui.sageInk, fontFamily: font.semibold },
  group: { backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, paddingHorizontal: 12 },
  divider: { height: 1, backgroundColor: ui.line },
  row: { flexDirection: 'row', alignItems: 'center', gap: 10, paddingVertical: 12 },
  rowEnd: { alignItems: 'flex-end', gap: 2, maxWidth: 120 },
  avatar: { alignItems: 'center', justifyContent: 'center' },
  avatarText: { fontFamily: font.bold },
  name: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  meta: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  tiny: { fontFamily: font.regular, fontSize: 11, color: ui.muted },
  next: { fontFamily: font.semibold, fontSize: 12, color: TONES.sage.ink },
  nextNone: { color: ui.muted, fontFamily: font.regular },
  empty: { alignItems: 'center', gap: 6, paddingVertical: 28 },
  option: { flexDirection: 'row', alignItems: 'center', paddingVertical: 14 },
  sheetWrap: { flex: 1, justifyContent: 'flex-end' },
  sheetBackdrop: { position: 'absolute', top: 0, right: 0, bottom: 0, left: 0, backgroundColor: 'rgba(27,31,29,0.3)' },
  sheet: { gap: 12, backgroundColor: ui.page, borderTopLeftRadius: 24, borderTopRightRadius: 24, paddingHorizontal: 18, paddingTop: 10, paddingBottom: 24, maxHeight: '80%', width: '100%', maxWidth: 560, alignSelf: 'center' },
  sheetHandle: { alignSelf: 'center', width: 36, height: 4, borderRadius: 2, backgroundColor: ui.lineStrong, marginBottom: 4 },
  sheetTitle: { fontFamily: font.bold, fontSize: 20, color: ui.ink },
  sheetScroll: { flexGrow: 0, flexShrink: 1 },
  sheetContent: { paddingBottom: 8 },
});
