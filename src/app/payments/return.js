import { router } from 'expo-router';
import { useEffect, useRef } from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { getPendingPaymentReturn } from '../../lib/paymentReturnStore';
import { paymentReturnRoute } from '../../lib/paymentUi';
import { colors } from '../../theme';

/**
 * FR-069. Landing for the fixed return link smartnutrition://payments/return, sent by the
 * simulated checkout page. The link carries nothing the app trusts and confirms nothing: it only
 * leads back to the pay screen, which verifies the payment with the backend. Any query or
 * fragment on the link is ignored.
 */
export default function PaymentReturn() {
  const handled = useRef(false);

  useEffect(() => {
    if (handled.current) return;
    handled.current = true;
    const next = paymentReturnRoute({
      pending: getPendingPaymentReturn(),
      canGoBack: router.canGoBack(),
    });
    if (next.action === 'back') router.back();
    else router.replace(next.route);
  }, []);

  return (
    <View style={styles.root}>
      <ActivityIndicator color={colors.focus} />
      <Text style={styles.text}>Returning to your payment…</Text>
    </View>
  );
}

const styles = StyleSheet.create({
  root: { flex: 1, alignItems: 'center', justifyContent: 'center', gap: 12, padding: 24 },
  text: { fontSize: 14, color: colors.muted, textAlign: 'center' },
});
