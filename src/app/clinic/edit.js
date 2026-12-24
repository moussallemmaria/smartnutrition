import { router, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import { getClinicDashboard, listManagedClinics, updateClinic } from '../../api/clinicAdmin';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox } from '../../components/ui';
import { IconBadge, TONES } from '../../components/modern';
import {
  CLINIC_ADDRESS_MAX,
  CLINIC_ADMIN_MESSAGES,
  CLINIC_NAME_MAX,
  chooseClinic,
  formChanged,
  validateClinicForm,
} from '../../lib/clinicAdminUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

// FR-071 clinic information: the clinic administrator views and edits the clinic name and address.
// The server checks the role, the clinic's manager and every value again.
export default function ClinicInformationScreen() {
  const params = useLocalSearchParams();
  const requestedId = typeof params.clinicId === 'string' ? params.clinicId : null;
  const [token, setToken] = useState(null);
  const [clinic, setClinic] = useState(null);
  const [form, setForm] = useState({ name: '', address: '' });
  const [fieldErrors, setFieldErrors] = useState({});
  const [message, setMessage] = useState(null);
  const [view, setView] = useState('loading'); // loading | ready | blocked | noClinic | error
  const [busy, setBusy] = useState(false);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    setView('loading');
    setMessage(null);
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    setToken(session.accessToken);
    let clinicId = requestedId;
    if (!clinicId) {
      const list = await listManagedClinics(session.accessToken);
      if (list.unauthorized) {
        await expired();
        return;
      }
      if (!list.ok) {
        setMessage(list);
        setView(list.forbidden ? 'blocked' : 'error');
        return;
      }
      clinicId = chooseClinic(list.clinics, null)?.clinicId ?? null;
      if (!clinicId) {
        setView('noClinic');
        return;
      }
    }
    const result = await getClinicDashboard(session.accessToken, clinicId);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setMessage(result);
      setView(result.forbidden || result.notFound ? 'blocked' : 'error');
      return;
    }
    setClinic(result.dashboard.clinic);
    setForm({ name: result.dashboard.clinic.name, address: result.dashboard.clinic.address ?? '' });
    setView('ready');
  }, [expired, requestedId]);

  useEffect(() => {
    load();
  }, [load]);

  const save = async () => {
    if (!token || !clinic || busy) return;
    const checked = validateClinicForm(form);
    setFieldErrors(checked.errors);
    if (!checked.ok) {
      setMessage({ kind: 'danger', title: 'Check the clinic details.' });
      return;
    }
    setBusy(true);
    setMessage(null);
    try {
      const result = await updateClinic(token, clinic.clinicId, checked.payload);
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setFieldErrors(result.fieldErrors || {});
        setMessage(result);
        if (result.forbidden || result.notFound) setView('blocked');
        return;
      }
      setClinic(result.clinic);
      setForm({ name: result.clinic.name, address: result.clinic.address ?? '' });
      setFieldErrors({});
      setMessage({ kind: 'success', title: CLINIC_ADMIN_MESSAGES.saved });
    } finally {
      setBusy(false);
    }
  };

  const update = (key) => (value) => {
    setForm((current) => ({ ...current, [key]: value }));
    if (fieldErrors[key]) setFieldErrors((current) => ({ ...current, [key]: undefined }));
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const changed = formChanged(clinic, form);

  return (
    <ScreenShell title="Clinic information" onBack={back}>
      <View style={styles.intro}>
        <IconBadge iconName="business-outline" tone="white" size={38} />
        <Text style={styles.introText}>
          The clinic name and address shown to your team. Only the clinic&apos;s administrator can change them.
        </Text>
      </View>

      {message ? <MessageBox kind={message.kind} title={message.title} errors={message.errors} /> : null}
      {view === 'loading' ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading clinic information" style={{ marginTop: 12 }} /> : null}
      {view === 'error' ? <GhostButton title="Try again" onPress={load} /> : null}
      {view === 'noClinic' ? (
        <MessageBox kind="warning" title={CLINIC_ADMIN_MESSAGES.noClinicTitle} errors={[CLINIC_ADMIN_MESSAGES.noClinicBody]} />
      ) : null}

      {view === 'ready' ? (
        <View style={styles.form}>
          <IconField
            icon="business-outline"
            label="Clinic name"
            value={form.name}
            onChangeText={update('name')}
            maxLength={CLINIC_NAME_MAX}
            autoCapitalize="words"
            error={fieldErrors.name}
            hint="2 to 160 characters."
            editable={!busy}
          />
          <IconField
            icon="location-outline"
            label="Address (optional)"
            value={form.address}
            onChangeText={update('address')}
            maxLength={CLINIC_ADDRESS_MAX}
            error={fieldErrors.address}
            hint="Up to 300 characters. Leave empty to remove the address."
            editable={!busy}
          />
          <Pressable
            accessibilityRole="button"
            accessibilityState={{ disabled: busy || !changed }}
            onPress={save}
            disabled={busy || !changed}
            style={({ pressed }) => [styles.save, (busy || !changed) && styles.saveOff, pressed && { opacity: 0.85 }]}
          >
            {busy ? <ActivityIndicator color={TONES.sage.ink} size="small" /> : <Ionicons name="checkmark-circle-outline" size={17} color={busy || !changed ? ui.muted : TONES.sage.ink} />}
            <Text style={[styles.saveText, (busy || !changed) && styles.saveTextOff]}>{busy ? 'Saving…' : 'Save changes'}</Text>
          </Pressable>
        </View>
      ) : null}
    </ScreenShell>
  );
}

// Same label, hint and error behaviour as the shared Field, with a leading icon.
function IconField({ icon, label, error, hint, editable, ...inputProps }) {
  return (
    <View style={styles.field}>
      <Text style={styles.label}>{label}</Text>
      <View style={[styles.inputBox, error ? styles.inputBoxError : null, editable === false ? { opacity: 0.6 } : null]}>
        <Ionicons name={icon} size={17} color={error ? TONES.blush.ink : ui.muted} />
        <TextInput accessibilityLabel={label} style={styles.input} placeholderTextColor={ui.muted} editable={editable} {...inputProps} />
      </View>
      {error ? (
        <Text style={styles.error} accessibilityLiveRegion="polite">
          {error}
        </Text>
      ) : hint ? (
        <Text style={styles.hint}>{hint}</Text>
      ) : null}
    </View>
  );
}

const styles = StyleSheet.create({
  intro: { flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 12, paddingHorizontal: 14, borderRadius: 20, backgroundColor: ui.lavender },
  introText: { flex: 1, fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.ink },
  form: { gap: 14, padding: 14, borderRadius: 22, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  field: { gap: 6 },
  label: { fontFamily: font.semibold, fontSize: 12, color: ui.ink },
  inputBox: { flexDirection: 'row', alignItems: 'center', gap: 10, minHeight: 48, paddingHorizontal: 14, borderRadius: 14, borderWidth: 1, borderColor: ui.lineStrong, backgroundColor: ui.page },
  inputBoxError: { borderColor: TONES.blush.ink },
  input: { flex: 1, fontFamily: font.regular, fontSize: 15, color: ui.ink, paddingVertical: 10 },
  hint: { fontFamily: font.regular, fontSize: 11, lineHeight: 15, color: ui.muted },
  error: { fontFamily: font.medium, fontSize: 12, color: TONES.blush.ink },
  save: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 8, minHeight: 50, marginTop: 2, borderRadius: 999, backgroundColor: ui.sage },
  saveOff: { backgroundColor: ui.page, borderWidth: 1, borderColor: ui.line },
  saveText: { fontFamily: font.semibold, fontSize: 15, color: TONES.sage.ink },
  saveTextOff: { color: ui.muted },
});
