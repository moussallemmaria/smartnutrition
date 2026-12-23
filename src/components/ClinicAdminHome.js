import Ionicons from '@expo/vector-icons/Ionicons';
import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { getClinicDashboard } from '../api/clinicAdmin';
import {
  CLINIC_SECTIONS,
  chooseClinic,
  describeHubState,
  overviewRows,
  plannedLabel,
} from '../lib/clinicAdminUi';
import { displayFirstName, formatToday } from '../lib/homeToday';
import { clearSession } from '../session';
import { font, ui } from '../theme';
import { Chip, IconBadge, PillButton, PillToggle, Tile, TileLabel, TONES } from './modern';
import { ScreenShell } from './ScreenShell';
import { MessageBox } from './ui';

// The clinic chosen on the dashboard, kept while the app runs so Home reopens on the same clinic.
let rememberedClinicId = null;

/**
 * FR-071 clinic administrator Home. Replaces the Regular User Today screen for this role. Shows the managed clinic,
 * overview counts computed by the server, and entry points; requirements not built yet are labelled, not faked.
 */
export function ClinicAdminHome({ session, clinics, onRetry }) {
  const [clinicId, setClinicId] = useState(() => chooseClinic(clinics, rememberedClinicId)?.clinicId ?? null);
  const [state, setState] = useState({ loading: true, dashboard: null, error: null });
  const generation = useRef(0);
  const hub = describeHubState({ loading: false, error: null, clinics });

  const loadDashboard = useCallback(async () => {
    if (!clinicId) return;
    const run = ++generation.current;
    setState((current) => ({ ...current, loading: !current.dashboard || current.dashboard.clinic.clinicId !== clinicId, error: null }));
    const result = await getClinicDashboard(session.accessToken, clinicId);
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await clearSession();
      router.replace('/sign-in?expired=1');
      return;
    }
    setState({ loading: false, dashboard: result.ok ? result.dashboard : null, error: result.ok ? null : result });
  }, [clinicId, session.accessToken]);

  useFocusEffect(
    useCallback(() => {
      loadDashboard();
    }, [loadDashboard]),
  );

  const name = session?.user?.fullName || session?.user?.FullName || null;
  const firstName = displayFirstName(name);
  const header = (
    <View style={styles.hero}>
      <Text style={styles.date}>{formatToday()}</Text>
      <Text style={styles.title} accessibilityRole="header">
        {firstName ? `Hi ${firstName}` : 'Welcome back'}
      </Text>
      <Text style={styles.subtitle}>Clinic administrator workspace.</Text>
    </View>
  );

  if (hub.kind === 'noClinic') {
    return (
      <ScreenShell variant="modern">
        {header}
        <Tile tone="sand" style={styles.card}>
          <TileLabel tone="sand">{hub.title}</TileLabel>
          <Text style={styles.cardBody}>{hub.body}</Text>
          <PillButton title="Try again" onPress={onRetry} light />
        </Tile>
        <EntryTile section={CLINIC_SECTIONS.find((item) => item.key === 'payments')} />
        <ProfileTile />
      </ScreenShell>
    );
  }

  const selectClinic = (value) => {
    rememberedClinicId = value;
    setClinicId(value);
  };
  const dashboard = state.dashboard?.clinic.clinicId === clinicId ? state.dashboard : null;

  return (
    <ScreenShell variant="modern">
      {header}
      {clinics.length > 1 ? (
        <View style={styles.switcher}>
          <Text style={styles.switcherLabel}>Your clinics</Text>
          <PillToggle
            options={clinics.map((clinic) => ({ value: clinic.clinicId, label: clinic.name }))}
            value={clinicId}
            onChange={selectClinic}
          />
        </View>
      ) : null}

      {state.loading && !dashboard ? (
        <View style={styles.center}>
          <ActivityIndicator color={ui.ink} accessibilityLabel="Loading your clinic" />
        </View>
      ) : null}

      {state.error && !dashboard ? (
        <>
          <MessageBox {...state.error} />
          <PillButton title="Try again" onPress={loadDashboard} />
        </>
      ) : null}

      {dashboard ? (
        <>
          <Tile tone="sage" style={styles.card}>
            <TileLabel tone="sage">Your clinic</TileLabel>
            <Text style={styles.clinicName} accessibilityRole="header">
              {dashboard.clinic.name}
            </Text>
            <View style={styles.addressRow}>
              <Ionicons name="location-outline" size={15} color={TONES.sage.ink} />
              <Text style={styles.cardBody}>{dashboard.clinic.address || 'No address added yet'}</Text>
            </View>
            <PillButton
              title="Edit clinic information"
              onPress={() => router.push({ pathname: '/clinic/edit', params: { clinicId } })}
            />
          </Tile>

          <View style={styles.statsRow} accessibilityLabel="Clinic overview">
            {overviewRows(dashboard.overview).map((row) => (
              <Tile key={row.key} tone="white" style={styles.stat}>
                <Text style={styles.statLabel}>{row.label}</Text>
                <Text style={styles.statValue}>{row.value}</Text>
                <Text style={styles.statDetail}>{row.detail}</Text>
              </Tile>
            ))}
          </View>

          <Text style={styles.sectionTitle} accessibilityRole="header">
            Manage
          </Text>
          {CLINIC_SECTIONS.filter((section) => section.key !== 'information').map((section) => (
            <EntryTile key={section.key} section={section} clinicId={clinicId} />
          ))}
          <ProfileTile />
        </>
      ) : null}
    </ScreenShell>
  );
}

