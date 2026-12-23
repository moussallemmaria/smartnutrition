import { StyleSheet, Text, View } from 'react-native';
import { colors, radius } from '../theme';

// FR-070. One colour per status tone from the server: success, pending, failed or refund.
const TONE_COLORS = {
  success: { ink: colors.success, fill: colors.green },
  pending: { ink: colors.warning, fill: colors.yellow },
  failed: { ink: colors.danger, fill: colors.pink },
  refund: { ink: colors.text, fill: colors.blue },
};

export function PaymentStatusBadge({ label, tone }) {
  const palette = TONE_COLORS[tone] || TONE_COLORS.pending;
  return (
    <View style={[styles.badge, { backgroundColor: palette.fill }]}>
      <Text style={[styles.text, { color: palette.ink }]}>{label}</Text>
    </View>
  );
}

const styles = StyleSheet.create({
  badge: { borderRadius: radius.pill, paddingHorizontal: 10, paddingVertical: 4, alignSelf: 'flex-start' },
  text: { fontSize: 12, fontWeight: '700' },
});
