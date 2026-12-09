import { useEffect } from 'react';
import { StyleSheet, Text, View, useWindowDimensions } from 'react-native';
import Animated, {
  Easing,
  cancelAnimation,
  useAnimatedStyle,
  useSharedValue,
  withDelay,
  withRepeat,
  withSequence,
  withSpring,
  withTiming,
} from 'react-native-reanimated';
import { SafeAreaView } from 'react-native-safe-area-context';
import {
  INTRO_COPY,
  INTRO_FOODS,
  INTRO_TOKENS,
  compactFoodLayout,
  layoutScaleForHeight,
  shouldSkipEntrance,
} from '../lib/introSplashUi';
import { FoodIllustration } from './intro/FoodIllustrations';
import { ui } from '../theme';

/**
 * Premium cold-start intro: brand center, orbital rings, staggered food settle,
 * soft tagline, then gentle float. No interaction required.
 */
export function IntroSplash({ reduceMotion = false, alreadyPlayed = false }) {
  const { width, height } = useWindowDimensions();
  const scale = layoutScaleForHeight(height);
  const foods = compactFoodLayout(INTRO_FOODS, scale);
  const skip = shouldSkipEntrance(alreadyPlayed, reduceMotion);
  const stage = Math.min(width - 32, 360 * scale);

  const bg = useSharedValue(skip ? 1 : 0);
  const brand = useSharedValue(skip ? 1 : 0);
  const rings = useSharedValue(skip ? 1 : 0);
  const tagline = useSharedValue(skip ? 1 : 0);

  useEffect(() => {
    if (skip) {
      bg.value = 1;
      brand.value = 1;
      rings.value = 1;
      tagline.value = 1;
      return;
    }

    bg.value = withTiming(1, { duration: 520, easing: Easing.out(Easing.cubic) });
    brand.value = withDelay(
      120,
      withSpring(1, { damping: 16, stiffness: 120, mass: 0.9 }),
    );
    rings.value = withDelay(
      220,
      withTiming(1, { duration: 900, easing: Easing.out(Easing.cubic) }),
    );
    tagline.value = withDelay(
      2100,
      withTiming(1, { duration: 650, easing: Easing.out(Easing.cubic) }),
    );

    return () => {
      cancelAnimation(bg);
      cancelAnimation(brand);
      cancelAnimation(rings);
      cancelAnimation(tagline);
    };
  }, [alreadyPlayed, bg, brand, reduceMotion, rings, skip, tagline]);

  const bgStyle = useAnimatedStyle(() => ({
    opacity: bg.value,
  }));

  const brandStyle = useAnimatedStyle(() => ({
    opacity: brand.value,
    transform: [
      { scale: 0.86 + brand.value * 0.14 },
      { translateY: (1 - brand.value) * 12 },
    ],
  }));

  const ringStyle = useAnimatedStyle(() => ({
    opacity: rings.value * 0.95,
    transform: [{ scale: 0.88 + rings.value * 0.12 }],
  }));

  const tagStyle = useAnimatedStyle(() => ({
    opacity: tagline.value,
    transform: [{ translateY: (1 - tagline.value) * 14 }],
  }));

  return (
    <View style={styles.root} accessibilityLabel="SmartNutrition introduction">
      <Animated.View style={[StyleSheet.absoluteFill, bgStyle]} pointerEvents="none">
        <View style={[styles.wash, { backgroundColor: ui.page }]} />
        <View style={[styles.blob, styles.blobTL]} />
        <View style={[styles.blob, styles.blobTR]} />
        <View style={[styles.blob, styles.blobBL]} />
        <View style={[styles.blob, styles.blobBR]} />
      </Animated.View>

      <SafeAreaView style={styles.safe} edges={['top', 'bottom']}>
        <View style={[styles.stage, { width: stage, height: stage * 1.08 }]}>
          <Animated.View style={[styles.rings, ringStyle]} pointerEvents="none">
            <View style={[styles.orbit, styles.orbitOuter]} />
            <View style={[styles.orbit, styles.orbitMid]} />
            <View style={[styles.orbit, styles.orbitInner]} />
            <View style={styles.orbitDots}>
              <View style={[styles.dot, { backgroundColor: INTRO_TOKENS.peach, top: '8%', left: '48%' }]} />
              <View style={[styles.dot, { backgroundColor: INTRO_TOKENS.lavender, top: '42%', right: '6%' }]} />
              <View style={[styles.dot, { backgroundColor: INTRO_TOKENS.green, bottom: '12%', left: '20%' }]} />
              <View style={[styles.dot, { backgroundColor: INTRO_TOKENS.blue, top: '30%', left: '8%' }]} />
            </View>
          </Animated.View>

          {foods.map((food) => (
            <OrbitFood key={food.id} food={food} stage={stage} skip={skip} reduceMotion={reduceMotion} />
          ))}

          <Animated.View style={[styles.brandBlock, brandStyle]}>
            <View style={styles.mark}>
              <View style={styles.markCore} />
              <View style={styles.markLeaf} />
            </View>
            <Text style={styles.brandName} accessibilityRole="header">
              {INTRO_COPY.brand}
            </Text>
          </Animated.View>
        </View>

        <Animated.View style={[styles.tagWrap, tagStyle]}>
          <Text style={styles.tagline}>{INTRO_COPY.tagline}</Text>
        </Animated.View>
      </SafeAreaView>
    </View>
  );
}

