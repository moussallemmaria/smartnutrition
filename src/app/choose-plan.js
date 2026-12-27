import { router } from 'expo-router';
import Ionicons from '@expo/vector-icons/Ionicons';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import { ScreenShell } from '../components/ScreenShell';
import { PLAN_CHOICE_COPY, planChoices } from '../lib/planChoiceUi';
import { colors, font, ui, uiRadius } from '../theme';

/**
 * FR-083 (proposed) onboarding plan choice, reached only from the sign-up completion screen (D11, C5).
 * Optional: "Continue with Free" goes straight to profile setup and sends no request, so no subscription or
 * payment is created. "Get Premium" opens the existing Premium screen, where the server confirms any payment.
 * This screen calls no API.
 */
export default function ChoosePlanScreen() {
  const [premium, free] = planChoices();
  return (
    <ScreenShell>
      {/* Welcome header */}
      <View style={styles.hero}>
        <View style={styles.heroMark}>
          <Ionicons name="leaf" size={22} color={ui.sageInk} />
        </View>
        <Text style={styles.heroTitle} accessibilityRole="header">{PLAN_CHOICE_COPY.title}</Text>
        <View style={styles.heroHint}>
          <Ionicons name="swap-horizontal-outline" size={14} color={ui.sageInk} />
          <Text style={styles.heroHintText}>{PLAN_CHOICE_COPY.subtitle}</Text>
        </View>
      </View>

      <View style={styles.list}>
        {/* Premium */}
        <View style={[styles.card, styles.premiumCard]} accessible accessibilityLabel={`${premium.title}, ${premium.price}`}>
          <View style={styles.cardHead}>
            <View style={[styles.planIcon, styles.premiumIcon]}>
              <Ionicons name="sparkles" size={20} color={ui.card} />
            </View>
            <View style={styles.grow}>
              <Text style={styles.name}>{premium.title}</Text>
              <Text style={styles.premiumPrice}>{premium.price}</Text>
            </View>
            <View style={styles.ribbon}>
              <Ionicons name="star" size={11} color={ui.ink} />
              <Text style={styles.ribbonText}>Full access</Text>
            </View>
          </View>
          <View style={styles.divider} />
          <View style={styles.benefit}>
            <Ionicons name="checkmark-circle" size={18} color={ui.sageInk} style={styles.benefitIcon} />
            <Text style={styles.body}>{premium.body}</Text>
          </View>
          <View style={styles.noteBox}>
            <Ionicons name="shield-checkmark-outline" size={15} color={ui.ink} style={styles.benefitIcon} />
            <Text style={styles.note}>{premium.note}</Text>
          </View>
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={premium.action}
            onPress={() => router.replace(premium.route)}
            style={({ pressed }) => [styles.primary, pressed && styles.pressed]}
          >
            <Text style={styles.primaryText}>{premium.action}</Text>
            <Ionicons name="arrow-forward" size={17} color={ui.card} />
          </Pressable>
        </View>

        {/* Free */}
        <View style={[styles.card, styles.freeCard]} accessible accessibilityLabel={`${free.title}, ${free.price}`}>
          <View style={styles.cardHead}>
            <View style={[styles.planIcon, styles.freeIcon]}>
              <Ionicons name="nutrition-outline" size={20} color={ui.sageInk} />
            </View>
            <View style={styles.grow}>
              <Text style={styles.name}>{free.title}</Text>
              <Text style={styles.freePrice}>{free.price}</Text>
            </View>
          </View>
          <View style={styles.divider} />
          <View style={styles.benefit}>
            <Ionicons name="checkmark-circle-outline" size={18} color={ui.sageInk} style={styles.benefitIcon} />
            <Text style={styles.body}>{free.body}</Text>
          </View>
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={free.action}
            onPress={() => router.replace(free.route)}
            style={({ pressed }) => [styles.secondary, pressed && styles.pressed]}
          >
            <Text style={styles.secondaryText}>{free.action}</Text>
          </Pressable>
        </View>
      </View>
    </ScreenShell>
  );
}

const styles = StyleSheet.create({
  hero: {
    alignItems: 'center',
    gap: 8,
    paddingVertical: 20,
    paddingHorizontal: 18,
    marginBottom: 16,
    borderRadius: uiRadius.tile,
    backgroundColor: ui.sage,
  },
  heroMark: {
    width: 46,
    height: 46,
    borderRadius: 23,
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: ui.card,
  },
  heroTitle: { fontFamily: font.bold, fontSize: 23, lineHeight: 29, color: ui.ink, textAlign: 'center', letterSpacing: -0.4 },
  heroHint: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 6,
    paddingVertical: 6,
    paddingHorizontal: 12,
    borderRadius: 14,
    backgroundColor: ui.card,
    maxWidth: '100%',
  },
  heroHintText: { flexShrink: 1, fontFamily: font.medium, fontSize: 12, lineHeight: 16, color: ui.ink },
  list: { gap: 14 },
  card: { gap: 12, padding: 18, borderRadius: uiRadius.tile },
  premiumCard: { backgroundColor: ui.card, borderWidth: 2, borderColor: ui.sageInk },
  freeCard: { backgroundColor: ui.card, borderWidth: 1, borderColor: ui.line },
  cardHead: { flexDirection: 'row', alignItems: 'center', gap: 12 },
  grow: { flex: 1, minWidth: 0 },
  planIcon: { width: 42, height: 42, borderRadius: 21, alignItems: 'center', justifyContent: 'center' },
  premiumIcon: { backgroundColor: ui.sageInk },
  freeIcon: { backgroundColor: ui.sage },
  name: { fontFamily: font.bold, fontSize: 19, color: ui.ink },
  premiumPrice: { fontFamily: font.semibold, fontSize: 15, color: ui.sageInk, marginTop: 1 },
  freePrice: { fontFamily: font.semibold, fontSize: 15, color: ui.inkSoft, marginTop: 1 },
  ribbon: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 4,
    paddingVertical: 4,
    paddingHorizontal: 9,
    borderRadius: 12,
    backgroundColor: colors.pink,
  },
  ribbonText: { fontFamily: font.semibold, fontSize: 11, color: ui.ink },
  divider: { height: StyleSheet.hairlineWidth, backgroundColor: ui.line },
  benefit: { flexDirection: 'row', alignItems: 'flex-start', gap: 8 },
  benefitIcon: { marginTop: 2 },
  body: { flex: 1, fontFamily: font.regular, fontSize: 14, lineHeight: 21, color: ui.ink },
  noteBox: {
    flexDirection: 'row',
    alignItems: 'flex-start',
    gap: 8,
    padding: 11,
    borderRadius: 14,
    backgroundColor: colors.pink,
  },
  note: { flex: 1, fontFamily: font.regular, fontSize: 12, lineHeight: 17, color: ui.ink },
  primary: {
    minHeight: 52,
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'center',
    gap: 8,
    borderRadius: uiRadius.pill,
    backgroundColor: ui.sageInk,
  },
  primaryText: { fontFamily: font.semibold, fontSize: 16, color: ui.card },
  secondary: {
    minHeight: 50,
    alignItems: 'center',
    justifyContent: 'center',
    borderRadius: uiRadius.pill,
    backgroundColor: ui.sage,
  },
  secondaryText: { fontFamily: font.semibold, fontSize: 15, color: ui.sageInk },
  pressed: { opacity: 0.85 },
});
