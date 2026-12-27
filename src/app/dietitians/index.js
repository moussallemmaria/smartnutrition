import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useMemo, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import Svg, { Circle, Defs, LinearGradient, Path, Rect, Stop } from 'react-native-svg';
import { listDietitians } from '../../api/dietitians';
import { ScreenShell } from '../../components/ScreenShell';
import { BottomSheet, SoftNote } from '../../components/calmPage';
import { PillButton, PillToggle, TONES } from '../../components/modern';
import { describeDietitianBrowseState, selectionLabel } from '../../lib/dietitianBrowseUi';
import {
  clearSelectedDietitian,
  getSelectedDietitian,
  subscribeSelectedDietitian,
} from '../../lib/dietitianSelection';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

const AVATAR_TONES = ['sage', 'lavender', 'blush', 'mist', 'sand'];

const EMPTY_FILTERS = {
  q: '',
  specialty: '',
  language: '',
  clinic: '',
  offersOnline: null,
  offersInPerson: null,
  hasOpenAvailability: null,
};

const MODE_OPTIONS = [
  { value: 'Any', label: 'Any' },
  { value: 'Online', label: 'Online' },
  { value: 'InPerson', label: 'In person' },
];

const TEXT_FILTERS = [
  { key: 'q', placeholder: 'Search name, specialty, clinic', iconName: 'search-outline' },
  { key: 'specialty', placeholder: 'Specialty', iconName: 'ribbon-outline' },
  { key: 'language', placeholder: 'Language', iconName: 'chatbubbles-outline' },
  { key: 'clinic', placeholder: 'Clinic', iconName: 'business-outline' },
];

function modeOf(filters) {
  if (filters.offersOnline === true) return 'Online';
  if (filters.offersInPerson === true) return 'InPerson';
  return 'Any';
}

function initialsOf(text) {
  const parts = String(text || '').trim().split(/\s+/).filter(Boolean);
  if (!parts.length) return 'D';
  return (parts[0][0] + (parts.length > 1 ? parts[parts.length - 1][0] : '')).toUpperCase();
}