function OrbitFood({ food, stage, skip, reduceMotion }) {
  const progress = useSharedValue(skip ? 1 : 0);
  const float = useSharedValue(0);

  useEffect(() => {
    if (skip) {
      progress.value = 1;
      if (!reduceMotion) {
        float.value = withDelay(
          200,
          withRepeat(
            withSequence(
              withTiming(1, { duration: food.floatDuration, easing: Easing.inOut(Easing.sin) }),
              withTiming(0, { duration: food.floatDuration, easing: Easing.inOut(Easing.sin) }),
            ),
            -1,
            false,
          ),
        );
      }
      return () => {
        cancelAnimation(progress);
        cancelAnimation(float);
      };
    }

    progress.value = withDelay(
      food.delayMs,
      withSpring(1, { damping: 13, stiffness: 118, mass: 0.85 }),
    );

    float.value = withDelay(
      food.delayMs + 900,
      withRepeat(
        withSequence(
          withTiming(1, { duration: food.floatDuration, easing: Easing.inOut(Easing.sin) }),
          withTiming(0, { duration: food.floatDuration, easing: Easing.inOut(Easing.sin) }),
        ),
        -1,
        false,
      ),
    );

    return () => {
      cancelAnimation(progress);
      cancelAnimation(float);
    };
  }, [float, food.delayMs, food.floatDuration, progress, reduceMotion, skip]);

  const style = useAnimatedStyle(() => {
    const p = progress.value;
    const enterX = food.enter.x * (1 - p);
    const enterY = food.enter.y * (1 - p);
    const settleRotate = food.enter.rotate * (1 - p);
    const floatY = (float.value - 0.5) * 2 * food.floatAmp;
    const floatRot = (float.value - 0.5) * 2 * 2.2;
    return {
      opacity: Math.min(1, p * 1.15),
      transform: [
        { translateX: food.x + enterX },
        { translateY: food.y + enterY + floatY },
        { rotate: `${settleRotate + floatRot}deg` },
        { scale: 0.72 + p * 0.28 },
      ],
    };
  });

  return (
    <Animated.View
      style={[
        styles.foodWrap,
        {
          width: food.size,
          height: food.size,
          marginLeft: -food.size / 2,
          marginTop: -food.size / 2,
          left: stage / 2,
          top: stage / 2,
        },
        style,
      ]}
      pointerEvents="none"
    >
      <FoodIllustration kind={food.kind} size={food.size} />
    </Animated.View>
  );
}

