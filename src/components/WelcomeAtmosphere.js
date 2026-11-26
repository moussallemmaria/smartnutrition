import { StyleSheet, View } from 'react-native';
import { ONBOARDING_TOKENS } from '../lib/onboardingTheme';

/**
 * Calm Get Started backdrop matched to IntroSplash via onboardingTheme.
 * Soft wash — no large corner circles.
 */
export function WelcomeAtmosphere() {
  return (
    <View pointerEvents="none" style={StyleSheet.absoluteFill}>
      <View style={styles.base} />
      <View style={styles.wash} />
      <View style={styles.glow} />
      <View style={styles.glowSoft} />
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
    top: '26%',
    left: '10%',
    right: '10%',
    height: '44%',
    borderRadius: 999,
    backgroundColor: ONBOARDING_TOKENS.glow,
    opacity: 0.48,
  },
  glowSoft: {
    position: 'absolute',
    top: '34%',
    left: '22%',
    right: '22%',
    height: '30%',
    borderRadius: 999,
    backgroundColor: ONBOARDING_TOKENS.cream,
    opacity: 0.4,
  },
});
