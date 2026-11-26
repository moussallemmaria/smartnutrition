import { StyleSheet, View } from 'react-native';
import { ONBOARDING_TOKENS } from '../lib/onboardingTheme';

/**
 * Soft warm-pastel depth for authentication screens.
 * Matched to Intro / Get Started lightness (WelcomeAtmosphere), with gentle accent washes.
 * Export name kept for compatibility with older AuthLayout imports/tests.
 */
export function ButterYellowAtmosphere() {
  return (
    <View pointerEvents="none" style={StyleSheet.absoluteFill}>
      <View style={styles.base} />
      <View style={styles.wash} />
      <View style={styles.glow} />
      <View style={styles.glowSoft} />
      <View style={styles.peachHint} />
    </View>
  );
}

const styles = StyleSheet.create({
  base: {
    ...StyleSheet.absoluteFillObject,
    backgroundColor: ONBOARDING_TOKENS.background,
  },
  wash: {
    ...StyleSheet.absoluteFillObject,
    backgroundColor: ONBOARDING_TOKENS.glow,
    opacity: 0.28,
  },
  glow: {
    position: 'absolute',
    top: '18%',
    left: '8%',
    right: '8%',
    height: '42%',
    borderRadius: 999,
    backgroundColor: ONBOARDING_TOKENS.accent,
    opacity: 0.26,
  },
  glowSoft: {
    position: 'absolute',
    top: '28%',
    left: '18%',
    right: '18%',
    height: '28%',
    borderRadius: 999,
    backgroundColor: ONBOARDING_TOKENS.cream,
    opacity: 0.42,
  },
  peachHint: {
    position: 'absolute',
    bottom: '8%',
    right: '12%',
    width: 120,
    height: 120,
    borderRadius: 999,
    backgroundColor: ONBOARDING_TOKENS.peach,
    opacity: 0.2,
  },
});
