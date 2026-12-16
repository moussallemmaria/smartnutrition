import { router, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { getDietitian } from '../../api/dietitians';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  clearSelectedDietitian,
  getSelectedDietitian,
  setSelectedDietitian,
} from '../../lib/dietitianSelection';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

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
        setState({
          status: 'error',
          message: { kind: 'error', title: 'No dietitian was selected.' },
        });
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
      setState({
        status: 'error',
        message: {
          kind: 'error',
          title: error?.message || 'That dietitian profile could not be loaded.',
        },
      });
    }
  }, [expired, id]);

  useEffect(() => {
    load();
  }, [load]);

  const back = () => (router.canGoBack() ? router.back() : router.replace('/dietitians'));
  const profile = state.profile;
  const isSelected = selectedId && profile && selectedId === profile.dietitianId;

  const onSelect = () => {
    if (!profile) return;
    setSelectedDietitian(profile);
    setSelectedId(profile.dietitianId);
  };

  const onClear = () => {
    clearSelectedDietitian();
    setSelectedId(null);
  };

  return (
    <ScreenShell title="Dietitian profile" onBack={back}>
      {state.status === 'loading' ? <ActivityIndicator color={colors.focus} style={{ marginTop: 24 }} /> : null}

      {state.status === 'error' ? (
        <View style={{ gap: 12, marginTop: 12 }}>
          <MessageBox kind="error" title={state.message?.title || 'Profile unavailable'} />
          <PrimaryButton title="Retry" onPress={() => load({ force: true })} showArrow={false} />
        </View>
      ) : null}

      {state.status === 'ready' && profile ? (
        <View style={styles.stack}>
          <View style={styles.hero}>
            <Text style={styles.name}>{profile.displayName}</Text>
            {profile.specialization ? <Text style={styles.muted}>{profile.specialization}</Text> : null}
            <Text style={styles.badge}>Verified</Text>
          </View>

          <Info label="Languages" value={profile.languagesLabel} />
          <Info label="Modes" value={profile.modesLabel} />
          <Info label="Clinic" value={profile.clinicName || 'Independent dietitian'} />
          <Info label="Clinic address" value={profile.clinicAddress} />
          <Info label="Consultation price" value={profile.priceLabel} />

          <Text style={styles.section}>Upcoming open availability</Text>
          {profile.upcomingAvailability?.length ? (
            profile.upcomingAvailability.map((window) => (
              <View key={`${window.startsAt}-${window.endsAt}`} style={styles.window}>
                <Text style={styles.meta}>{window.mode}</Text>
                <Text style={styles.muted}>
                  {formatWindow(window.startsAt)} → {formatWindow(window.endsAt)}
                </Text>
              </View>
            ))
          ) : (
            <Text style={styles.muted}>
              No genuinely free upcoming availability is listed. Open windows that overlap a pending
              or booked appointment stay hidden.
            </Text>
          )}

          <PrimaryButton
            title="Book an appointment"
            onPress={() =>
              router.push(
                `/appointments/book?dietitianId=${profile.dietitianId}` +
                  `&offersOnline=${profile.offersOnline === true ? '1' : '0'}` +
                  `&offersInPerson=${profile.offersInPerson === true ? '1' : '0'}`,
              )
            }
            showArrow={false}
          />

          <Text style={styles.notice}>
            Booking uses open availability and requires the deposit step. Temporary selection below is
            still browsing-only and does not create a client relationship.
          </Text>

          {isSelected ? (
            <>
              <MessageBox kind="success" title="Temporarily selected for this browsing session." />
              <GhostButton title="Clear temporary selection" onPress={onClear} />
              <PrimaryButton
                title="Choose a different dietitian"
                onPress={() => router.replace('/dietitians')}
                showArrow={false}
              />
            </>
          ) : (
            <PrimaryButton title="Select this dietitian" onPress={onSelect} showArrow={false} />
          )}
        </View>
      ) : null}
    </ScreenShell>
  );
}

function Info({ label, value }) {
  if (value == null || value === '') return null;
  return (
    <View style={styles.info}>
      <Text style={styles.infoLabel}>{label}</Text>
      <Text style={styles.infoValue}>{value}</Text>
    </View>
  );
}

function formatWindow(value) {
  try {
    return new Date(value).toLocaleString();
  } catch {
    return String(value);
  }
}

const styles = StyleSheet.create({
  stack: {
    gap: 12,
    marginTop: 8,
  },
  hero: {
    backgroundColor: colors.lavender,
    borderRadius: radius.card,
    padding: 16,
    gap: 4,
  },
  name: {
    fontSize: 22,
    fontWeight: '700',
    color: colors.text,
  },
  muted: {
    color: colors.muted,
    fontSize: 13,
    lineHeight: 18,
  },
  badge: {
    marginTop: 8,
    alignSelf: 'flex-start',
    backgroundColor: colors.white,
    borderRadius: radius.pill,
    paddingHorizontal: 10,
    paddingVertical: 4,
    fontSize: 12,
    fontWeight: '600',
    color: colors.success,
  },
  section: {
    marginTop: 8,
    fontSize: 15,
    fontWeight: '700',
    color: colors.text,
  },
  window: {
    backgroundColor: colors.white,
    borderRadius: radius.tile,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 12,
    gap: 2,
  },
  meta: {
    color: colors.text,
    fontWeight: '600',
    fontSize: 14,
  },
  info: {
    backgroundColor: colors.white,
    borderRadius: radius.tile,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 12,
  },
  infoLabel: {
    fontSize: 12,
    color: colors.muted,
  },
  infoValue: {
    marginTop: 2,
    fontSize: 15,
    color: colors.text,
    fontWeight: '600',
  },
  notice: {
    fontSize: 13,
    lineHeight: 18,
    color: colors.muted,
  },
});
