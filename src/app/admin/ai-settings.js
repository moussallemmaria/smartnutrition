import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Pressable, StyleSheet, Switch, Text, View } from 'react-native';
import { getAdminAiSettings, saveAdminAiFeature } from '../../api/adminAiSettings';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  AI_MESSAGES,
  FEATURES,
  TIMEOUT_MODES,
  aiSummaryRows,
  createAiSettingsRunner,
  describeLoadResult,
  formFromSettings,
} from '../../lib/adminAiSettingsUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

// FR-077 Part 10: the System Administrator turns the AI Assistant and Food Photo Analysis on or off, picks a model from
// the allowed list the server returns (or the configuration default), and sets a timeout (or the configuration default).
// Every save goes through the audited backend; credentials are never shown or sent.
export default function AdminAiSettingsScreen() {
  const [data, setData] = useState({ loading: true, value: null, error: null });
  const [forms, setForms] = useState({});
  const [messages, setMessages] = useState({});
  const [busy, setBusy] = useState(false);
  const generation = useRef(0);
  const loadRef = useRef(null);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const load = useCallback(async () => {
    const run = ++generation.current;
    setData((current) => ({ ...current, loading: true, error: null }));
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    const outcome = describeLoadResult(await getAdminAiSettings(session.accessToken));
    if (run !== generation.current) return;
    if (outcome.unauthorized) {
      await expired();
      return;
    }
    if (outcome.ok) {
      setForms(Object.fromEntries(FEATURES.map((feature) => [feature.key, formFromSettings(outcome.value[feature.field])])));
    }
    setData({ loading: false, value: outcome.ok ? outcome.value : null, error: outcome.ok ? null : outcome });
  }, [expired]);
  loadRef.current = load;

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const runner = useRef(null);
  if (!runner.current) {
    runner.current = createAiSettingsRunner({
      submit: async (featureKey, body) => {
        const session = await loadSession();
        if (!session) return { status: 401, body: null, networkError: null };
        return saveAdminAiFeature(session.accessToken, featureKey, body);
      },
      refresh: () => loadRef.current?.(),
      onBusyChange: setBusy,
    });
  }

  const edit = (feature, change) => {
    setMessages((current) => ({ ...current, [feature.key]: null }));
    setForms((current) => ({ ...current, [feature.key]: { ...current[feature.key], ...change, errors: {} } }));
  };

  const save = async (feature) => {
    const settings = data.value?.[feature.field];
    setMessages((current) => ({ ...current, [feature.key]: null }));
    const result = await runner.current.save(feature, settings, forms[feature.key]);
    if (result.status === 'invalid') {
      setForms((current) => ({ ...current, [feature.key]: { ...current[feature.key], errors: result.errors || {} } }));
      return;
    }
    if (result.status !== 'done') return;
    const { outcome } = result;
    if (outcome.unauthorized) {
      await expired();
      return;
    }
    setMessages((current) => ({ ...current, [feature.key]: { kind: outcome.kind, title: outcome.title } }));
    if (outcome.value) {
      setData((current) => ({ ...current, value: { ...current.value, [feature.field]: outcome.value } }));
      setForms((current) => ({ ...current, [feature.key]: formFromSettings(outcome.value) }));
    } else if (outcome.errors) {
      setForms((current) => ({ ...current, [feature.key]: { ...current[feature.key], errors: outcome.errors } }));
    }
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const value = data.value;

  return (
    <ScreenShell title="AI settings" onBack={back}>
      <Text style={styles.lead}>
        Turn the AI features on or off and choose their model and timeout. Changes take effect on the next request and are
        recorded in the audit log.
      </Text>
      {data.loading && !value ? <ActivityIndicator color={colors.text} accessibilityLabel="Loading AI settings" /> : null}
      {data.error ? (
        <>
          <MessageBox kind={data.error.kind} title={data.error.title} />
          {!data.error.forbidden ? <GhostButton title="Try again" onPress={load} disabled={data.loading} /> : null}
        </>
      ) : null}
      {value
        ? FEATURES.map((feature) => (
          <FeatureCard
            key={feature.key}
            feature={feature}
            settings={value[feature.field]}
            form={forms[feature.key]}
            message={messages[feature.key]}
            busy={busy || data.loading}
            onEdit={(change) => edit(feature, change)}
            onSave={() => save(feature)}
          />
        ))
        : null}
    </ScreenShell>
  );
}

function FeatureCard({ feature, settings, form, message, busy, onEdit, onSave }) {
  if (!settings || !form) return null;
  const modelOptions = [{ value: null, label: `Configuration default (${settings.configuredModel})` }]
    .concat(settings.allowedModels.map((model) => ({ value: model, label: model })));
  const timeoutOptions = [
    { value: TIMEOUT_MODES.default, label: `Use configuration default (${settings.configuredTimeoutSeconds} s)` },
    { value: TIMEOUT_MODES.custom, label: 'Custom timeout' },
  ];
  return (
    <View style={styles.card}>
      <Text style={styles.name}>{feature.label}</Text>
      {aiSummaryRows(settings).map(([label, rowValue]) => (
        <View key={label} style={styles.line} accessible accessibilityLabel={`${label}: ${rowValue}`}>
          <Text style={styles.lineLabel}>{label}</Text>
          <Text style={styles.lineValue}>{rowValue}</Text>
        </View>
      ))}
      {!settings.providerConfigured ? <Text style={styles.note}>{AI_MESSAGES.noCredentials}</Text> : null}

      <View style={styles.switchRow}>
        <Text style={styles.label}>{form.enabled ? `${feature.label} is on` : `${feature.label} is off`}</Text>
        <Switch
          value={form.enabled}
          onValueChange={(enabled) => onEdit({ enabled })}
          disabled={busy}
          accessibilityLabel={`${feature.label} on or off`}
        />
      </View>

      <Text style={styles.label}>Model</Text>
      <Chips label={`${feature.label} model`} options={modelOptions} selected={form.model} onSelect={(model) => onEdit({ model })} disabled={busy} />
      {form.errors.model ? <Text style={styles.error}>{form.errors.model}</Text> : null}

      <Text style={styles.label}>Timeout</Text>
      <Chips label={`${feature.label} timeout`} options={timeoutOptions} selected={form.timeoutMode} onSelect={(timeoutMode) => onEdit({ timeoutMode })} disabled={busy} />
      {form.timeoutMode === TIMEOUT_MODES.custom ? (
        <Field
          label={`Timeout in seconds (${settings.minTimeoutSeconds}–${settings.maxTimeoutSeconds})`}
          value={form.timeoutText}
          onChangeText={(timeoutText) => onEdit({ timeoutText })}
          keyboardType="number-pad"
          maxLength={4}
          error={form.errors.timeoutSeconds}
        />
      ) : form.errors.timeoutSeconds ? <Text style={styles.error}>{form.errors.timeoutSeconds}</Text> : null}
      {form.errors.enabled ? <Text style={styles.error}>{form.errors.enabled}</Text> : null}

      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
      <PrimaryButton title={`Save ${feature.label}`} onPress={onSave} loading={busy} disabled={busy} showArrow={false} />
    </View>
  );
}

function Chips({ label, options, selected, onSelect, disabled }) {
  return (
    <View style={styles.chips} accessibilityRole="radiogroup" accessibilityLabel={label}>
      {options.map((option) => {
        const on = option.value === selected;
        return (
          <Pressable
            key={option.label}
            accessibilityRole="radio"
            accessibilityState={{ selected: on, disabled }}
            onPress={() => onSelect(option.value)}
            disabled={disabled}
            style={[styles.chip, on ? styles.chipSelected : null]}
          >
            <Text style={[styles.chipText, on ? styles.chipTextSelected : null]}>{option.label}</Text>
          </Pressable>
        );
      })}
    </View>
  );
}

const styles = StyleSheet.create({
  lead: { fontSize: 14, lineHeight: 20, color: colors.muted, marginBottom: 8 },
  note: { fontSize: 13, lineHeight: 18, color: colors.warning },
  error: { fontSize: 13, lineHeight: 18, color: colors.danger },
  card: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.input, padding: 12, gap: 8, marginVertical: 6, backgroundColor: colors.white },
  name: { fontSize: 16, fontWeight: '700', color: colors.text },
  label: { fontSize: 14, fontWeight: '600', color: colors.text },
  line: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'baseline', gap: 12 },
  lineLabel: { flexShrink: 0, fontSize: 14, color: colors.text },
  lineValue: { flexShrink: 1, fontSize: 14, fontWeight: '700', color: colors.text, textAlign: 'right' },
  switchRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 12, marginTop: 4 },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  chip: { borderWidth: 1, borderColor: colors.border, borderRadius: radius.card, paddingHorizontal: 12, paddingVertical: 8, backgroundColor: colors.white },
  chipSelected: { borderColor: colors.focus, backgroundColor: colors.green },
  chipText: { fontSize: 14, color: colors.text },
  chipTextSelected: { fontWeight: '600' },
});
