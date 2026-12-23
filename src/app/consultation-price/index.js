import { router } from 'expo-router';
import { useCallback, useEffect, useState } from 'react';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import { getConsultationPrice, saveConsultationPrice } from '../../api/consultationPrice';
import { ScreenShell } from '../../components/ScreenShell';
import { Field, GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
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
import { colors, radius } from '../../theme';

// FR-067 Dietitian Pricing. The signed-in dietitian sets, updates or clears one consultation
// price (online and in-person, BR-018) in USD or LBP. The server enforces every rule again.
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

  const send = async (payload, successTitle) => {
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
      setMessage({ kind: 'success', title: successTitle });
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
    send(buildPricePayload({ text, currency }), pricing?.hasPrice ? 'Price updated.' : 'Price saved.');
  };

  const clear = () => send(buildClearPayload(), 'Price cleared. New bookings are paused until you set a price.');

  const pickCurrency = (code) => {
    setCurrency(code);
    setFieldErrors({});
  };

  const back = () => (router.canGoBack() ? router.back() : router.replace('/home'));
  const preview = describeDepositPreview({ text, currency });
  const status = pricing ? describePricingStatus(pricing) : null;
  const rule = CONSULTATION_CURRENCIES.find((item) => item.code === currency);

  return (
    <ScreenShell title="Consultation price" onBack={back}>
      <Text style={styles.lead}>
        Set the price users pay for a consultation with you. It is shown on your public profile and
        used for new bookings.
      </Text>

      {message ? <MessageBox kind={message.kind} title={message.title} /> : null}
      {view === 'loading' ? <Text style={styles.muted}>Loading…</Text> : null}
      {view === 'error' ? <PrimaryButton title="Retry" onPress={load} showArrow={false} /> : null}

      {view === 'ready' ? (
        <View style={styles.form}>
          {status ? (
            <View style={styles.card}>
              <Text style={styles.cardTitle}>Current price</Text>
              <Text style={styles.current}>
                {pricing.hasPrice ? `${pricing.priceLabel} · deposit ${pricing.depositLabel}` : 'Not set'}
              </Text>
              <Text style={styles.muted}>{status.title}</Text>
            </View>
          ) : null}

          <Text style={styles.label}>Currency</Text>
          <View style={styles.chips}>
            {CONSULTATION_CURRENCIES.map((option) => {
              const selected = currency === option.code;
              return (
                <Pressable
                  key={option.code}
                  accessibilityRole="button"
                  accessibilityState={{ selected }}
                  onPress={() => pickCurrency(option.code)}
                  disabled={busy}
                  style={[styles.chip, selected ? styles.chipSelected : null]}
                >
                  <Text style={[styles.chipText, selected ? styles.chipTextSelected : null]}>{option.label}</Text>
                </Pressable>
              );
            })}
          </View>
          {fieldErrors.consultationCurrency ? (
            <Text style={styles.error}>{fieldErrors.consultationCurrency}</Text>
          ) : null}

          <Field
            label={`Price (${currency})`}
            value={text}
            onChangeText={(value) => {
              setText(value);
              if (fieldErrors.consultationPrice) setFieldErrors({});
            }}
            keyboardType={rule?.decimals ? 'decimal-pad' : 'number-pad'}
            placeholder={currency === 'LBP' ? 'e.g. 1500000' : 'e.g. 50 or 49.99'}
            error={fieldErrors.consultationPrice}
            hint={
              currency === 'LBP'
                ? 'Whole numbers only, up to 100,000,000 LBP.'
                : 'Up to 2 decimal places, up to 1,000 USD.'
            }
            editable={!busy}
          />

          <Text style={styles.summary}>{preview ? preview.line : 'Deposit: enter a valid price to see the 50% deposit.'}</Text>

          <View style={styles.notes}>
            {PRICING_NOTES.map((note) => (
              <Text key={note} style={styles.note}>
                • {note}
              </Text>
            ))}
          </View>

          <PrimaryButton
            title={busy ? 'Saving…' : pricing?.hasPrice ? 'Update price' : 'Save price'}
            onPress={save}
            showArrow={false}
            disabled={busy}
          />

          {pricing?.hasPrice && !confirmClear ? (
            <GhostButton title="Clear price" onPress={() => setConfirmClear(true)} disabled={busy} />
          ) : null}
          {pricing?.hasPrice && confirmClear ? (
            <View style={[styles.card, styles.cardWarning]}>
              <Text style={styles.cardTitle}>Clear your consultation price?</Text>
              <Text style={styles.muted}>
                Users will not be able to book new appointments with you until you set a price again.
                Existing appointments keep their price and deposit.
              </Text>
              <PrimaryButton title={busy ? 'Clearing…' : 'Yes, clear price'} onPress={clear} showArrow={false} disabled={busy} />
              <GhostButton title="Keep price" onPress={() => setConfirmClear(false)} disabled={busy} />
            </View>
          ) : null}
        </View>
      ) : null}
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  lead: {
    fontSize: 14,
    lineHeight: 20,
    color: colors.muted,
    marginBottom: 12,
  },
  muted: {
    fontSize: 14,
    lineHeight: 20,
    color: colors.muted,
  },
  form: {
    gap: 8,
    marginTop: 8,
  },
  label: {
    fontSize: 14,
    fontWeight: '600',
    color: colors.text,
    marginTop: 8,
  },
  card: {
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.white,
    borderRadius: radius.card,
    padding: 14,
    gap: 8,
  },
  cardWarning: {
    borderColor: colors.danger,
  },
  cardTitle: {
    fontSize: 15,
    fontWeight: '700',
    color: colors.text,
  },
  current: {
    fontSize: 18,
    fontWeight: '700',
    color: colors.text,
  },
  chips: {
    flexDirection: 'row',
    flexWrap: 'wrap',
    gap: 8,
  },
  chip: {
    borderWidth: 1,
    borderColor: colors.border,
    borderRadius: radius.card,
    paddingHorizontal: 12,
    paddingVertical: 10,
    backgroundColor: colors.white,
  },
  chipSelected: {
    borderColor: colors.focus,
    backgroundColor: colors.green,
  },
  chipText: {
    fontSize: 14,
    color: colors.text,
  },
  chipTextSelected: {
    fontWeight: '600',
  },
  summary: {
    fontSize: 14,
    fontWeight: '600',
    color: colors.text,
  },
  notes: {
    gap: 4,
    marginVertical: 4,
  },
  note: {
    fontSize: 13,
    lineHeight: 19,
    color: colors.muted,
  },
  error: {
    fontSize: 13,
    lineHeight: 18,
    color: colors.danger,
  },
});
