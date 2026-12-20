import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, Image, Pressable, StyleSheet, Text, View } from 'react-native';
import { getDietitianProfile } from '../../api/dietitians';
import { ScreenShell } from '../../components/ScreenShell';
import { PillButton, TONES } from '../../components/modern';
import { MessageBox } from '../../components/ui';
import { displayName, formatSlot, formatSlotMode, initialsOf, shortPrice } from '../../lib/dietitianUi';
import { clearSelectedDietitian, loadSelectedDietitian, saveSelectedDietitian } from '../../selectedDietitianStore';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

const HERO = require('../../../assets/images/dietitians/desk.jpg');

function visitsLabel(dietitian) {
  if (dietitian.offersOnline && dietitian.offersInPerson) return 'Both';
  if (dietitian.offersOnline) return 'Online';
  if (dietitian.offersInPerson) return 'In person';
  return '—';
}

// FR-060. One verified dietitian's profile, with the option to select them.
// Redesigned 2026-12-20: photo header, info tiles, open times as pills.
export default function DietitianProfileScreen() {
  const { dietitianId } = useLocalSearchParams();
  const id = Array.isArray(dietitianId) ? dietitianId[0] : dietitianId;
  const [state, setState] = useState({ status: 'loading' });
  const [selectedId, setSelectedId] = useState(null);
  const [notice, setNotice] = useState(null);

  const load = useCallback(async () => {
    const session = await loadSession();
    if (!session) {
      await clearSession();
      router.replace('/sign-in?expired=1');
      return;
    }
    const [result, selected] = await Promise.all([getDietitianProfile(session.accessToken, id), loadSelectedDietitian()]);
    if (result.unauthorized) {
      await clearSession();
      router.replace('/sign-in?expired=1');
      return;
    }
    setSelectedId(selected?.dietitianId ?? null);
    setState(result.ok ? { status: 'ready', profile: result.profile } : { status: 'error', message: result });
  }, [id]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const back = () => (router.canGoBack() ? router.back() : router.replace('/dietitians'));

  if (state.status === 'loading') {
    return (
      <ScreenShell variant="modern" title="Dietitian" onBack={back}>
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} />
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'error') {
    return (
      <ScreenShell
        variant="modern"
        title="Dietitian"
        onBack={back}
        footer={<PillButton title="Back to dietitians" onPress={() => router.replace('/dietitians')} />}
      >
        <MessageBox {...state.message} />
      </ScreenShell>
    );
  }

  const { dietitian, clinicAddress, upcomingAvailability, notes } = state.profile;
  const label = displayName(dietitian);
  const firstName = dietitian.name ? dietitian.name.split(/\s+/)[0] : null;
  const isSelected = selectedId === dietitian.dietitianId;

  const select = async () => {
    const saved = await saveSelectedDietitian({ dietitianId: dietitian.dietitianId, label });
    setSelectedId(saved ? dietitian.dietitianId : null);
    // No success pop-up (2026-12-20): the header shows "Your dietitian" instead.
    setNotice(saved ? null : { kind: 'warning', title: 'This device could not save your choice.' });
  };

  const unselect = async () => {
    await clearSelectedDietitian();
    setSelectedId(null);
    setNotice(null);
  };

  const tiles = [
    { icon: 'cash-outline', tone: 'sand', label: 'Price', value: shortPrice(dietitian) ?? '—' },
    { icon: 'chatbubbles-outline', tone: 'lavender', label: 'Languages', value: dietitian.languages.length ? dietitian.languages.join(', ') : '—' },
    { icon: 'videocam-outline', tone: 'mist', label: 'Visits', value: visitsLabel(dietitian) },
  ];

  return (
    <ScreenShell
      variant="modern"
      title="Dietitian"
      onBack={back}
      footer={
        <View style={styles.footer}>
          {isSelected ? (
            <Pressable accessibilityRole="button" onPress={unselect} style={({ pressed }) => [styles.remove, pressed && styles.pressed]}>
              <Text style={styles.removeText}>Remove selection</Text>
            </Pressable>
          ) : (
            <PillButton title={firstName ? `Choose ${firstName}` : 'Choose this dietitian'} onPress={select} />
          )}
          <Text style={styles.footnote}>Saved on this phone. Booking comes next.</Text>
        </View>
      }
    >
      {notice ? <MessageBox {...notice} /> : null}

      <View style={styles.hero}>
        <Image source={HERO} style={styles.heroImage} resizeMode="cover" accessibilityIgnoresInvertColors />
        <View style={styles.heroCard}>
          <View style={styles.avatar}>
            <Text style={styles.avatarText}>{initialsOf(dietitian)}</Text>
          </View>
          <View style={styles.grow}>
            {isSelected ? (
              <View style={styles.yours}>
                <Ionicons name="checkmark-circle" size={13} color={TONES.sage.ink} />
                <Text style={styles.yoursText}>Your dietitian</Text>
              </View>
            ) : null}
            <Text style={styles.name} numberOfLines={1}>{label}</Text>
            <Text style={styles.meta} numberOfLines={1}>
              {[dietitian.name ? dietitian.specialization : null, dietitian.clinicName].filter(Boolean).join(' · ') || 'Verified dietitian'}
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

      <View style={styles.card}>
        <View style={styles.cardHead}>
          <View style={[styles.icon, { backgroundColor: TONES.blush.bg }]}>
            <Ionicons name="calendar-outline" size={15} color={TONES.blush.ink} />
          </View>
          <Text style={[styles.cardTitle, styles.grow]}>Open times</Text>
          <Text style={styles.tiny}>Next 2 weeks</Text>
        </View>
        {upcomingAvailability.length === 0 ? <Text style={styles.meta}>No open times right now.</Text> : null}
        <View style={styles.slots}>
          {upcomingAvailability.map((slot) => (
            <View key={slot.availabilityId} style={styles.slot}>
              <Text style={styles.slotText}>{formatSlot(slot.startsAt)}</Text>
              <Text style={styles.tiny}>{formatSlotMode(slot.mode)}</Text>
            </View>
          ))}
        </View>
      </View>

      {dietitian.clinicName ? (
        <View style={[styles.card, styles.cardHead]}>
          <View style={[styles.icon, { backgroundColor: TONES.mist.bg }]}>
            <Ionicons name="location-outline" size={15} color={TONES.mist.ink} />
          </View>
          <View style={styles.grow}>
            <Text style={styles.cardTitle}>{dietitian.clinicName}</Text>
            {clinicAddress ? <Text style={styles.meta}>{clinicAddress}</Text> : null}
          </View>
        </View>
      ) : null}

      {notes.map((note) => (
        <Text key={note} style={styles.tiny}>
          {note}
        </Text>
      ))}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  center: { paddingVertical: 60, alignItems: 'center' },
  pressed: { opacity: 0.8 },
  grow: { flex: 1, gap: 2 },
  hero: { height: 190, borderRadius: 24, overflow: 'hidden', backgroundColor: ui.sage, justifyContent: 'flex-end', padding: 10 },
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
  tileValue: { fontFamily: font.bold, fontSize: 14, color: ui.ink },
  card: { backgroundColor: ui.card, borderRadius: 20, borderWidth: 1, borderColor: ui.line, padding: 12, gap: 10 },
  cardHead: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  cardTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  slots: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  slot: { borderRadius: 14, borderWidth: 1, borderColor: ui.line, paddingVertical: 6, paddingHorizontal: 10, gap: 1 },
  slotText: { fontFamily: font.semibold, fontSize: 12, color: ui.ink },
  footer: { gap: 8 },
  remove: { minHeight: 52, borderRadius: 999, borderWidth: 1, borderColor: ui.lineStrong, backgroundColor: ui.card, alignItems: 'center', justifyContent: 'center' },
  removeText: { fontFamily: font.semibold, fontSize: 15, color: ui.ink },
  footnote: { fontFamily: font.regular, fontSize: 11, color: ui.muted, textAlign: 'center' },
});
