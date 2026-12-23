import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import { ActivityIndicator, Platform, Share, StyleSheet, Text, View } from 'react-native';
import { getPayment, getPaymentReceipt } from '../../api/paymentHistory';
import { PaymentStatusBadge } from '../../components/PaymentStatusBadge';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import {
  canOpenAppointment,
  detailRows,
  PAYMENT_HISTORY_MESSAGES,
  receiptRows,
  receiptText,
} from '../../lib/paymentHistoryUi';
import { clearSession, loadSession } from '../../session';
import { colors, radius } from '../../theme';

/** Shares the receipt text; on the web, uses the browser's share sheet or prints the page. */
async function shareReceipt(receipt) {
  const message = receiptText(receipt);
  if (Platform.OS === 'web') {
    if (typeof navigator !== 'undefined' && typeof navigator.share === 'function') {
      try {
        await navigator.share({ title: receipt.title, text: message });
        return;
      } catch {
        // Cancelled or unsupported: fall back to printing.
      }
    }
    if (typeof window !== 'undefined' && typeof window.print === 'function') window.print();
    return;
  }
  try {
    await Share.share({ title: receipt.title, message });
  } catch {
    // The user closed the share sheet.
  }
}

/**
 * FR-070. One payment and, when it completed, its confirmation (receipt). Everything shown comes from the
 * stored payment and appointment records returned by the server.
 */
export default function PaymentDetailScreen() {
  const { paymentId } = useLocalSearchParams();
  const id = Array.isArray(paymentId) ? paymentId[0] : paymentId;
  const [state, setState] = useState({ status: 'loading' });
  const generation = useRef(0);

  const load = useCallback(async () => {
    const run = ++generation.current;
    setState({ status: 'loading' });
    const session = await loadSession();
    if (!session) {
      await clearSession();
      router.replace('/sign-in?expired=1');
      return;
    }
    const detail = await getPayment(session.accessToken, id);
    if (run !== generation.current) return;
    if (detail.unauthorized) {
      await clearSession();
      router.replace('/sign-in?expired=1');
      return;
    }
    if (!detail.ok) {
      setState({ status: 'error', error: detail });
      return;
    }
    let receipt = null;
    let receiptError = null;
    if (detail.detail.payment.receiptAvailable) {
      const result = await getPaymentReceipt(session.accessToken, id);
      if (run !== generation.current) return;
      if (result.ok) receipt = result.receipt;
      else receiptError = result;
    }
    setState({ status: 'ready', detail: detail.detail, receipt, receiptError });
  }, [id]);

  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  const back = () => (router.canGoBack() ? router.back() : router.replace('/payments'));

  if (state.status === 'loading') {
    return (
      <ScreenShell title="Payment" onBack={back}>
        <ActivityIndicator color={colors.focus} style={{ marginTop: 24 }} />
      </ScreenShell>
    );
  }

  if (state.status === 'error') {
    return (
      <ScreenShell title="Payment" onBack={back}>
        <MessageBox kind={state.error.notFound || state.error.forbidden ? 'warning' : 'error'} title={state.error.title} />
        {state.error.notFound || state.error.forbidden ? null : (
          <View style={{ marginTop: 12 }}>
            <PrimaryButton title="Retry" onPress={load} showArrow={false} />
          </View>
        )}
      </ScreenShell>
    );
  }

  const { detail, receipt, receiptError } = state;
  const payment = detail.payment;
  const rows = detailRows(payment, detail.viewerRole);

  return (
    <ScreenShell title="Payment" onBack={back}>
      <View style={styles.header}>
        <PaymentStatusBadge label={payment.statusLabel} tone={payment.statusTone} />
        {detail.explanation ? <Text style={styles.explanation}>{detail.explanation}</Text> : null}
        {payment.isTest ? <Text style={styles.test}>{PAYMENT_HISTORY_MESSAGES.testNotice}</Text> : null}
      </View>

      <View style={styles.card}>
        {rows.map(([label, value]) => (
          <View key={label} style={styles.row}>
            <Text style={styles.label}>{label}</Text>
            <Text style={styles.value}>{value}</Text>
          </View>
        ))}
      </View>

      {receipt ? (
        <View style={[styles.card, styles.receipt]} accessibilityLabel="Payment confirmation">
          <Text style={styles.receiptTitle}>{receipt.title}</Text>
          {receipt.testNotice ? <Text style={styles.test}>{receipt.testNotice}</Text> : null}
          {receiptRows(receipt).map(([label, value]) => (
            <View key={label} style={styles.row}>
              <Text style={styles.label}>{label}</Text>
              <Text style={styles.value}>{value}</Text>
            </View>
          ))}
          <View style={{ marginTop: 8 }}>
            <PrimaryButton
              title={Platform.OS === 'web' ? 'Share or print confirmation' : 'Share confirmation'}
              onPress={() => shareReceipt(receipt)}
              showArrow={false}
            />
          </View>
        </View>
      ) : null}
      {receiptError ? <MessageBox kind="warning" title={receiptError.title} /> : null}
      {!payment.receiptAvailable ? <Text style={styles.muted}>{PAYMENT_HISTORY_MESSAGES.noReceipt}</Text> : null}

      {canOpenAppointment(payment, detail.viewerRole) ? (
        <View style={{ marginTop: 12 }}>
          <GhostButton
            title="Open appointment"
            onPress={() => router.push(`/appointments/${payment.appointment.appointmentId}`)}
          />
        </View>
      ) : null}
      <Text style={styles.safety}>{PAYMENT_HISTORY_MESSAGES.safety}</Text>
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  header: { gap: 8, marginBottom: 12 },
  explanation: { fontSize: 14, lineHeight: 20, color: colors.text },
  test: { fontSize: 13, fontWeight: '600', color: colors.warning },
  card: {
    marginTop: 10,
    padding: 14,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.white,
    gap: 8,
  },
  receipt: { borderColor: colors.focus },
  receiptTitle: { fontSize: 16, fontWeight: '700', color: colors.text },
  row: { flexDirection: 'row', justifyContent: 'space-between', gap: 12 },
  label: { fontSize: 13, color: colors.muted, flexShrink: 0 },
  value: { fontSize: 13, color: colors.text, fontWeight: '600', flexShrink: 1, textAlign: 'right' },
  muted: { fontSize: 13, color: colors.muted, marginTop: 12 },
  safety: { fontSize: 12, color: colors.muted, marginTop: 16, lineHeight: 18 },
});