const styles = StyleSheet.create({
  // Same calm page and tones as Home (2026-12-08); logo and animation unchanged.
  root: {
    flex: 1,
    backgroundColor: ui.page,
  },
  wash: {
    ...StyleSheet.absoluteFillObject,
  },
  blob: {
    position: 'absolute',
    borderRadius: 999,
  },
  blobTL: {
    top: -100,
    left: -90,
    width: 260,
    height: 260,
    backgroundColor: ui.sand,
    opacity: 0.9,
  },
  blobTR: {
    top: 60,
    right: -110,
    width: 240,
    height: 240,
    backgroundColor: ui.sage,
    opacity: 0.55,
  },
  blobBL: {
    bottom: 40,
    left: -120,
    width: 250,
    height: 250,
    backgroundColor: ui.lavender,
    opacity: 0.5,
  },
  blobBR: {
    bottom: -90,
    right: -80,
    width: 280,
    height: 280,
    backgroundColor: ui.mist,
    opacity: 0.55,
  },
  safe: {
    flex: 1,
    alignItems: 'center',
    justifyContent: 'center',
    paddingHorizontal: 16,
  },
  stage: {
    alignItems: 'center',
    justifyContent: 'center',
  },
  rings: {
    ...StyleSheet.absoluteFillObject,
    alignItems: 'center',
    justifyContent: 'center',
  },
  orbit: {
    position: 'absolute',
    borderWidth: 1.5,
    borderColor: INTRO_TOKENS.orbit,
    borderRadius: 999,
    backgroundColor: 'transparent',
  },
  orbitOuter: {
    width: '100%',
    height: '100%',
    borderStyle: 'dashed',
  },
  orbitMid: {
    width: '78%',
    height: '78%',
    borderColor: INTRO_TOKENS.orbitSoft,
  },
  orbitInner: {
    width: '52%',
    height: '52%',
    borderColor: INTRO_TOKENS.orbitInner,
  },
  orbitDots: {
    ...StyleSheet.absoluteFillObject,
  },
  dot: {
    position: 'absolute',
    width: 8,
    height: 8,
    borderRadius: 4,
    opacity: 0.85,
  },
  brandBlock: {
    alignItems: 'center',
    gap: 12,
    zIndex: 4,
    paddingHorizontal: 16,
  },
  mark: {
    width: 72,
    height: 72,
    borderRadius: 36,
    backgroundColor: 'rgba(255,254,252,0.78)',
    borderWidth: 1.5,
    borderColor: 'rgba(255,255,255,0.95)',
    alignItems: 'center',
    justifyContent: 'center',
    shadowColor: INTRO_TOKENS.shadow,
    shadowOpacity: 0.28,
    shadowRadius: 18,
    shadowOffset: { width: 0, height: 10 },
    elevation: 5,
  },
  markCore: {
    width: 28,
    height: 28,
    borderRadius: 14,
    backgroundColor: INTRO_TOKENS.markCore,
  },
  markLeaf: {
    position: 'absolute',
    top: 14,
    right: 16,
    width: 14,
    height: 18,
    borderRadius: 10,
    backgroundColor: INTRO_TOKENS.markLeaf,
    transform: [{ rotate: '28deg' }],
  },
  brandName: {
    fontSize: 28,
    fontWeight: '800',
    color: INTRO_TOKENS.charcoal,
    letterSpacing: -0.6,
    textAlign: 'center',
  },
  foodWrap: {
    position: 'absolute',
    zIndex: 3,
    alignItems: 'center',
    justifyContent: 'center',
  },
  tagWrap: {
    marginTop: 28,
    paddingHorizontal: 24,
  },
  tagline: {
    fontSize: 16,
    lineHeight: 24,
    fontWeight: '600',
    color: INTRO_TOKENS.muted,
    textAlign: 'center',
    letterSpacing: -0.1,
  },
});
