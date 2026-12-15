import { router, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useState } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { getClinicDashboard, listManagedClinics, updateClinic } from '../../api/clinicAdmin';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  CLINIC_ADDRESS_MAX,
  CLINIC_ADMIN_MESSAGES,
  CLINIC_NAME_MAX,
  chooseClinic,
  formChanged,
  validateClinicForm,
} from '../../lib/clinicAdminUi';
import { clearSession, loadSession } from '../../session';
import { colors } from '../../theme';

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
      <Text style={styles.lead}>
        The clinic name and address shown to your team. Only the clinic&apos;s administrator can change them.
      </Text>

      {message ? <MessageBox kind={message.kind} title={message.title} errors={message.errors} /> : null}
      {view === 'loading' ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading clinic information" /> : null}
      {view === 'error' ? <GhostButton title="Try again" onPress={load} /> : null}
      {view === 'noClinic' ? (
        <MessageBox kind="warning" title={CLINIC_ADMIN_MESSAGES.noClinicTitle} errors={[CLINIC_ADMIN_MESSAGES.noClinicBody]} />
      ) : null}

      {view === 'ready' ? (
        <View style={styles.form}>
          <Field
            label="Clinic name"
            value={form.name}
            onChangeText={update('name')}
            maxLength={CLINIC_NAME_MAX}
            autoCapitalize="words"
            error={fieldErrors.name}
            hint="2 to 160 characters."
            editable={!busy}
          />
          <Field
            label="Address (optional)"
            value={form.address}
            onChangeText={update('address')}
            maxLength={CLINIC_ADDRESS_MAX}
            error={fieldErrors.address}
            hint="Up to 300 characters. Leave empty to remove the address."
            editable={!busy}
          />
          <PrimaryButton title={busy ? 'Saving…' : 'Save changes'} onPress={save} showArrow={false} disabled={busy || !changed} />
        </View>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 12 },
  form: { gap: 8, marginTop: 8 },
});
