import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useState } from 'react';
import { ActivityIndicator, Image, Pressable, StyleSheet, Text, View } from 'react-native';
import { getDietitian } from '../../api/dietitians';
import { ScreenShell } from '../../components/ScreenShell';
import { SoftNote } from '../../components/calmPage';
import { PillButton, TONES } from '../../components/modern';
import { formatSlot, formatSlotMode } from '../../lib/dietitianUi';
import {
  clearSelectedDietitian,
  getSelectedDietitian,
  setSelectedDietitian,
} from '../../lib/dietitianSelection';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

const HERO = require('../../../assets/images/dietitians/desk.jpg');

function initialsOf(text) {
  const parts = String(text || '').trim().split(/\s+/).filter(Boolean);
  if (!parts.length) return 'D';
  return (parts[0][0] + (parts.length > 1 ? parts[parts.length - 1][0] : '')).toUpperCase();
}

function visitsLabel(profile) {
  if (profile.offersOnline && profile.offersInPerson) return 'Online or in person';
  if (profile.offersOnline) return 'Online';
  if (profile.offersInPerson) return 'In person';
  return '—';
}

// FR-060 to FR-063, FR-076. One verified dietitian: info tiles, open times, then
// Book an appointment. Selecting is temporary for this browsing session only.
export default function DietitianProfileScreen() {
  const { dietitianId } = useLocalSearchParams();
  const id = Array.isArray(dietitianId) ? dietitianId[0] : dietitianId;
  const [state, setState] = useState({ status: 'loading' });
  const [selectedId, setSelectedId] = useState(() => getSelectedDietitian()?.dietitianId ?? null);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async ({ force = false } = {}) => {
    setState({ status: 'loading' });
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }
      if (!id) {
        setState({ status: 'error', message: { kind: 'error', title: 'No dietitian was selected.' } });
        return;
      }
      const result = await getDietitian(session.accessToken, id, { force });
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setState({ status: 'error', message: result });
        return;
      }
      setState({ status: 'ready', profile: result.profile });
      setSelectedId(getSelectedDietitian()?.dietitianId ?? null);
    } catch (error) {
      setState({ status: 'error', message: { kind: 'error', title: error?.message || 'That dietitian profile could not be loaded.' } });
    }
  }, [expired, id]);

  useEffect(() => {
    load();
  }, [load]);

  const back = () => (router.canGoBack() ? router.back() : router.replace('/dietitians'));
  const profile = state.profile;
  const isSelected = Boolean(selectedId && profile && selectedId === profile.dietitianId);

  if (state.status === 'loading') {
    return (
      <ScreenShell variant="modern" title="Dietitian" onBack={back}>
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} />
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'error' || !profile) {
    return (
      <ScreenShell variant="modern" title="Dietitian" onBack={back} footer={<PillButton title="Try again" onPress={() => load({ force: true })} />}>
        <SoftNote iconName="alert-circle-outline" tone="blush">{state.message?.title || 'Profile unavailable'}</SoftNote>
      </ScreenShell>
    );
  }

  const onSelect = () => {
    setSelectedDietitian(profile);
    setSelectedId(profile.dietitianId);
  };

  const onClear = () => {
    clearSelectedDietitian();
    setSelectedId(null);
  };

  const book = () =>
    router.push(
      `/appointments/book?dietitianId=${profile.dietitianId}` +
        `&offersOnline=${profile.offersOnline === true ? '1' : '0'}` +
        `&offersInPerson=${profile.offersInPerson === true ? '1' : '0'}`,
    );

  const tiles = [
    { label: 'Price', value: profile.priceLabel ?? '—', icon: 'pricetag-outline', tone: 'sand' },
    { label: 'Visits', value: visitsLabel(profile), icon: 'videocam-outline', tone: 'lavender' },
    { label: 'Languages', value: profile.languagesLabel ?? '—', icon: 'chatbubbles-outline', tone: 'mist' },
  ];
  const windows = profile.upcomingAvailability ?? [];

  return (
    <ScreenShell
      variant="modern"
      title="Dietitian"
      onBack={back}
      footer={
        <View style={styles.footer}>
          <PillButton title="Book an appointment" onPress={book} />
          {isSelected ? (
            <Pressable accessibilityRole="button" onPress={onClear} style={({ pressed }) => [styles.link, pressed && styles.pressed]}>
              <Text style={styles.linkText}>Clear temporary selection</Text>
            </Pressable>
          ) : (
            <Pressable accessibilityRole="button" onPress={onSelect} style={({ pressed }) => [styles.link, pressed && styles.pressed]}>
              <Text style={styles.linkText}>Select this dietitian</Text>
            </Pressable>
          )}
        </View>
      }
    >
      <View style={styles.hero}>
        <Image source={HERO} style={styles.heroImage} resizeMode="cover" accessibilityIgnoresInvertColors />
        <View style={styles.heroCard}>
          <View style={styles.avatar}>
            <Text style={styles.avatarText}>{initialsOf(profile.displayName)}</Text>
          </View>
          <View style={styles.grow}>
            <View style={styles.yours}>
              <Ionicons name={isSelected ? 'checkmark-circle' : 'shield-checkmark-outline'} size={13} color={TONES.sage.ink} />
              <Text style={styles.yoursText}>{isSelected ? 'Temporarily selected' : 'Verified'}</Text>
            </View>
            <Text style={styles.name} numberOfLines={1}>{profile.displayName}</Text>
            <Text style={styles.meta} numberOfLines={1}>
              {[profile.fullName ? profile.specialization : null, profile.clinicName || 'Independent dietitian'].filter(Boolean).join(' · ')}
            </Text>
          </View>
        </View>
      </View>

      <View style={styles.tiles}>
        {tiles.map((tile) => (
          <View key={tile.label} style={styles.tile}>
            <View style={[styles.icon, { backgroundColor: TONES[tile.tone].bg }]}>
              <Ionicons name={tile.icon} size={15} color={TONES[tile.tone].ink} />
            </View>
            <Text style={styles.tiny}>{tile.label}</Text>
            <Text style={styles.tileValue} numberOfLines={2}>{tile.value}</Text>
          </View>
        ))}
      </View>

      {profile.clinicAddress ? (
        <View style={styles.addressRow}>
          <View style={[styles.icon, { backgroundColor: TONES.sage.bg }]}>
            <Ionicons name="location-outline" size={15} color={TONES.sage.ink} />
          </View>
          <Text style={[styles.meta, styles.grow]} numberOfLines={2}>{profile.clinicAddress}</Text>
        </View>
      ) : null}

      <View style={styles.card}>
        <View style={styles.cardHead}>
          <View style={[styles.icon, { backgroundColor: TONES.blush.bg }]}>
            <Ionicons name="calendar-outline" size={15} color={TONES.blush.ink} />
          </View>
          <Text style={[styles.cardTitle, styles.grow]}>Open times</Text>
        </View>
        {windows.length === 0 ? (
          <Text style={styles.meta}>No free times listed right now. Times that overlap a booked visit stay hidden.</Text>
        ) : (
          <View style={styles.slots}>
            {windows.slice(0, 6).map((window) => (
              <View key={`${window.startsAt}-${window.endsAt}`} style={styles.slot}>
                <Text style={styles.slotText}>{formatSlot(window.startsAt) ?? '—'}</Text>
                <Text style={styles.tiny}>{formatSlotMode(window.mode)}</Text>
              </View>
            ))}
          </View>
        )}
      </View>

      <Text style={styles.footnote}>
        Booking needs a deposit. Selecting is temporary for this session and does not make you a client.
      </Text>
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  center: { paddingVertical: 60, alignItems: 'center' },
  pressed: { opacity: 0.8 },
  grow: { flex: 1, gap: 2 },
  hero: { height: 170, borderRadius: 24, overflow: 'hidden', backgroundColor: ui.sage, justifyContent: 'flex-end', padding: 10 },
  heroImage: { position: 'absolute', top: 0, left: 0, width: '100%', height: '100%' },
  heroCard: { flexDirection: 'row', alignItems: 'center', gap: 10, backgroundColor: ui.card, borderRadius: 18, padding: 10 },
  avatar: { width: 46, height: 46, borderRadius: 23, backgroundColor: ui.sage, alignItems: 'center', justifyContent: 'center' },
  avatarText: { fontFamily: font.bold, fontSize: 16, color: ui.sageInk },
  yours: { flexDirection: 'row', alignItems: 'center', gap: 4 },
  yoursText: { fontFamily: font.semibold, fontSize: 11, color: TONES.sage.ink },
  name: { fontFamily: font.bold, fontSize: 17, color: ui.ink },
  meta: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  tiny: { fontFamily: font.regular, fontSize: 11, color: ui.muted },
  tiles: { flexDirection: 'row', gap: 8 },
  tile: { flex: 1, backgroundColor: ui.card, borderRadius: 18, borderWidth: 1, borderColor: ui.line, padding: 10, gap: 4 },
  icon: { width: 28, height: 28, borderRadius: 14, alignItems: 'center', justifyContent: 'center' },
  tileValue: { fontFamily: font.bold, fontSize: 13, color: ui.ink },
  addressRow: { flexDirection: 'row', alignItems: 'center', gap: 10, backgroundColor: ui.card, borderRadius: 18, borderWidth: 1, borderColor: ui.line, padding: 10 },
  card: { backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, padding: 12, gap: 10 },
  cardHead: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  cardTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  slots: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  slot: { borderRadius: 14, borderWidth: 1, borderColor: ui.line, paddingVertical: 6, paddingHorizontal: 10, gap: 1 },
  slotText: { fontFamily: font.semibold, fontSize: 12, color: ui.ink },
  footer: { gap: 4 },
  link: { alignSelf: 'center', paddingVertical: 8, paddingHorizontal: 16 },
  linkText: { fontFamily: font.semibold, fontSize: 14, color: ui.sageInk },
  footnote: { fontFamily: font.regular, fontSize: 11, color: ui.muted, textAlign: 'center' },
});
