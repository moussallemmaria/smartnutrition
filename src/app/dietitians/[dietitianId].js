import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { getDietitianProfile } from '../../api/dietitians';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { displayName, formatModes, formatPrice, formatSlot, formatSlotMode } from '../../lib/dietitianUi';
import { clearSelectedDietitian, loadSelectedDietitian, saveSelectedDietitian } from '../../selectedDietitianStore';
import { clearSession, loadSession } from '../../session';
import { calmColors as colors, calmRadius as radius } from '../../theme';
import { calmSheet } from '../../components/calm';

// FR-060. One verified dietitian's profile, with the option to select them.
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
          <ActivityIndicator color={colors.buttonText} />
        </View>
      </ScreenShell>
    );
  }

  if (state.status === 'error') {
    return (
      <ScreenShell variant="modern" title="Dietitian" onBack={back}>
        <MessageBox {...state.message} />
        <GhostButton title="Back to dietitians" onPress={() => router.replace('/dietitians')} />
      </ScreenShell>
    );
  }

  const { dietitian, clinicAddress, upcomingAvailability, notes } = state.profile;
  const label = displayName(dietitian);
  const isSelected = selectedId === dietitian.dietitianId;

  const select = async () => {
    const saved = await saveSelectedDietitian({ dietitianId: dietitian.dietitianId, label });
    setSelectedId(saved ? dietitian.dietitianId : null);
    setNotice(
      saved
        ? { kind: 'success', title: `${label} is your selected dietitian. Booking an appointment comes next.` }
        : { kind: 'warning', title: 'This device could not save your choice.' },
    );
  };

  const unselect = async () => {
    await clearSelectedDietitian();
    setSelectedId(null);
    setNotice(null);
  };

  return (
    <ScreenShell variant="modern" title={label} subtitle={dietitian.name ? dietitian.specialization : null} onBack={back}>
      {notice ? <MessageBox {...notice} /> : null}

      <View style={styles.card}>
        <Text style={styles.cardTitle}>About</Text>
        <Row label="Specialty" value={dietitian.specialization ?? 'Not listed'} />
        <Row label="Languages" value={dietitian.languages.length ? dietitian.languages.join(', ') : 'Not listed'} />
        <Row label="Visits" value={formatModes(dietitian)} />
        <Row label="Price" value={formatPrice(dietitian)} />
        <Row label="Clinic" value={dietitian.clinicName ? [dietitian.clinicName, clinicAddress].filter(Boolean).join(' · ') : 'Independent'} />
      </View>

      <View style={styles.card}>
        <Text style={styles.cardTitle}>Open times (next 2 weeks)</Text>
        {upcomingAvailability.length === 0 ? <Text style={styles.muted}>No open times right now.</Text> : null}
        {upcomingAvailability.map((slot) => (
          <Text key={slot.availabilityId} style={styles.muted}>
            • {formatSlot(slot.startsAt)} · {formatSlotMode(slot.mode)}
          </Text>
        ))}
      </View>

      {notes.map((note) => (
        <Text key={note} style={styles.muted}>
          {note}
        </Text>
      ))}

      {isSelected ? (
        <>
          <Text style={styles.selected}>✓ Selected dietitian</Text>
          <GhostButton title="Remove selection" onPress={unselect} />
        </>
      ) : (
        <PrimaryButton title="Select this dietitian" onPress={select} showArrow={false} />
      )}
      <Text style={styles.footnote}>
        Your selection is saved on this device. Booking and payment are handled in the next steps.
      </Text>
    </ScreenShell>
  );
}

function Row({ label, value }) {
  return (
    <View style={styles.row}>
      <Text style={styles.rowLabel}>{label}</Text>
      <Text style={styles.rowValue}>{value}</Text>
    </View>
  );
}

const styles = calmSheet({
  center: { paddingVertical: 60, alignItems: 'center' },
  card: {
    backgroundColor: colors.white,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 16,
    gap: 8,
  },
  cardTitle: { fontSize: 17, fontWeight: '800', color: colors.text },
  row: { gap: 2 },
  rowLabel: { fontSize: 12, fontWeight: '700', color: colors.muted, textTransform: 'uppercase' },
  rowValue: { fontSize: 15, color: colors.text },
  muted: { fontSize: 14, lineHeight: 20, color: colors.muted },
  selected: { fontSize: 15, fontWeight: '700', color: colors.success, textAlign: 'center' },
  footnote: { fontSize: 12, lineHeight: 17, color: colors.muted },
});