function EntryTile({ section, clinicId }) {
  if (!section) return null;
  const planned = plannedLabel(section);
  const open = () => router.push(clinicId && section.route !== '/payments' ? { pathname: section.route, params: { clinicId } } : section.route);
  return (
    <Tile
      tone={section.available ? section.tone : 'white'}
      style={[styles.entry, !section.available && styles.entryPlanned]}
      onPress={section.available ? open : undefined}
      accessibilityLabel={section.available ? `Open ${section.title}` : undefined}
    >
      <View style={styles.entryRow}>
        <IconBadge iconName={section.iconName} tone={section.available ? 'white' : 'sand'} />
        <View style={styles.entryText}>
          <Text style={styles.entryTitle}>{section.title}</Text>
          <Text style={styles.cardBody}>{section.body}</Text>
          {planned ? (
            <View style={styles.plannedChip}>
              <Chip label={planned} tone="sand" />
            </View>
          ) : null}
        </View>
        {section.available ? <Ionicons name="chevron-forward" size={18} color={ui.muted} /> : null}
      </View>
    </Tile>
  );
}

function ProfileTile() {
  return (
    <Tile tone="white" style={styles.entry} onPress={() => router.push('/profile')} accessibilityLabel="Open Profile">
      <View style={styles.entryRow}>
        <IconBadge iconName="person-outline" tone="mist" />
        <View style={styles.entryText}>
          <Text style={styles.entryTitle}>Profile</Text>
          <Text style={styles.cardBody}>Account details and sign-in methods.</Text>
        </View>
        <Ionicons name="chevron-forward" size={18} color={ui.muted} />
      </View>
    </Tile>
  );
}

const styles = StyleSheet.create({
  center: { paddingVertical: 60, alignItems: 'center' },
  hero: { gap: 6, paddingTop: 4, paddingBottom: 8 },
  date: { fontFamily: font.medium, fontSize: 12, color: ui.muted },
  title: { fontFamily: font.heavy, fontSize: 30, color: ui.ink, letterSpacing: -0.8, lineHeight: 36 },
  subtitle: { fontFamily: font.regular, fontSize: 14, lineHeight: 20, color: ui.inkSoft },
  switcher: { gap: 6, marginTop: 4 },
  switcherLabel: { fontFamily: font.bold, fontSize: 12, color: ui.muted, textTransform: 'uppercase', letterSpacing: 0.6 },
  card: { gap: 8, paddingVertical: 14, paddingHorizontal: 14, marginTop: 10 },
  clinicName: { fontFamily: font.heavy, fontSize: 22, color: ui.ink, letterSpacing: -0.4 },
  addressRow: { flexDirection: 'row', alignItems: 'center', gap: 6 },
  cardBody: { fontFamily: font.regular, fontSize: 13, lineHeight: 18, color: ui.inkSoft, flexShrink: 1 },
  statsRow: { flexDirection: 'row', gap: 10, marginTop: 10 },
  stat: { flex: 1, gap: 2, paddingVertical: 12, paddingHorizontal: 12 },
  statLabel: { fontFamily: font.bold, fontSize: 12, color: ui.muted },
  statValue: { fontFamily: font.heavy, fontSize: 28, color: ui.ink },
  statDetail: { fontFamily: font.regular, fontSize: 12, color: ui.inkSoft },
  sectionTitle: { fontFamily: font.bold, fontSize: 16, color: ui.ink, marginTop: 18 },
  entry: { paddingVertical: 12, paddingHorizontal: 12, marginTop: 8 },
  entryPlanned: { opacity: 0.85 },
  entryRow: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  entryText: { flex: 1, gap: 2 },
  entryTitle: { fontFamily: font.bold, fontSize: 15, color: ui.ink },
  plannedChip: { flexDirection: 'row', marginTop: 4 },
});
