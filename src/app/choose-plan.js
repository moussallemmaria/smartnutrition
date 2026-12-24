import { router } from 'expo-router';
import { StyleSheet, Text, View } from 'react-native';
import { ScreenShell } from '../components/ScreenShell';
import { GhostButton, PrimaryButton } from '../components/ui';
import { PLAN_CHOICE_COPY, planChoices } from '../lib/planChoiceUi';
import { colors, radius } from '../theme';

/**
 * FR-083 (proposed) onboarding plan choice, reached only from the sign-up completion screen (D11, C5).
 * Optional: "Continue with Free" goes straight to profile setup and sends no request, so no subscription or
 * payment is created. "Get Premium" opens the existing Premium screen, where the server confirms any payment.
 * This screen calls no API.
 */
export default function ChoosePlanScreen() {
  const [premium, free] = planChoices();
  return (
    <ScreenShell title={PLAN_CHOICE_COPY.title} subtitle={PLAN_CHOICE_COPY.subtitle}>
      <View style={styles.list}>
        <View style={[styles.card, styles.premium]} accessible accessibilityLabel={`${premium.title}, ${premium.price}`}>
          <Text style={styles.name}>{premium.title}</Text>
          <Text style={styles.price}>{premium.price}</Text>
          <Text style={styles.body}>{premium.body}</Text>
          <Text style={styles.note}>{premium.note}</Text>
          <PrimaryButton title={premium.action} onPress={() => router.replace(premium.route)} />
        </View>
        <View style={styles.card} accessible accessibilityLabel={`${free.title}, ${free.price}`}>
          <Text style={styles.name}>{free.title}</Text>
          <Text style={styles.price}>{free.price}</Text>
          <Text style={styles.body}>{free.body}</Text>
          <GhostButton title={free.action} onPress={() => router.replace(free.route)} />
        </View>
      </View>
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  list: { gap: 16 },
  card: {
    gap: 8,
    padding: 18,
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.white,
  },
  premium: { backgroundColor: colors.green },
  name: { fontSize: 20, fontWeight: '700', color: colors.text },
  price: { fontSize: 16, fontWeight: '600', color: colors.text },
  body: { fontSize: 15, lineHeight: 21, color: colors.text },
  note: { fontSize: 13, lineHeight: 18, color: colors.muted },
});
