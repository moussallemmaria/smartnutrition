import Ionicons from '@expo/vector-icons/Ionicons';
import { router } from 'expo-router';
import { useCallback, useEffect, useState } from 'react';
import { Pressable, StyleSheet, Text, TextInput, View } from 'react-native';
import { getConsultationPrice, saveConsultationPrice } from '../../api/consultationPrice';
import { ScreenShell } from '../../components/ScreenShell';
import { BottomSheet, SoftNote, TopTitle } from '../../components/calmPage';
import { dietitianStyles as ds } from '../../components/dietitianCalm';
import { FoldRow, PillButton, PillToggle, TONES } from '../../components/modern';
import {
  CONSULTATION_CURRENCIES,
  PRICING_NOTES,
  buildClearPayload,
  buildPricePayload,
  describeDepositPreview,
  describePricingStatus,
  priceInputText,
  validatePriceForm,
} from '../../lib/consultationPriceUi';
import { clearSession, loadSession } from '../../session';
import { font, ui } from '../../theme';

// FR-067 Dietitian Pricing. The signed-in dietitian sets, updates or clears one consultation
// price (online and in-person, BR-018) in USD or LBP. The server enforces every rule again.
// Calm layout 2026-12-23: the current price as the hero card, then the amount, then the button.
export default function ConsultationPriceScreen() {
  const [token, setToken] = useState(null);
  const [pricing, setPricing] = useState(null);
  const [text, setText] = useState('');
  const [currency, setCurrency] = useState('USD');
  const [fieldErrors, setFieldErrors] = useState({});
  const [message, setMessage] = useState(null);
  const [view, setView] = useState('loading'); // loading | ready | blocked | error
  const [busy, setBusy] = useState(false);
  const [confirmClear, setConfirmClear] = useState(false);

  const expired = useCallback(async () => {
    await clearSession();
    router.replace('/sign-in?expired=1');
  }, []);

  const applyPricing = (next) => {
    setPricing(next);
    setText(priceInputText(next));
    if (next.hasPrice) setCurrency(next.consultationCurrency);
  };

  const load = useCallback(async () => {
    setView('loading');
    setMessage(null);
    const session = await loadSession();
    if (!session) {
      await expired();
      return;
    }
    setToken(session.accessToken);
    const result = await getConsultationPrice(session.accessToken);
    if (result.unauthorized) {
      await expired();
      return;
    }
    if (!result.ok) {
      setMessage({ kind: result.kind || 'danger', title: result.title });
      setView(result.forbidden || result.notFound ? 'blocked' : 'error');
      return;
    }
    applyPricing(result.pricing);
    setView('ready');
  }, [expired]);

  useEffect(() => {
    load();
  }, [load]);

  // No success pop-up: the hero card shows the new price once it is saved.
  const send = async (payload) => {
    if (!token || busy) return;
    setBusy(true);
    setMessage(null);
    try {
      const result = await saveConsultationPrice(token, payload);
      if (result.unauthorized) {
        await expired();
        return;
      }
      if (!result.ok) {
        setFieldErrors(result.fieldErrors || {});
        setMessage({ kind: result.kind || 'danger', title: result.title });
        return;
      }
      setFieldErrors({});
      applyPricing(result.pricing);
    } finally {
      setBusy(false);
      setConfirmClear(false);
    }
  };

  const save = () => {
    const errors = validatePriceForm({ text, currency });
    setFieldErrors(errors);
    if (Object.keys(errors).length > 0) {
      setMessage(null);
      return;
    }
    send(buildPricePayload({ text, currency }));
  };

  const clear = () => send(buildClearPayload());

  const pickCurrency = (code) => {
    setCurrency(code);
    setFieldErrors({});
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const preview = describeDepositPreview({ text, currency });
  const status = pricing ? describePricingStatus(pricing) : null;
  const rule = CONSULTATION_CURRENCIES.find((item) => item.code === currency);

  return (
    <ScreenShell
      variant="modern"
      topTitle={<TopTitle>Consultation price</TopTitle>}
      onBack={back}
      footer={
        view === 'ready' ? (
          <PillButton title={busy ? 'Saving…' : pricing?.hasPrice ? 'Update price' : 'Save price'} onPress={save} disabled={busy} />
        ) : null
      }
    >
      {message ? (
        <SoftNote iconName="alert-circle-outline" tone={view === 'blocked' ? 'sand' : 'blush'}>{message.title}</SoftNote>
      ) : null}
      {view === 'loading' ? <Text style={ds.muted}>Loading…</Text> : null}
      {view === 'error' ? <PillButton title="Try again" onPress={load} /> : null}

      {view === 'ready' ? (
        <>
          <View style={styles.hero}>
            <View style={styles.heroShape} />
            <Text style={styles.kicker}>Current price</Text>
            <Text style={styles.heroPrice} numberOfLines={1} adjustsFontSizeToFit>
              {pricing.hasPrice ? pricing.priceLabel : 'Not set'}
            </Text>
            {pricing.hasPrice ? <Text style={styles.heroMeta}>Deposit {pricing.depositLabel} · online and in person</Text> : null}
            {status ? <Text style={styles.heroNote}>{status.title}</Text> : null}
          </View>

          <Text style={ds.section}>New price</Text>
          <PillToggle
            options={CONSULTATION_CURRENCIES.map((option) => ({ value: option.code, label: option.code }))}
            value={currency}
            onChange={pickCurrency}
            disabled={busy}
            green
          />
          {fieldErrors.consultationCurrency ? <Text style={ds.error}>{fieldErrors.consultationCurrency}</Text> : null}

          <View style={[styles.input, fieldErrors.consultationPrice && styles.inputError]}>
            <Text style={styles.currency}>{currency}</Text>
            <TextInput
              accessibilityLabel={`Price (${currency})`}
              value={text}
              onChangeText={(value) => {
                setText(value);
                if (fieldErrors.consultationPrice) setFieldErrors({});
              }}
              keyboardType={rule?.decimals ? 'decimal-pad' : 'number-pad'}
              placeholder={currency === 'LBP' ? '1500000' : '50'}
              placeholderTextColor={ui.muted}
              editable={!busy}
              style={styles.inputText}
            />
          </View>
          {fieldErrors.consultationPrice ? (
            <Text style={ds.error}>{fieldErrors.consultationPrice}</Text>
          ) : (
            <Text style={ds.tiny}>
              {currency === 'LBP' ? 'Whole numbers only, up to 100,000,000 LBP.' : 'Up to 2 decimal places, up to 1,000 USD.'}
            </Text>
          )}

          <View style={styles.deposit}>
            <Ionicons name="wallet-outline" size={16} color={TONES.sand.ink} />
            <Text style={styles.depositText}>{preview ? preview.line : 'Enter a valid price to see the 50% deposit.'}</Text>
          </View>

          <FoldRow iconName="information-circle-outline" tone="mist" title="How pricing works" summary="Deposit, changes and clearing">
            {PRICING_NOTES.map((note) => (
              <Text key={note} style={ds.muted}>• {note}</Text>
            ))}
          </FoldRow>

          {pricing?.hasPrice ? (
            <TextLinkButton title="Clear price" onPress={() => setConfirmClear(true)} disabled={busy} />
          ) : null}
        </>
      ) : null}

      <BottomSheet visible={confirmClear} title="Clear your consultation price?" onClose={busy ? undefined : () => setConfirmClear(false)}>
        <Text style={ds.muted}>
          Users will not be able to book new appointments with you until you set a price again. Existing appointments keep
          their price and deposit.
        </Text>
        <PillButton title={busy ? 'Clearing…' : 'Yes, clear price'} onPress={clear} disabled={busy} />
        <Pressable accessibilityRole="button" onPress={() => setConfirmClear(false)} disabled={busy} style={ds.link}>
          <Text style={ds.linkText}>Keep price</Text>
        </Pressable>
      </BottomSheet>
    </ScreenShell>
  );
}

function TextLinkButton({ title, onPress, disabled }) {
  return (
    <Pressable accessibilityRole="button" onPress={onPress} disabled={disabled} style={ds.link}>
      <Text style={ds.dangerText}>{title}</Text>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  hero: { backgroundColor: ui.lavender, borderRadius: 26, paddingVertical: 18, paddingHorizontal: 20, overflow: 'hidden', gap: 2 },
  heroShape: { position: 'absolute', right: -60, top: -40, width: 220, height: 240, borderRadius: 120, backgroundColor: 'rgba(255,255,255,0.45)' },
  kicker: { fontFamily: font.medium, fontSize: 13, color: ui.inkSoft },
  heroPrice: { fontFamily: font.bold, fontSize: 34, color: ui.ink, letterSpacing: -0.8 },
  heroMeta: { fontFamily: font.regular, fontSize: 13, color: ui.inkSoft },
  heroNote: { fontFamily: font.regular, fontSize: 12, color: ui.muted, marginTop: 6 },
  input: { flexDirection: 'row', alignItems: 'center', gap: 10, backgroundColor: ui.card, borderRadius: 18, borderWidth: 1, borderColor: ui.line, paddingHorizontal: 16 },
  inputError: { borderColor: '#E3A5A5' },
  currency: { fontFamily: font.semibold, fontSize: 14, color: ui.muted },
  inputText: { flex: 1, paddingVertical: 14, fontFamily: font.bold, fontSize: 20, color: ui.ink },
  deposit: { flexDirection: 'row', alignItems: 'center', gap: 8, backgroundColor: ui.sand, borderRadius: 16, paddingVertical: 10, paddingHorizontal: 14 },
  depositText: { flex: 1, fontFamily: font.medium, fontSize: 13, color: ui.ink },
});
