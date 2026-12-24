import { router, useFocusEffect, useLocalSearchParams } from 'expo-router';
import { useCallback, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { ActivityIndicator, Platform, Share, StyleSheet, Text, View } from 'react-native';
import { getPayment, getPaymentReceipt } from '../../api/paymentHistory';
import { PaymentStatusBadge } from '../../components/PaymentStatusBadge';
import { ScreenShell } from '../../components/ScreenShell';
import { GhostButton, MessageBox, PrimaryButton } from '../../components/ui';
import { Chip, IconBadge, InfoNote, PillButton, TextLink, TextLinks, Tile, TileLabel } from '../../components/modern';
import {
  canOpenAppointment,
  detailRows,
  PAYMENT_HISTORY_MESSAGES,
  receiptRows,
  receiptText,
} from '../../lib/paymentHistoryUi';
import { clearSession, loadSession } from '../../session';
import { colors, font, radius, ui, uiRadius } from '../../theme';

// Regular-user redesign: the server's status tone picks the accent (same mapping as the Payments list).
const STATUS_STYLE = Object.freeze({
  success: { tone: 'sage', icon: 'checkmark-circle-outline' },
  pending: { tone: 'sand', icon: 'time-outline' },
  failed: { tone: 'blush', icon: 'close-circle-outline' },
  refund: { tone: 'mist', icon: 'return-down-back-outline' },
});
// detailRows() labels, grouped for display only. Amount and Status are shown in the header card.
const HEADER_LABELS = new Set(['Amount', 'Status']);
const APPOINTMENT_LABELS = new Set(['Appointment', 'Type', 'Appointment status', 'Dietitian', 'Client']);
const REFERENCE_LABEL = 'Payment reference';

function InfoRow({ label, value, last }) {
  const reference = label === REFERENCE_LABEL;
  return (
    <View style={[styles.infoRow, !last && styles.infoRowLine]}>
      <Text style={styles.infoLabel}>{label}</Text>
      <Text
        style={[styles.infoValue, reference && styles.reference]}
        numberOfLines={reference ? 2 : undefined}
        ellipsizeMode="middle"
        selectable={reference}
      >
        {value}
      </Text>
    </View>
  );
}

function Section({ iconName, title, tone = 'white', rows, children }) {
  if (!rows.length && !children) return null;
  return (
    <View style={styles.section}>
      <View style={styles.sectionHead}>
        <IconBadge iconName={iconName} tone={tone} size={30} />
        <Text style={styles.sectionTitle}>{title}</Text>
      </View>
      {rows.map(([label, value], index) => (
        <InfoRow key={label} label={label} value={value} last={index === rows.length - 1 && !children} />
      ))}
      {children}
    </View>
  );
}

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

  // Users and dietitians share this layout; clinic administrators keep their own view.
  if (detail.viewerRole !== 'ClinicAdmin') {
    const accent = STATUS_STYLE[payment.statusTone] ?? STATUS_STYLE.pending;
    const amount = rows.find(([label]) => label === 'Amount')?.[1];
    const paymentRows = rows.filter(([label]) => !HEADER_LABELS.has(label) && !APPOINTMENT_LABELS.has(label));
    const appointmentRows = rows.filter(([label]) => APPOINTMENT_LABELS.has(label));
    const openAppointment = canOpenAppointment(payment, detail.viewerRole);
    const receiptList = receipt ? receiptRows(receipt) : [];
    const receiptNumber = receiptList.find(([label]) => label === 'Receipt number')?.[1];
    const amountPaid = receiptList.find(([label]) => label === 'Amount paid')?.[1];
    const receiptRest = receiptList.filter(([label]) => label !== 'Receipt number' && label !== 'Amount paid');
    return (
      <ScreenShell title="Payment" onBack={back}>
        <Tile tone={accent.tone} style={styles.hero}>
          <View style={styles.heroTop}>
            <IconBadge iconName={accent.icon} tone="white" size={44} />
            <View style={{ flex: 1, minWidth: 0 }}>
              <TileLabel tone={accent.tone}>{(payment.purposeLabel || 'Payment').toUpperCase()}</TileLabel>
              {amount ? <Text style={styles.heroAmount}>{amount}</Text> : null}
            </View>
            <Chip label={payment.statusLabel} tone="white" />
          </View>
          {detail.explanation ? <Text style={styles.heroText}>{detail.explanation}</Text> : null}
          {payment.isTest ? (
            <View style={styles.testPill}>
              <Ionicons name="flask-outline" size={13} color={ui.sandInk} />
              <Text style={styles.testText}>{PAYMENT_HISTORY_MESSAGES.testNotice}</Text>
            </View>
          ) : null}
        </Tile>

        <Section iconName="card-outline" title="Payment details" tone="sand" rows={paymentRows} />

        <Section iconName="calendar-outline" title="Appointment" tone="lavender" rows={appointmentRows}>
          {openAppointment ? (
            <View style={{ paddingTop: 4 }}>
              <TextLinks>
                <TextLink
                  title="Open appointment"
                  onPress={() => router.push(`/appointments/${payment.appointment.appointmentId}`)}
                />
              </TextLinks>
            </View>
          ) : null}
        </Section>

        {receipt ? (
          <View style={styles.receipt} accessibilityLabel="Payment confirmation">
            <View style={styles.receiptHead}>
              <Ionicons name="receipt-outline" size={18} color={ui.sageInk} />
              <Text style={styles.receiptTitle}>{receipt.title}</Text>
            </View>
            <View style={styles.receiptBody}>
              {receiptNumber ? (
                <View style={{ alignItems: 'center', gap: 2 }}>
                  <Text style={styles.receiptCaption}>Receipt number</Text>
                  <Text style={styles.receiptNumber} selectable numberOfLines={1} adjustsFontSizeToFit minimumFontScale={0.7}>
                    {receiptNumber}
                  </Text>
                </View>
              ) : null}
              {amountPaid ? (
                <View style={{ alignItems: 'center', gap: 2 }}>
                  <Text style={styles.receiptCaption}>Amount paid</Text>
                  <Text style={styles.receiptAmount}>{amountPaid}</Text>
                </View>
              ) : null}
              {receipt.testNotice ? <Text style={styles.receiptTest}>{receipt.testNotice}</Text> : null}
              <View style={styles.dashed} />
              {receiptRest.map(([label, value], index) => (
                <InfoRow key={label} label={label} value={value} last={index === receiptRest.length - 1} />
              ))}
              <View style={{ marginTop: 6 }}>
                <PillButton
                  title={Platform.OS === 'web' ? 'Share or print confirmation' : 'Share confirmation'}
                  onPress={() => shareReceipt(receipt)}
                />
              </View>
            </View>
          </View>
        ) : null}
        {receiptError ? (
          <View style={{ marginTop: 12 }}>
            <MessageBox kind="warning" title={receiptError.title} />
          </View>
        ) : null}
        {!payment.receiptAvailable ? (
          <View style={styles.noReceipt}>
            <Ionicons name="information-circle-outline" size={16} color={ui.muted} />
            <Text style={styles.noReceiptText}>{PAYMENT_HISTORY_MESSAGES.noReceipt}</Text>
          </View>
        ) : null}

        <View style={{ marginTop: 16 }}>
          <InfoNote title="About this payment" details={[PAYMENT_HISTORY_MESSAGES.safety]} />
        </View>
      </ScreenShell>
    );
  }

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
  // Regular-user redesign.
  hero: { padding: 16, gap: 10 },
  heroTop: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  heroAmount: { fontFamily: font.bold, fontSize: 26, color: ui.ink, letterSpacing: -0.6 },
  heroText: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.ink },
  testPill: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 6,
    alignSelf: 'flex-start',
    paddingHorizontal: 10,
    paddingVertical: 5,
    borderRadius: uiRadius.pill,
    backgroundColor: ui.card,
  },
  testText: { fontFamily: font.semibold, fontSize: 11, color: ui.sandInk, flexShrink: 1 },
  section: {
    marginTop: 12,
    paddingHorizontal: 14,
    paddingVertical: 12,
    borderRadius: uiRadius.tile,
    borderWidth: 1,
    borderColor: ui.line,
    backgroundColor: ui.card,
  },
  sectionHead: { flexDirection: 'row', alignItems: 'center', gap: 10, marginBottom: 4 },
  sectionTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.ink },
  infoRow: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'flex-start', gap: 12, paddingVertical: 9 },
  infoRowLine: { borderBottomWidth: 1, borderBottomColor: ui.line },
  infoLabel: { fontFamily: font.regular, fontSize: 12, color: ui.muted, flexShrink: 0, maxWidth: '45%' },
  infoValue: { fontFamily: font.medium, fontSize: 13, color: ui.ink, flexShrink: 1, textAlign: 'right' },
  reference: {
    fontFamily: Platform.select({ ios: 'Menlo', android: 'monospace', default: 'monospace' }),
    fontSize: 11,
    color: ui.muted,
  },
  receipt: {
    marginTop: 14,
    borderRadius: uiRadius.tile,
    borderWidth: 1,
    borderColor: ui.sageTrack,
    backgroundColor: ui.card,
    overflow: 'hidden',
  },
  receiptHead: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'center',
    gap: 8,
    paddingVertical: 12,
    backgroundColor: ui.sage,
  },
  receiptTitle: { fontFamily: font.semibold, fontSize: 14, color: ui.sageInk },
  receiptBody: { padding: 16, gap: 12 },
  receiptCaption: { fontFamily: font.medium, fontSize: 11, color: ui.muted, letterSpacing: 0.4 },
  receiptNumber: { fontFamily: font.semibold, fontSize: 15, color: ui.ink },
  receiptAmount: { fontFamily: font.bold, fontSize: 28, color: ui.ink, letterSpacing: -0.6 },
  receiptTest: { fontFamily: font.medium, fontSize: 12, color: ui.sandInk, textAlign: 'center' },
  dashed: { borderTopWidth: 1, borderStyle: 'dashed', borderColor: ui.lineStrong ?? ui.line },
  noReceipt: { flexDirection: 'row', alignItems: 'flex-start', gap: 6, marginTop: 12 },
  noReceiptText: { fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.muted, flex: 1 },
});
