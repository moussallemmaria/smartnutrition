import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { getDietitianProfile, updateDietitianProfile } from '../../api/dietitianApplications';
import { ModeToggle } from '../../components/ModeToggle';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { LIMITS, MESSAGES, modesLabel, validateProfileUpdate } from '../../lib/dietitianApplicationUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

/**
 * FR-076 the dietitian's own professional profile: "Independent dietitian" or "Member of {clinic}", the verification
 * status, and the fields a Verified dietitian may change (specialization, languages, visit modes). Role,
 * verification, clinic and review history are shown or decided by the server only; clinic membership is changed by
 * the clinic administrator.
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
      setState({ loading: false, profile: result.value, error: null });
      setEditing(null);
      setMessage({ kind: 'success', title: 'Your professional profile was saved.' });
    } finally {
      setBusy(false);
    }
  };

  return (
    <ScreenShell title="Professional profile" onBack={back}>
      {state.loading && !profile ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading your profile" /> : null}
      {state.error ? (
        <>
          <MessageBox kind={state.error.kind || 'danger'} title={state.error.title || MESSAGES.profileLoadFailed} />
          <GhostButton title="Try again" onPress={load} />
        </>
      ) : null}
      {message ? <MessageBox kind={message.kind} title={message.title} errors={message.errors} /> : null}

      {profile ? (
        <>
          <View style={[styles.card, styles.cardHighlighted]} accessible accessibilityLabel={`${profile.affiliationLabel}. ${profile.verificationStatus}.`}>
            <Text style={styles.name}>{profile.fullName}</Text>
            <Text style={styles.affiliation}>{profile.affiliationLabel}</Text>
            <View style={styles.badges}>
              <Text style={[styles.tag, profile.verificationStatus === 'Verified' ? styles.tagVerified : styles.tagPending]}>
                {profile.verificationStatus}
              </Text>
            </View>
            <Text style={styles.detail}>
              {profile.affiliation === 'Independent'
                ? 'You work without a clinic. A clinic administrator can add you to their clinic.'
                : 'Your clinic administrator manages your clinic membership.'}
            </Text>
          </View>

          {!editing ? (
            <View style={styles.card}>
              <Row label="Specialization" value={profile.specialization || 'Not set'} />
              <Row label="Languages" value={profile.languages.join(', ') || 'Not set'} />
              <Row label="Visit modes" value={modesLabel(profile)} />
            </View>
          ) : null}

          {!profile.canEdit ? (
            <MessageBox kind="warning" title="Your account must be verified before you can change your professional profile." />
          ) : null}
          {profile.canEdit && !editing ? <PrimaryButton title="Edit professional details" onPress={startEdit} /> : null}

          {editing ? (
            <>
              <Field label="Specialization" value={editing.specialization} onChangeText={set('specialization')} error={errors.specialization}
                maxLength={LIMITS.specializationMax} editable={!busy} />
              <Field label="Languages" value={editing.languages} onChangeText={set('languages')} error={errors.languages}
                hint="Separate languages with commas." editable={!busy} />
              <Text style={styles.subhead}>Visit modes</Text>
              <View style={styles.toggles}>
                <ModeToggle label="Online" value={editing.offersOnline} onChange={set('offersOnline')} disabled={busy} />
                <ModeToggle label="In person" value={editing.offersInPerson} onChange={set('offersInPerson')} disabled={busy} />
              </View>
              {errors.modes ? <Text style={styles.error}>{errors.modes}</Text> : null}
              <PrimaryButton title="Save" onPress={save} loading={busy} disabled={busy} />
              <GhostButton title="Cancel" onPress={() => { setEditing(null); setErrors({}); }} disabled={busy} />
            </>
          ) : null}
        </>
      ) : null}
    </ScreenShell>
  );
}

function Row({ label, value }) {
  return (
    <View style={styles.line} accessible accessibilityLabel={`${label}: ${value}`}>
      <Text style={styles.lineLabel}>{label}</Text>
      <Text style={styles.lineValue}>{value}</Text>
    </View>
  );
}

const styles = StyleSheet.create({
  name: { fontSize: 18, fontWeight: '700', color: colors.text },
  affiliation: { fontSize: 15, fontWeight: '600', color: colors.text },
  subhead: { fontSize: 13, fontWeight: '700', color: colors.muted, marginTop: 4 },
  detail: { fontSize: 13, lineHeight: 18, color: colors.muted },
  error: { fontSize: 13, color: colors.warning },
  card: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.input, padding: 12, gap: 6, marginVertical: 4, backgroundColor: colors.white },
  cardHighlighted: { borderColor: colors.focus },
  badges: { flexDirection: 'row', gap: 8 },
  tag: { fontSize: 12, fontWeight: '700', color: colors.text, borderRadius: radius.pill, paddingHorizontal: 8, paddingVertical: 2, overflow: 'hidden' },
  tagVerified: { backgroundColor: colors.green },
  tagPending: { backgroundColor: colors.yellow, color: colors.warning },
  line: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'baseline', gap: 12 },
  lineLabel: { flexShrink: 0, fontSize: 14, color: colors.text },
  lineValue: { flexShrink: 1, fontSize: 14, fontWeight: '700', color: colors.text, textAlign: 'right' },
  toggles: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginVertical: 6 },
});
