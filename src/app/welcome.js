import { router } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { useEffect, useState } from 'react';
import { AccessibilityInfo, Pressable, StyleSheet, Text, View, useWindowDimensions } from 'react-native';
import Animated, {
  FadeInDown,
  FadeInUp,
  useAnimatedStyle,
  useSharedValue,
  withDelay,
  withSpring,
} from 'react-native-reanimated';
import { SafeAreaView } from 'react-native-safe-area-context';
import { WelcomeAtmosphere } from '../components/WelcomeAtmosphere';
import { WelcomeHeroPlate } from '../components/WelcomeHeroPlate';
import { ONBOARDING_TOKENS } from '../lib/onboardingTheme';
import { ui } from '../theme';
import { WELCOME_COPY, WELCOME_ROUTES } from '../lib/welcomeUi';
import { loadSession } from '../session';

export default function Welcome() {
  const { width, height } = useWindowDimensions();
  const compact = height < 740;
  const narrow = width < 360;
  const [reduceMotion, setReduceMotion] = useState(false);
  const brand = useSharedValue(0);

  useEffect(() => {
    loadSession().then((session) => {
      if (session) router.replace(WELCOME_ROUTES.signedInHome);
    });
  }, []);

  useEffect(() => {
    let mounted = true;
    AccessibilityInfo.isReduceMotionEnabled?.()
      .then((enabled) => {
        if (mounted) setReduceMotion(Boolean(enabled));
      })
      .catch(() => {});
    const sub = AccessibilityInfo.addEventListener?.('reduceMotionChanged', (enabled) => {
      setReduceMotion(Boolean(enabled));
    });
    return () => {
      mounted = false;
      sub?.remove?.();
    };
  }, []);

  useEffect(() => {
    brand.value = withDelay(40, withSpring(1, { damping: 16, stiffness: 130 }));
  }, [brand]);

  const brandStyle = useAnimatedStyle(() => ({
    opacity: brand.value,
    transform: [{ translateY: (1 - brand.value) * 8 }],
  }));

  return (
    <View style={styles.root}>
      <StatusBar style="dark" />
      <WelcomeAtmosphere />

      <SafeAreaView style={styles.safe} edges={['top', 'bottom']}>
        <View
          style={[
            styles.inner,
            compact && styles.innerCompact,
            { paddingHorizontal: narrow ? 22 : 30 },
          ]}
        >
          <Animated.View style={[styles.topbar, brandStyle]}>
            <View style={styles.brand} accessibilityRole="header">
              <View style={styles.mark}>
                <View style={styles.markCore} />
                <View style={styles.markLeaf} />
              </View>
              <Text style={styles.brandText}>{WELCOME_COPY.brand}</Text>
            </View>
            <Text style={styles.ageLabel}>{WELCOME_COPY.ageLabel}</Text>
          </Animated.View>

          <View style={[styles.stage, compact && styles.stageCompact]}>
            <WelcomeHeroPlate compact={compact} reduceMotion={reduceMotion} />

            <Animated.View
              entering={reduceMotion ? undefined : FadeInDown.delay(420).duration(620)}
              style={styles.copyBlock}
            >
              <Text style={[styles.headline, compact && styles.headlineCompact]} accessibilityRole="header">
                {WELCOME_COPY.headline}
              </Text>
              <Text style={[styles.lead, compact && styles.leadCompact]}>{WELCOME_COPY.supporting}</Text>
            </Animated.View>
          </View>

          <Animated.View
            entering={reduceMotion ? undefined : FadeInUp.delay(560).duration(560)}
            style={[styles.actions, compact && styles.actionsCompact]}
          >
            <Pressable
              accessibilityRole="button"
              accessibilityLabel={WELCOME_COPY.getStarted}
              onPress={() => router.push(WELCOME_ROUTES.getStarted)}
              style={({ pressed }) => [styles.button, styles.primary, pressed && styles.pressed]}
            >
              <Text style={styles.primaryText}>{WELCOME_COPY.getStarted}</Text>
            </Pressable>
            <Pressable
              accessibilityRole="button"
              accessibilityLabel={WELCOME_COPY.signIn}
              onPress={() => router.push(WELCOME_ROUTES.signIn)}
              style={({ pressed }) => [styles.button, styles.secondary, pressed && styles.pressed]}
            >
              <Text style={styles.secondaryText}>{WELCOME_COPY.signIn}</Text>
            </Pressable>
          </Animated.View>
        </View>
      </SafeAreaView>
    </View>
  );
}