// FR-060. Browse verified dietitians and filter by name, specialty, language, clinic,
// visit type and open slots. Choosing one is temporary and does not start a consultation.
// Calm layout: photo header, your pick on top, one visit-type switch, the rest in a sheet.
export default function DietitiansBrowseScreen() {
  const [filters, setFilters] = useState(EMPTY_FILTERS);
  const [draft, setDraft] = useState(EMPTY_FILTERS);
  const [sheetOpen, setSheetOpen] = useState(false);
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
      setState({ status: 'ready', session, items: result.items, totalVerified: result.totalVerified });
    } catch (error) {
      setState({ status: 'error', message: { kind: 'error', title: error?.message || 'Dietitians could not be loaded.' } });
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

  // Switch and button filters apply right away; text filters apply from the sheet.
  const applyNow = (next) => {
    setFilters(next);
    setDraft(next);
    load({ force: true, nextFilters: next });
  };

  const applyFilters = () => {
    setFilters(draft);
    setSheetOpen(false);
    load({ force: true, nextFilters: draft });
  };

  const clearFilters = () => {
    setSheetOpen(false);
    applyNow(EMPTY_FILTERS);
  };

  const view = describeDietitianBrowseState({
    loading: state.status === 'loading',
    error: state.status === 'error' ? state.message : null,
    items: state.items,
    query: filters,
    totalVerified: state.totalVerified,
  });

  const selectedText = useMemo(() => selectionLabel(selected), [selected]);
  const textCount = TEXT_FILTERS.filter(({ key }) => String(filters[key] || '').trim()).length;

  return (
    <ScreenShell variant="modern" title="Dietitians">
      <View style={styles.hero}>
        <Svg style={StyleSheet.absoluteFill} viewBox="0 0 360 140" preserveAspectRatio="xMidYMid slice">
          <Defs>
            <LinearGradient id="dietHeroBg" x1="0" y1="0" x2="1" y2="1">
              <Stop offset="0" stopColor="#E4EEDC" />
              <Stop offset="0.65" stopColor="#F1F2EA" />
              <Stop offset="1" stopColor="#EEE8F6" />
            </LinearGradient>
            <LinearGradient id="dietHeroBlob" x1="0" y1="0" x2="0" y2="1">
              <Stop offset="0" stopColor="#E3DAF3" stopOpacity="0.95" />
              <Stop offset="1" stopColor="#D5E6CB" stopOpacity="0.9" />
            </LinearGradient>
          </Defs>
          <Rect x="0" y="0" width="360" height="140" fill="url(#dietHeroBg)" />
          <Path d="M244 -14 C 310 -10 376 26 372 84 C 368 134 316 158 264 148 C 220 140 200 104 210 66 C 218 34 206 -16 244 -14 Z" fill="url(#dietHeroBlob)" />
          <Circle cx="296" cy="72" r="34" fill="#FFFFFF" fillOpacity="0.7" />
          <Circle cx="296" cy="62" r="11" fill="#A8C69A" />
          <Path d="M274 94 C 276 80 286 76 296 76 C 306 76 316 80 318 94 Z" fill="#A8C69A" />
          <Path d="M322 42 C 336 40 344 50 340 62 C 328 62 320 54 322 42 Z" fill="#8FB27F" fillOpacity="0.8" />
          <Circle cx="22" cy="132" r="32" fill="#FFFFFF" fillOpacity="0.4" />
          <Circle cx="198" cy="14" r="3" fill="#B9A9D9" fillOpacity="0.8" />
          <Circle cx="214" cy="122" r="2.5" fill="#A8C69A" />
        </Svg>
        <View style={[styles.heroBadge, { top: 16, right: 104, backgroundColor: '#ECE6F6' }]} accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
          <Ionicons name="nutrition" size={15} color="#6B5C8E" />
        </View>
        <View style={[styles.heroBadge, { top: 98, right: 22, backgroundColor: 'rgba(255,255,255,0.85)' }]} accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
          <Ionicons name="heart" size={14} color="#A0606A" />
        </View>
        <View style={styles.heroText}>
          <Text style={styles.heroTitle} accessibilityRole="header">
            Your nutrition journey starts here
          </Text>
          <Text style={styles.heroSubtitle}>Connect with verified dietitians who understand your goals.</Text>
          <View style={styles.heroCount}>
            <Ionicons name="shield-checkmark" size={11} color={TONES.sage.ink} />
            <Text style={styles.heroCountText}>
              {state.status === 'ready' && state.totalVerified != null
                ? `${state.totalVerified} verified dietitian${Number(state.totalVerified) === 1 ? '' : 's'}`
                : 'Verified dietitians'}
            </Text>
          </View>
        </View>
      </View>

      {selectedText ? (
        <View style={styles.selected}>
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={`Open ${selectedText}`}
            onPress={() => router.push(`/dietitians/${selected.dietitianId}`)}
            style={({ pressed }) => [styles.selectedMain, pressed && styles.pressed]}
          >
            <Avatar text={initialsOf(selectedText)} tone="white" size={44} />
            <View style={styles.grow}>
              <Text style={styles.kicker}>Temporarily selected</Text>
              <Text style={styles.selectedName} numberOfLines={1}>{selectedText}</Text>
            </View>
          </Pressable>
          <Pressable accessibilityRole="button" onPress={() => clearSelectedDietitian()} hitSlop={8} style={styles.clearPick}>
            <Text style={styles.clearText}>Clear</Text>
          </Pressable>
        </View>
      ) : null}

      <PillToggle
        options={MODE_OPTIONS}
        value={modeOf(filters)}
        onChange={(value) =>
          applyNow({ ...filters, offersOnline: value === 'Online' ? true : null, offersInPerson: value === 'InPerson' ? true : null })
        }
        disabled={state.status === 'loading'}
      />
      <View style={styles.filterRow}>
        <FilterButton
          iconName="calendar-outline"
          label="Open slots"
          on={filters.hasOpenAvailability === true}
          onPress={() => applyNow({ ...filters, hasOpenAvailability: filters.hasOpenAvailability === true ? null : true })}
        />
        <FilterButton
          iconName="options-outline"
          label={textCount ? `Filters · ${textCount}` : 'More filters'}
          on={textCount > 0}
          onPress={() => {
            setDraft(filters);
            setSheetOpen(true);
          }}
        />
      </View>

      {view.kind === 'loading' ? (
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} />
        </View>
      ) : null}

      {view.kind === 'error' ? (
        <>
          <SoftNote iconName="alert-circle-outline" tone="blush">{view.title}</SoftNote>
          <PillButton title="Try again" onPress={() => load({ force: true })} />
        </>
      ) : null}

      {view.kind === 'empty' ? (
        <View style={styles.empty}>
          <Ionicons name="search-outline" size={22} color={ui.muted} />
          <Text style={styles.name}>{view.title}</Text>
          {view.hint ? <Text style={[styles.meta, styles.centerText]}>{view.hint}</Text> : null}
        </View>
      ) : null}

      {view.kind === 'ready' ? (
        <View style={styles.group}>
          {view.items.map((item, index) => {
            const isSelected = selected?.dietitianId === item.dietitianId;
            return (
              <View key={item.dietitianId}>
                {index ? <View style={styles.divider} /> : null}
                <Pressable
                  accessibilityRole="button"
                  accessibilityLabel={`Open ${item.displayName}`}
                  onPress={() => router.push(`/dietitians/${item.dietitianId}`)}
                  style={({ pressed }) => [styles.row, pressed && styles.pressed]}
                >
                  <Avatar text={initialsOf(item.displayName)} tone={AVATAR_TONES[index % AVATAR_TONES.length]} />
                  <View style={styles.grow}>
                    <Text style={styles.name} numberOfLines={1}>
                      {item.displayName}
                      {isSelected ? <Text style={styles.pickedMark}>  · Selected</Text> : null}
                    </Text>
                    <Text style={styles.meta} numberOfLines={1}>
                      {[item.fullName ? item.specialization : null, item.affiliationLabel].filter(Boolean).join(' · ')}
                    </Text>
                    <Text style={styles.tiny} numberOfLines={1}>
                      {item.priceLabel ? <>Consultation {item.priceLabel}</> : 'Price not published'}
                    </Text>
                  </View>
                  <View style={styles.rowEnd}>
                    <Text style={[styles.next, !item.hasOpenAvailability && styles.nextNone]}>
                      {item.hasOpenAvailability ? 'Open slots' : 'No slots'}
                    </Text>
                    {item.modesLabel ? <Text style={styles.tiny}>{item.modesLabel}</Text> : null}
                  </View>
                </Pressable>
              </View>
            );
          })}
        </View>
      ) : null}

      <BottomSheet visible={sheetOpen} title="More filters" onClose={() => setSheetOpen(false)}>
        <View style={styles.group}>
          {TEXT_FILTERS.map(({ key, placeholder, iconName }, index) => (
            <View key={key}>
              {index ? <View style={styles.divider} /> : null}
              <View style={styles.inputRow}>
                <Ionicons name={iconName} size={16} color={ui.muted} />
                <TextInput
                  accessibilityLabel={placeholder}
                  value={draft[key]}
                  onChangeText={(value) => setDraft((current) => ({ ...current, [key]: value }))}
                  placeholder={placeholder}
                  placeholderTextColor={ui.muted}
                  onSubmitEditing={applyFilters}
                  returnKeyType="search"
                  style={styles.input}
                />
              </View>
            </View>
          ))}
        </View>
        <PillButton title="Apply filters" onPress={applyFilters} />
        <Pressable accessibilityRole="button" onPress={clearFilters} style={({ pressed }) => [styles.clear, pressed && styles.pressed]}>
          <Text style={styles.clearText}>Clear all filters</Text>
        </Pressable>
      </BottomSheet>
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

function FilterButton({ iconName, label, on, onPress }) {
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ selected: on }}
      onPress={onPress}
      style={({ pressed }) => [styles.filterButton, on && styles.filterButtonOn, pressed && styles.pressed]}
    >
      <Ionicons name={on && iconName === 'calendar-outline' ? 'checkmark' : iconName} size={16} color={on ? TONES.sage.ink : ui.ink} />
      <Text style={[styles.filterText, on && styles.filterTextOn]} numberOfLines={1}>{label}</Text>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  center: { paddingVertical: 40, alignItems: 'center' },
  centerText: { textAlign: 'center' },
  pressed: { opacity: 0.8 },
  grow: { flex: 1, gap: 2 },
  hero: { minHeight: 140, paddingVertical: 12, borderRadius: 24, overflow: 'hidden', justifyContent: 'center', borderWidth: 1, borderColor: 'rgba(94,127,82,0.12)' },
  heroBadge: { position: 'absolute', width: 30, height: 30, borderRadius: 10, alignItems: 'center', justifyContent: 'center', shadowColor: '#000', shadowOpacity: 0.06, shadowRadius: 4, shadowOffset: { width: 0, height: 2 }, elevation: 1 },
  heroText: { width: '64%', paddingLeft: 18, gap: 5 },
  heroTitle: { fontFamily: font.bold, fontSize: 19, lineHeight: 24, color: ui.ink, letterSpacing: -0.4 },
  heroSubtitle: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.inkSoft },
  heroCount: { flexDirection: 'row', alignItems: 'center', alignSelf: 'flex-start', gap: 4, marginTop: 2, paddingHorizontal: 9, paddingVertical: 3, borderRadius: 999, backgroundColor: 'rgba(255,255,255,0.85)', borderWidth: 1, borderColor: ui.sage },
  heroCountText: { fontFamily: font.semibold, fontSize: 11, color: TONES.sage.ink },
  selected: { flexDirection: 'row', alignItems: 'center', gap: 8, backgroundColor: ui.sage, borderRadius: 22, paddingVertical: 12, paddingLeft: 12, paddingRight: 8 },
  selectedMain: { flex: 1, flexDirection: 'row', alignItems: 'center', gap: 12 },
  kicker: { fontFamily: font.medium, fontSize: 12, color: ui.inkSoft },
  selectedName: { fontFamily: font.bold, fontSize: 16, color: ui.ink },
  clearPick: { paddingHorizontal: 10, paddingVertical: 8 },
  filterRow: { flexDirection: 'row', gap: 8 },
  filterButton: {
    flex: 1,
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'center',
    gap: 6,
    borderRadius: 999,
    borderWidth: 1,
    borderColor: ui.line,
    backgroundColor: ui.card,
    paddingVertical: 10,
  },
  filterButtonOn: { backgroundColor: ui.sage, borderColor: ui.sageTrack },
  filterText: { fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  filterTextOn: { color: TONES.sage.ink },
  clear: { alignSelf: 'center', paddingVertical: 10 },
  clearText: { fontFamily: font.semibold, fontSize: 14, color: ui.sageInk },
  group: { backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, paddingHorizontal: 12 },
  divider: { height: 1, backgroundColor: ui.line },
  row: { flexDirection: 'row', alignItems: 'center', gap: 10, paddingVertical: 12 },
  rowEnd: { alignItems: 'flex-end', gap: 2, maxWidth: 110 },
  avatar: { alignItems: 'center', justifyContent: 'center' },
  avatarText: { fontFamily: font.bold },
  name: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  pickedMark: { fontFamily: font.semibold, fontSize: 12, color: TONES.sage.ink },
  meta: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  tiny: { fontFamily: font.regular, fontSize: 11, color: ui.muted },
  next: { fontFamily: font.semibold, fontSize: 12, color: TONES.sage.ink },
  nextNone: { color: ui.muted, fontFamily: font.regular },
  empty: { alignItems: 'center', gap: 6, paddingVertical: 28, paddingHorizontal: 12 },
  inputRow: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  input: { flex: 1, paddingVertical: 13, fontFamily: font.regular, fontSize: 14, color: ui.ink },
});
