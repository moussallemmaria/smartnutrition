import { router } from 'expo-router';
import { useState } from 'react';
import { StyleSheet, Text, View } from 'react-native';
import { signUp } from '../../api/auth';
import { submitDietitianApplication } from '../../api/dietitianApplications';
import { ModeToggle } from '../../components/ModeToggle';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { saveApplicationDraft } from '../../lib/dietitianApplicationDraftStore';
import { LIMITS, MESSAGES, validateApplication } from '../../lib/dietitianApplicationUi';
import { saveSession } from '../../session';
import { colors } from '../../theme';
import { normalizeAuthEmail, validateSignUp } from '../../validation';

/**
 * FR-076 "Register as a Dietitian". Creates a NEW, separate SmartNutrition sign-in through the usual sign-up and
 * e-mail confirmation, then sends one application with the professional details. The application grants nothing
 * until a System Administrator approves it. An e-mail already used by a personal account cannot be used here.
 */
export default function RegisterDietitian() {
  const [account, setAccount] = useState({ fullName: '', email: '', password: '', confirmPassword: '' });
  const [details, setDetails] = useState({ specialization: '', languages: '', offersOnline: false, offersInPerson: false, professionalDescription: '' });
  const [errors, setErrors] = useState({});
  const [message, setMessage] = useState(null);
  const [busy, setBusy] = useState(false);
  const [done, setDone] = useState(null);

  const setA = (key) => (value) => setAccount((current) => ({ ...current, [key]: value }));
  const setD = (key) => (value) => setDetails((current) => ({ ...current, [key]: value }));

  const submit = async () => {
    if (busy) return;
    const values = { ...account, fullName: account.fullName.trim(), email: normalizeAuthEmail(account.email) };
    const accountErrors = validateSignUp(values);
    const checked = validateApplication({ ...details, fullName: values.fullName });
    const nextErrors = { ...accountErrors, ...(checked.ok ? {} : checked.errors) };
    setErrors(nextErrors);
    setMessage(null);
    if (Object.keys(nextErrors).length > 0) {
      setMessage({ kind: 'warning', title: 'Check the highlighted fields.' });
      return;
    }

    setBusy(true);
    try {
      const result = await signUp(values);
      setAccount((current) => ({ ...current, password: '', confirmPassword: '' }));
      if (!result.ok) {
        setErrors(result.fieldErrors || {});
        setMessage({ kind: result.kind || 'danger', title: result.title, errors: result.errors });
        return;
      }
      if (result.session) {
        await saveSession(result.session);
        const sent = await submitDietitianApplication(result.session.accessToken, checked.payload);
        if (!sent.ok) await saveApplicationDraft(values.email, checked.payload);
        router.replace('/dietitian-application');
        return;
      }
      // E-mail confirmation required: keep the details on this device until the first sign-in.
      await saveApplicationDraft(values.email, checked.payload);
      setDone({ email: values.email });
    } finally {
      setBusy(false);
    }
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/welcome'));

  if (done) {
    return (
      <ScreenShell title="Confirm your e-mail" onBack={back}>
        <MessageBox kind="success" title="Your dietitian sign-in was created." />
        <Text style={styles.lead}>
          We sent a confirmation link to {done.email}. Open it, then sign in with this e-mail. Your professional
          details are kept on this device and you can send the application right after signing in.
        </Text>
        <PrimaryButton title="Go to sign in" onPress={() => router.replace('/sign-in')} />
      </ScreenShell>
    );
  }

  return (
    <ScreenShell title="Register as a Dietitian" onBack={back}>
      <Text style={styles.lead}>
        Create a separate dietitian account. A System Administrator reviews every application before dietitian tools
        are unlocked. {MESSAGES.separateAccount}
      </Text>

      <Text style={styles.section}>Account</Text>
      <Field label="Full name" value={account.fullName} onChangeText={setA('fullName')} error={errors.fullName}
        autoCapitalize="words" autoComplete="name" maxLength={LIMITS.nameMax} editable={!busy} />
      <Field label="E-mail address" value={account.email} onChangeText={setA('email')} error={errors.email}
        keyboardType="email-address" autoCapitalize="none" autoCorrect={false} autoComplete="email" maxLength={254} editable={!busy} />
      <Field label="Password" value={account.password} onChangeText={setA('password')} error={errors.password}
        hint="At least 8 characters." secureTextEntry autoCapitalize="none" autoComplete="new-password" maxLength={72} editable={!busy} />
      <Field label="Confirm password" value={account.confirmPassword} onChangeText={setA('confirmPassword')} error={errors.confirmPassword}
        secureTextEntry autoCapitalize="none" autoComplete="new-password" maxLength={72} editable={!busy} />

      <Text style={styles.section}>Professional details</Text>
      <Field label="Specialization" value={details.specialization} onChangeText={setD('specialization')} error={errors.specialization}
        placeholder="Clinical nutrition" maxLength={LIMITS.specializationMax} editable={!busy} />
      <Field label="Languages" value={details.languages} onChangeText={setD('languages')} error={errors.languages}
        hint="Separate languages with commas, for example: English, Arabic." placeholder="English, Arabic" editable={!busy} />
      <Text style={styles.subhead}>Visit modes</Text>
      <View style={styles.toggles}>
        <ModeToggle label="Online" value={details.offersOnline} onChange={setD('offersOnline')} disabled={busy} />
        <ModeToggle label="In person" value={details.offersInPerson} onChange={setD('offersInPerson')} disabled={busy} />
      </View>
      {errors.modes ? <Text style={styles.error}>{errors.modes}</Text> : null}
      <Field label="Professional description (optional)" value={details.professionalDescription}
        onChangeText={setD('professionalDescription')} error={errors.professionalDescription}
        multiline maxLength={LIMITS.descriptionMax} editable={!busy}
        hint="Training, experience and focus. Seen by the reviewing administrator." />

      {message ? <MessageBox kind={message.kind} title={message.title} errors={message.errors} /> : null}
      <PrimaryButton title="Create account and apply" onPress={submit} loading={busy} disabled={busy} />
      <GhostButton title="I already have a dietitian sign-in" onPress={() => router.replace('/sign-in')} disabled={busy} />
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 8 },
  section: { fontSize: 16, fontWeight: '700', color: colors.text, marginTop: 16, marginBottom: 8 },
  subhead: { fontSize: 13, fontWeight: '700', color: colors.muted, marginTop: 4 },
  error: { fontSize: 13, color: colors.warning },
  toggles: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginVertical: 6 },
});