const styles = StyleSheet.create({
  // Same calm page color as Home and the startup splash.
  root: {
    flex: 1,
    backgroundColor: ui.page,
  },
  safe: {
    flex: 1,
  },
  inner: {
    flex: 1,
    width: '100%',
    maxWidth: 440,
    alignSelf: 'center',
    paddingTop: 10,
    paddingBottom: 14,
  },
  innerCompact: {
    paddingTop: 6,
    paddingBottom: 10,
  },
  topbar: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    marginBottom: 4,
  },
  brand: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 10,
  },
  mark: {
    width: 36,
    height: 36,
    borderRadius: 18,
    backgroundColor: 'rgba(255,254,252,0.92)',
    borderWidth: 1.5,
    borderColor: 'rgba(255,255,255,0.95)',
    alignItems: 'center',
    justifyContent: 'center',
  },
  markCore: {
    width: 14,
    height: 14,
    borderRadius: 7,
    backgroundColor: ONBOARDING_TOKENS.butterDeep,
  },
  markLeaf: {
    position: 'absolute',
    top: 6,
    right: 7,
    width: 8,
    height: 10,
    borderRadius: 6,
    backgroundColor: ONBOARDING_TOKENS.mealBroccoli[1],
    transform: [{ rotate: '28deg' }],
  },
  brandText: {
    fontSize: 17,
    fontWeight: '700',
    color: ONBOARDING_TOKENS.charcoal,
    letterSpacing: -0.3,
  },
  ageLabel: {
    fontSize: 12,
    fontWeight: '600',
    color: ONBOARDING_TOKENS.muted,
    letterSpacing: 0.2,
  },
  stage: {
    flex: 1,
    justifyContent: 'center',
    alignItems: 'center',
    gap: 28,
    paddingTop: 8,
    paddingBottom: 12,
  },
  stageCompact: {
    gap: 20,
    paddingTop: 4,
    paddingBottom: 8,
  },
  copyBlock: {
    width: '100%',
    alignItems: 'center',
    paddingHorizontal: 6,
  },
  headline: {
    fontSize: 32,
    lineHeight: 38,
    fontWeight: '800',
    color: ONBOARDING_TOKENS.charcoal,
    letterSpacing: -0.9,
    textAlign: 'center',
  },
  headlineCompact: {
    fontSize: 28,
    lineHeight: 34,
  },
  lead: {
    marginTop: 14,
    fontSize: 15,
    lineHeight: 22,
    color: ONBOARDING_TOKENS.muted,
    textAlign: 'center',
    maxWidth: 330,
  },
  leadCompact: {
    fontSize: 14,
    lineHeight: 20,
    marginTop: 10,
  },
  actions: {
    gap: 12,
    paddingTop: 8,
  },
  actionsCompact: {
    gap: 10,
    paddingTop: 4,
  },
  button: {
    minHeight: 54,
    borderRadius: ONBOARDING_TOKENS.buttonRadius,
    alignItems: 'center',
    justifyContent: 'center',
    paddingHorizontal: 20,
  },
  primary: {
    backgroundColor: ONBOARDING_TOKENS.primaryButton,
    shadowColor: '#252525',
    shadowOpacity: 0.16,
    shadowRadius: 12,
    shadowOffset: { width: 0, height: 7 },
    elevation: 3,
  },
  secondary: {
    backgroundColor: 'transparent',
    borderWidth: 1.5,
    borderColor: 'rgba(37,37,37,0.12)',
  },
  primaryText: {
    fontSize: 16,
    fontWeight: '700',
    color: ONBOARDING_TOKENS.primaryButtonText,
  },
  secondaryText: {
    fontSize: 16,
    fontWeight: '600',
    color: ONBOARDING_TOKENS.charcoal,
  },
  pressed: {
    opacity: 0.9,
    transform: [{ scale: 0.985 }],
  },
});
