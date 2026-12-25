import { router, useFocusEffect } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Pressable, StyleSheet, Switch, Text, View } from 'react-native';
import { getAdminAiSettings, saveAdminAiFeature } from '../../api/adminAiSettings';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox } from '../../components/ui';
import { TONES } from '../../components/modern';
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
import { colors, font, ui } from '../../theme';

const FEATURE_LOOKS = { assistant: { iconName: 'chatbubbles-outline', tone: 'lavender' }, 'food-photo': { iconName: 'camera-outline', tone: 'mist' } };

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
      <View style={styles.hero}>
        <View style={styles.heroShape} />
        <View style={styles.heroIcon}>
          <Ionicons name="sparkles" size={22} color={TONES.sage.ink} />
        </View>
        <View style={{ flex: 1, gap: 2 }}>
          <Text style={styles.heroEyebrow}>AI SETTINGS</Text>
          <Text style={styles.lead}>
            Turn the AI features on or off and choose their model and timeout. Changes take effect on the next request and are
            recorded in the audit log.
          </Text>
        </View>
      </View>
      {data.loading && !value ? <ActivityIndicator color={ui.sageInk} accessibilityLabel="Loading AI settings" /> : null}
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
      <View style={styles.cardHead}>
        <View style={[styles.cardIcon, { backgroundColor: TONES[FEATURE_LOOKS[feature.key]?.tone ?? 'sage'].bg }]}>
          <Ionicons
            name={FEATURE_LOOKS[feature.key]?.iconName ?? 'sparkles-outline'}
            size={19}
            color={TONES[FEATURE_LOOKS[feature.key]?.tone ?? 'sage'].ink}
          />
        </View>
        <Text style={styles.name}>{feature.label}</Text>
        <Text style={[styles.state, form.enabled ? styles.stateOn : styles.stateOff]}>{form.enabled ? 'On' : 'Off'}</Text>
      </View>
      <View style={styles.summary}>
        {aiSummaryRows(settings).map(([label, rowValue], index) => (
          <View key={label} style={[styles.line, index > 0 ? styles.lineDivider : null]} accessible accessibilityLabel={`${label}: ${rowValue}`}>
            <Text style={styles.lineLabel}>{label}</Text>
            <Text style={styles.lineValue}>{rowValue}</Text>
          </View>
        ))}
      </View>
      {!settings.providerConfigured ? (
        <View style={styles.warning}>
          <Ionicons name="warning-outline" size={15} color={TONES.sand.ink} />
          <Text style={styles.note}>{AI_MESSAGES.noCredentials}</Text>
        </View>
      ) : null}

      <View style={styles.switchRow}>
        <Text style={styles.label}>{form.enabled ? `${feature.label} is on` : `${feature.label} is off`}</Text>
        <Switch
          value={form.enabled}
          onValueChange={(enabled) => onEdit({ enabled })}
          disabled={busy}
          trackColor={{ false: ui.lineStrong, true: ui.sageInk }}
          thumbColor={ui.card}
          ios_backgroundColor={ui.lineStrong}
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
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={`Save ${feature.label}`}
        accessibilityState={{ disabled: busy, busy }}
        onPress={onSave}
        disabled={busy}
        style={({ pressed }) => [styles.save, busy && { opacity: 0.5 }, pressed && { opacity: 0.85 }]}
      >
        {busy ? <ActivityIndicator size="small" color={TONES.sage.ink} /> : <Ionicons name="checkmark" size={17} color={TONES.sage.ink} />}
        <Text style={styles.saveText}>{`Save ${feature.label}`}</Text>
      </Pressable>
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
            {on ? <Ionicons name="checkmark" size={13} color={TONES.sage.ink} /> : null}
            <Text style={[styles.chipText, on ? styles.chipTextSelected : null]}>{option.label}</Text>
          </Pressable>
        );
      })}
    </View>
  );
}

const styles = StyleSheet.create({
  hero: { flexDirection: 'row', alignItems: 'center', gap: 12, padding: 16, borderRadius: 24, backgroundColor: ui.sage, overflow: 'hidden' },
  heroShape: { position: 'absolute', right: -40, top: -50, width: 160, height: 160, borderRadius: 80, backgroundColor: 'rgba(255,255,255,0.45)' },
  heroIcon: { width: 44, height: 44, borderRadius: 15, backgroundColor: 'rgba(255,255,255,0.8)', alignItems: 'center', justifyContent: 'center' },
  heroEyebrow: { fontFamily: font.bold, fontSize: 10, letterSpacing: 0.8, color: TONES.sage.ink },
  lead: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.ink },
  warning: { flexDirection: 'row', alignItems: 'flex-start', gap: 8, padding: 10, borderRadius: 14, backgroundColor: ui.sand, borderLeftWidth: 3, borderLeftColor: TONES.sand.ink },
  note: { flex: 1, fontFamily: font.medium, fontSize: 12, lineHeight: 17, color: TONES.sand.ink },
  error: { fontFamily: font.medium, fontSize: 12, lineHeight: 17, color: colors.danger },
  card: { gap: 12, padding: 16, borderRadius: 22, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  cardHead: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  cardIcon: { width: 40, height: 40, borderRadius: 14, alignItems: 'center', justifyContent: 'center' },
  name: { flex: 1, fontFamily: font.bold, fontSize: 16, color: ui.ink, letterSpacing: -0.2 },
  state: { fontFamily: font.semibold, fontSize: 11, borderRadius: 999, paddingHorizontal: 9, paddingVertical: 3, overflow: 'hidden' },
  stateOn: { backgroundColor: ui.sage, color: TONES.sage.ink },
  stateOff: { backgroundColor: ui.page, color: ui.muted },
  label: { fontFamily: font.semibold, fontSize: 13, color: ui.ink },
  summary: { paddingHorizontal: 12, borderRadius: 14, backgroundColor: ui.page, borderWidth: 1, borderColor: ui.line },
  line: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'baseline', gap: 12, paddingVertical: 8 },
  lineDivider: { borderTopWidth: 1, borderTopColor: ui.line },
  lineLabel: { flexShrink: 0, fontFamily: font.regular, fontSize: 12, color: ui.muted },
  lineValue: { flexShrink: 1, fontFamily: font.semibold, fontSize: 13, color: ui.ink, textAlign: 'right' },
  switchRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 12, paddingVertical: 4, paddingTop: 12, borderTopWidth: 1, borderTopColor: ui.line },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 6, marginTop: -4 },
  chip: { flexDirection: 'row', alignItems: 'center', gap: 4, paddingHorizontal: 12, paddingVertical: 8, borderRadius: 14, borderWidth: 1, borderColor: ui.line, backgroundColor: ui.card },
  chipSelected: { borderColor: TONES.sage.ink, backgroundColor: ui.sage },
  chipText: { flexShrink: 1, fontFamily: font.medium, fontSize: 12, color: ui.inkSoft },
  chipTextSelected: { fontFamily: font.semibold, color: TONES.sage.ink },
  save: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 8, minHeight: 48, borderRadius: 999, backgroundColor: ui.sage, marginTop: 2 },
  saveText: { fontFamily: font.semibold, fontSize: 14, color: TONES.sage.ink },
});
