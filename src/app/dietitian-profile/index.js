import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import { getDietitianProfile, updateDietitianProfile } from '../../api/dietitianApplications';
import { ScreenShell } from '../../components/ScreenShell';
import { BottomSheet, FilterChips, SoftNote, Tag, TopTitle } from '../../components/calmPage';
import { Avatar, Group, Row, dietitianStyles as ds } from '../../components/dietitianCalm';
import { PillButton } from '../../components/modern';
import { LIMITS, MESSAGES, modesLabel, validateProfileUpdate } from '../../lib/dietitianApplicationUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

const MODE_CHIPS = [
  { value: 'offersOnline', label: 'Online', iconName: 'videocam-outline' },
  { value: 'offersInPerson', label: 'In person', iconName: 'location-outline' },
];

/**
 * FR-076 the dietitian's own professional profile: "Independent dietitian" or "Member of {clinic}", the verification
 * status, and the fields a Verified dietitian may change (specialization, languages, visit modes). Role,
 * verification, clinic and review history are shown or decided by the server only; clinic membership is changed by
 * the clinic administrator.
 * Calm layout 2026-12-23: profile card, three rows, editing in a bottom sheet.
 */
export default function DietitianProfileScreen() {
  const [state, setState] = useState({ loading: true, profile: null, error: null });
  const [editing, setEditing] = useState(null);
  const [errors, setErrors] = useState({});
  const [message, setMessage] = useState(null);
  const [busy, setBusy] = useState(false);
  const generation = useRef(0);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    const run = ++generation.current;
    setState((current) => ({ ...current, loading: true, error: null }));
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    const result = await getDietitianProfile(session.accessToken);
    if (run !== generation.current) return;
    if (result.unauthorized) {
      await expired();
      return;
    }
    setState({ loading: false, profile: result.ok ? result.value : null, error: result.ok ? null : result });
  }, [expired]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const profile = state.profile;

  const startEdit = () => {
    setMessage(null);
    setErrors({});
    setEditing({
      specialization: profile.specialization || '',
      languages: profile.languages.join(', '),
      offersOnline: profile.offersOnline,
      offersInPerson: profile.offersInPerson,
    });
  };

  const set = (key) => (value) => setEditing((current) => ({ ...current, [key]: value }));
  const toggleMode = (key) => setEditing((current) => ({ ...current, [key]: !current[key] }));

  const save = async () => {
    if (busy) return;
    const checked = validateProfileUpdate(editing);
    setErrors(checked.errors);
    if (!checked.ok) return;
    setBusy(true);
    try {
      const session = await loadSession();
      if (!session) {
        await expired();
        return;
      }
      const result = await updateDietitianProfile(session.accessToken, checked.payload);
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setErrors(result.fieldErrors || {});
        setMessage({ kind: result.kind || 'danger', title: result.title, errors: result.errors });
        return;
      }
      // No success pop-up: the sheet closes and the rows show the saved details.
      setState({ loading: false, profile: result.value, error: null });
      setEditing(null);
    } finally {
      setBusy(false);
    }
  };

  const verified = profile?.verificationStatus === 'Verified';

  return (
    <ScreenShell
      variant="modern"
      topTitle={<TopTitle>Professional profile</TopTitle>}
      onBack={back}
      footer={profile?.canEdit ? <PillButton title="Edit professional details" onPress={startEdit} /> : null}
    >
      {state.loading && !profile ? (
        <View style={ds.center}>
          <ActivityIndicator color={ui.ink} accessibilityLabel="Loading your profile" />
        </View>
      ) : null}

      {state.error ? (
        <View style={ds.empty}>
          <Text style={ds.emptyTitle}>{state.error.title || MESSAGES.profileLoadFailed}</Text>
          <PillButton title="Try again" onPress={load} />
        </View>
      ) : null}

      {message && !editing ? <SoftNote iconName="alert-circle-outline" tone="blush">{message.title}</SoftNote> : null}

      {profile ? (
        <>
          <View style={styles.hero} accessible accessibilityLabel={`${profile.affiliationLabel}. ${profile.verificationStatus}.`}>
            <View style={styles.heroShape} />
            <Avatar name={profile.fullName} size={60} index={0} />
            <View style={styles.grow}>
              <Text style={styles.name} numberOfLines={1}>{profile.fullName || '—'}</Text>
              <Text style={ds.muted} numberOfLines={1}>{profile.affiliationLabel}</Text>
              <View style={styles.tags}>
                <Tag label={profile.verificationStatus} tone={verified ? 'sage' : 'sand'} />
              </View>
            </View>
          </View>

          <Group>
            <Row iconName="ribbon-outline" tone="lavender" title="Specialization" subtitle={profile.specialization || '—'} />
            <Row iconName="language-outline" tone="mist" title="Languages" subtitle={profile.languages.join(', ') || '—'} />
            <Row iconName="videocam-outline" tone="sage" title="Visit modes" subtitle={modesLabel(profile)} />
            <Row
              iconName="business-outline"
              tone="sand"
              title={profile.affiliation === 'Independent' ? 'No clinic' : profile.clinicName || 'Clinic'}
              subtitle={
                profile.affiliation === 'Independent'
                  ? 'A clinic administrator can add you to their clinic.'
                  : 'Your clinic administrator manages your clinic membership.'
              }
            />
          </Group>

          {!profile.canEdit ? (
            <SoftNote iconName="time-outline" tone="sand">
              Your account must be verified before you can change your professional profile.
            </SoftNote>
          ) : null}
        </>
      ) : null}

      <BottomSheet visible={Boolean(editing)} title="Edit professional details" onClose={busy ? undefined : () => { setEditing(null); setErrors({}); }}>
        {editing ? (
          <>
            {message ? <SoftNote iconName="alert-circle-outline" tone="blush">{message.title}</SoftNote> : null}
            <Text style={styles.label}>Specialization</Text>
            <TextInput
              accessibilityLabel="Specialization"
              value={editing.specialization}
              onChangeText={set('specialization')}
              maxLength={LIMITS.specializationMax}
              editable={!busy}
              placeholder="e.g. Sports nutrition"
              placeholderTextColor={ui.muted}
              style={[styles.input, errors.specialization && styles.inputError]}
            />
            {errors.specialization ? <Text style={ds.error}>{errors.specialization}</Text> : null}

            <Text style={styles.label}>Languages</Text>
            <TextInput
              accessibilityLabel="Languages"
              value={editing.languages}
              onChangeText={set('languages')}
              editable={!busy}
              placeholder="Arabic, English, French"
              placeholderTextColor={ui.muted}
              style={[styles.input, errors.languages && styles.inputError]}
            />
            {errors.languages ? <Text style={ds.error}>{errors.languages}</Text> : <Text style={ds.tiny}>Separate languages with commas.</Text>}

            <Text style={styles.label}>Visit modes</Text>
            <FilterChips
              options={MODE_CHIPS}
              value={MODE_CHIPS.filter((chip) => editing[chip.value]).map((chip) => chip.value)}
              onChange={toggleMode}
              disabled={busy}
            />
            {errors.modes ? <Text style={ds.error}>{errors.modes}</Text> : null}

            <PillButton title="Save" onPress={save} loading={busy} disabled={busy} />
            <Pressable accessibilityRole="button" onPress={() => { setEditing(null); setErrors({}); }} disabled={busy} style={ds.link}>
              <Text style={ds.linkText}>Cancel</Text>
            </Pressable>
          </>
        ) : null}
      </BottomSheet>
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  hero: { flexDirection: 'row', alignItems: 'center', gap: 14, backgroundColor: ui.lavender, borderRadius: 26, padding: 18, overflow: 'hidden' },
  heroShape: { position: 'absolute', right: -60, top: -40, width: 220, height: 240, borderRadius: 120, backgroundColor: 'rgba(255,255,255,0.45)' },
  grow: { flex: 1, gap: 2 },
  name: { fontFamily: font.bold, fontSize: 20, color: ui.ink, letterSpacing: -0.4 },
  tags: { flexDirection: 'row', gap: 6, marginTop: 4 },
  label: { fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  input: { backgroundColor: ui.card, borderRadius: 16, borderWidth: 1, borderColor: ui.line, paddingHorizontal: 14, paddingVertical: 12, fontFamily: font.regular, fontSize: 14, color: ui.ink },
  inputError: { borderColor: '#E3A5A5' },
});
