import { router } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { useCallback, useEffect, useState } from 'react';
import { Pressable, StyleSheet, Text, View, useWindowDimensions } from 'react-native';
import Animated, { FadeIn, FadeInDown, FadeInUp, useAnimatedStyle, useSharedValue, withSpring } from 'react-native-reanimated';
import { SafeAreaView } from 'react-native-safe-area-context';
import { ButterYellowAtmosphere } from '../components/ButterYellowAtmosphere';
import { GlassSurface } from '../components/GlassSurface';
import { WelcomeNutritionOrbit } from '../components/WelcomeNutritionOrbit';
import { WELCOME_COPY, WELCOME_ORBIT_MOMENTS, WELCOME_ROUTES, WELCOME_TOKENS } from '../lib/welcomeUi';
import { loadSession } from '../session';

export default function Welcome() {
  const { width, height } = useWindowDimensions();
  const compact = height < 740;
  const narrow = width < 360;
  const [litCount, setLitCount] = useState(0);
  const ctaPulse = useSharedValue(0);

  useEffect(() => {
    loadSession().then((session) => {
      if (session) router.replace(WELCOME_ROUTES.signedInHome);
    });
  }, []);

  const onActivationChange = useCallback(
    (count, total) => {
      setLitCount(count);
      if (count === total) ctaPulse.value = withSpring(1, { damping: 10, stiffness: 160 });
      else ctaPulse.value = withSpring(0, { damping: 14, stiffness: 180 });
    },
    [ctaPulse],
  );

  const primaryAnim = useAnimatedStyle(() => ({
    transform: [{ scale: 1 + ctaPulse.value * 0.03 }],
    shadowOpacity: 0.2 + ctaPulse.value * 0.18,
  }));

  const ready = litCount === WELCOME_ORBIT_MOMENTS.length;

  return (
    <View style={styles.root}>
      <StatusBar style="dark" />
      <ButterYellowAtmosphere />

      <SafeAreaView style={styles.safe} edges={['top', 'bottom']}>
        <View
          style={[
            styles.inner,
            compact && styles.innerCompact,
            { paddingHorizontal: narrow ? 16 : 20 },
          ]}
        >
          <Animated.View entering={FadeIn.duration(600)} style={styles.topbar}>
            <View style={styles.brand} accessibilityRole="header">
              <View style={styles.avatar}>
                <Text style={styles.avatarEmoji}>🍐</Text>
              </View>
              <View>
                <Text style={styles.brandText}>{WELCOME_COPY.brand}</Text>
                <Text style={styles.brandHint}>Meal planning, made personal</Text>
              </View>
            </View>
            <View style={styles.agePill}>
              <Text style={styles.agePillText}>{WELCOME_COPY.ageLabel}</Text>
            </View>
          </Animated.View>

          <View style={styles.stage}>
            <Animated.View entering={FadeIn.delay(80).duration(800)}>
              <WelcomeNutritionOrbit compact={compact} onActivationChange={onActivationChange} />
            </Animated.View>

            <Animated.View entering={FadeInDown.delay(220).duration(700)}>
              <GlassSurface compact={compact}>
                <Text style={[styles.headline, compact && styles.headlineCompact]} accessibilityRole="header">
                  Your Nutrition,{'\n'}Your Journey.
                </Text>
                <Text style={[styles.lead, compact && styles.leadCompact]}>{WELCOME_COPY.supporting}</Text>
                <Text style={styles.playHint}>
                  {ready
                    ? 'Your day is lit — ready when you are.'
                    : 'Tap the glass plate or meal chips to light your day.'}
                </Text>
              </GlassSurface>
            </Animated.View>
          </View>

          <Animated.View entering={FadeInUp.delay(360).duration(650)} style={styles.actions}>
            <Animated.View style={primaryAnim}>
              <Pressable
                accessibilityRole="button"
                accessibilityLabel={WELCOME_COPY.getStarted}
                onPress={() => router.push(WELCOME_ROUTES.getStarted)}
                style={({ pressed }) => [
                  styles.button,
                  styles.primary,
                  ready && styles.primaryReady,
                  pressed && styles.pressed,
                ]}
              >
                <Text style={styles.primaryText}>{WELCOME_COPY.getStarted}</Text>
              </Pressable>
            </Animated.View>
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
  root: {
    flex: 1,
    backgroundColor: WELCOME_TOKENS.background,
  },
  safe: {
    flex: 1,
  },
  inner: {
    flex: 1,
    width: '100%',
    maxWidth: 440,
    alignSelf: 'center',
    paddingTop: 6,
    paddingBottom: 10,
  },
  innerCompact: {
    paddingBottom: 6,
  },
  topbar: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
  },
  brand: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
  },
  avatar: {
    width: 48,
    height: 48,
    borderRadius: 24,
    backgroundColor: 'rgba(255,254,252,0.7)',
    borderWidth: 1.5,
    borderColor: 'rgba(255,255,255,0.95)',
    alignItems: 'center',
    justifyContent: 'center',
    shadowColor: '#C9B57A',
    shadowOpacity: 0.18,
    shadowRadius: 12,
    shadowOffset: { width: 0, height: 6 },
    elevation: 3,
  },
  avatarEmoji: {
    fontSize: 22,
  },
  brandText: {
    fontSize: 16,
    fontWeight: '700',
    color: WELCOME_TOKENS.charcoal,
    letterSpacing: -0.2,
  },
  brandHint: {
    marginTop: 1,
    fontSize: 12,
    color: WELCOME_TOKENS.muted,
  },
  agePill: {
    backgroundColor: 'rgba(255,254,252,0.7)',
    borderRadius: 999,
    paddingHorizontal: 14,
    paddingVertical: 9,
    borderWidth: 1.5,
    borderColor: 'rgba(255,255,255,0.95)',
  },
  agePillText: {
    fontSize: 12,
    fontWeight: '700',
    color: WELCOME_TOKENS.charcoal,
  },
  stage: {
    flex: 1,
    justifyContent: 'center',
    gap: 16,
  },
  headline: {
    fontSize: 30,
    lineHeight: 36,
    fontWeight: '800',
    color: WELCOME_TOKENS.charcoal,
    letterSpacing: -0.9,
  },
  headlineCompact: {
    fontSize: 26,
    lineHeight: 32,
  },
  lead: {
    marginTop: 10,
    fontSize: 15,
    lineHeight: 22,
    color: WELCOME_TOKENS.muted,
  },
  leadCompact: {
    fontSize: 14,
    lineHeight: 20,
  },
  playHint: {
    marginTop: 14,
    fontSize: 13,
    fontWeight: '600',
    color: WELCOME_TOKENS.charcoal,
    opacity: 0.72,
  },
  actions: {
    gap: 10,
    paddingTop: 8,
  },
  button: {
    minHeight: 54,
    borderRadius: WELCOME_TOKENS.buttonRadius,
    alignItems: 'center',
    justifyContent: 'center',
    paddingHorizontal: 20,
  },
  primary: {
    backgroundColor: WELCOME_TOKENS.primaryButton,
    shadowColor: '#252525',
    shadowOpacity: 0.22,
    shadowRadius: 16,
    shadowOffset: { width: 0, height: 10 },
    elevation: 4,
  },
  primaryReady: {
    backgroundColor: '#1A1A1A',
  },
  secondary: {
    backgroundColor: 'rgba(255,254,252,0.62)',
    borderWidth: 1.5,
    borderColor: 'rgba(255,255,255,0.95)',
  },
  primaryText: {
    fontSize: 16,
    fontWeight: '700',
    color: WELCOME_TOKENS.primaryButtonText,
  },
  secondaryText: {
    fontSize: 16,
    fontWeight: '600',
    color: WELCOME_TOKENS.charcoal,
  },
  pressed: {
    opacity: 0.9,
    transform: [{ scale: 0.985 }],
  },
});
