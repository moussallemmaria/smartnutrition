import { useEffect } from 'react';
import { StyleSheet, View } from 'react-native';
import Animated, {
  Easing,
  interpolate,
  useAnimatedStyle,
  useSharedValue,
  withDelay,
  withRepeat,
  withSequence,
  withTiming,
} from 'react-native-reanimated';
import { colors } from '../theme';

/**
 * Signature Welcome art: breathing pastel bloom + geometric pear mark.
 * Design-system pastels only — no photography, no emoji as the main art.
 */
export function WelcomeIllustration({ compact = false }) {
  const breath = useSharedValue(0);
  const spin = useSharedValue(0);
  const rise = useSharedValue(0);

  useEffect(() => {
    breath.value = withRepeat(
      withSequence(
        withTiming(1, { duration: 3200, easing: Easing.inOut(Easing.sin) }),
        withTiming(0, { duration: 3200, easing: Easing.inOut(Easing.sin) }),
      ),
      -1,
      false,
    );
    spin.value = withRepeat(withTiming(1, { duration: 28000, easing: Easing.linear }), -1, false);
    rise.value = withDelay(120, withTiming(1, { duration: 900, easing: Easing.out(Easing.cubic) }));
  }, [breath, rise, spin]);

  const bloomStyle = useAnimatedStyle(() => ({
    transform: [
      { scale: interpolate(breath.value, [0, 1], [1, 1.045]) },
      { rotate: `${interpolate(spin.value, [0, 1], [0, 12])}deg` },
    ],
  }));

  const coreStyle = useAnimatedStyle(() => ({
    opacity: rise.value,
    transform: [
      { translateY: interpolate(rise.value, [0, 1], [18, 0]) },
      { scale: interpolate(breath.value, [0, 1], [1, 1.03]) },
    ],
  }));

  const orbitStyle = useAnimatedStyle(() => ({
    transform: [{ rotate: `${interpolate(spin.value, [0, 1], [0, -360])}deg` }],
  }));

  const scale = compact ? 0.82 : 1;

  return (
    <View
      accessibilityRole="image"
      accessibilityLabel="Soft illustrated nutrition bowl"
      style={[styles.wrap, { transform: [{ scale }] }]}
    >
      <Animated.View style={[styles.bloom, bloomStyle]}>
        <View style={[styles.ring, styles.ringLav]} />
        <View style={[styles.ring, styles.ringPeach]} />
        <View style={[styles.ring, styles.ringYellow]} />
        <View style={[styles.ring, styles.ringBlue]} />
        <View style={[styles.ring, styles.ringGreen]} />
        <View style={styles.ringCore} />
      </Animated.View>

      <Animated.View style={[styles.orbit, orbitStyle]} pointerEvents="none">
        <View style={[styles.petal, styles.petalA]} />
        <View style={[styles.petal, styles.petalB]} />
        <View style={[styles.petal, styles.petalC]} />
        <View style={[styles.petal, styles.petalD]} />
        <View style={[styles.spark, styles.sparkA]} />
        <View style={[styles.spark, styles.sparkB]} />
        <View style={[styles.spark, styles.sparkC]} />
      </Animated.View>

      <Animated.View style={[styles.mark, coreStyle]}>
        <View style={styles.leaf} />
        <View style={styles.stem} />
        <View style={styles.pearBody} />
        <View style={styles.pearCheek} />
        <View style={styles.pearHighlight} />
      </Animated.View>
    </View>
  );
}

const styles = StyleSheet.create({
  wrap: {
    width: 280,
    height: 280,
    alignSelf: 'center',
    alignItems: 'center',
    justifyContent: 'center',
  },
  bloom: {
    ...StyleSheet.absoluteFillObject,
    alignItems: 'center',
    justifyContent: 'center',
  },
  ring: {
    position: 'absolute',
    borderRadius: 999,
  },
  ringLav: {
    width: 268,
    height: 268,
    backgroundColor: colors.lavender,
    opacity: 0.55,
  },
  ringPeach: {
    width: 232,
    height: 232,
    backgroundColor: colors.peach,
    opacity: 0.7,
  },
  ringYellow: {
    width: 196,
    height: 196,
    backgroundColor: colors.yellow,
    opacity: 0.75,
  },
  ringBlue: {
    width: 158,
    height: 158,
    backgroundColor: colors.blue,
    opacity: 0.85,
  },
  ringGreen: {
    width: 118,
    height: 118,
    backgroundColor: colors.green,
    opacity: 0.95,
  },
  ringCore: {
    width: 86,
    height: 86,
    borderRadius: 43,
    backgroundColor: colors.background,
  },
  orbit: {
    ...StyleSheet.absoluteFillObject,
  },
  petal: {
    position: 'absolute',
    borderRadius: 999,
  },
  petalA: {
    top: 28,
    left: 118,
    width: 42,
    height: 24,
    backgroundColor: colors.pink,
    transform: [{ rotate: '-18deg' }],
  },
  petalB: {
    right: 22,
    top: 118,
    width: 38,
    height: 22,
    backgroundColor: colors.green,
    transform: [{ rotate: '70deg' }],
  },
  petalC: {
    bottom: 36,
    left: 96,
    width: 40,
    height: 22,
    backgroundColor: colors.peach,
    transform: [{ rotate: '12deg' }],
  },
  petalD: {
    left: 24,
    top: 108,
    width: 36,
    height: 20,
    backgroundColor: colors.lavender,
    transform: [{ rotate: '-55deg' }],
  },
  spark: {
    position: 'absolute',
    width: 10,
    height: 10,
    borderRadius: 5,
  },
  sparkA: {
    top: 64,
    right: 58,
    backgroundColor: colors.yellow,
  },
  sparkB: {
    bottom: 72,
    right: 70,
    width: 8,
    height: 8,
    backgroundColor: colors.pink,
  },
  sparkC: {
    top: 96,
    left: 52,
    width: 7,
    height: 7,
    backgroundColor: colors.blue,
  },
  mark: {
    width: 64,
    height: 78,
    alignItems: 'center',
  },
  leaf: {
    position: 'absolute',
    top: 2,
    right: 10,
    width: 18,
    height: 12,
    borderRadius: 10,
    backgroundColor: colors.green,
    transform: [{ rotate: '28deg' }],
  },
  stem: {
    width: 4,
    height: 12,
    borderRadius: 2,
    backgroundColor: '#8CAD9D',
    marginTop: 6,
  },
  pearBody: {
    width: 46,
    height: 54,
    borderRadius: 23,
    backgroundColor: colors.yellow,
    marginTop: -2,
  },
  pearCheek: {
    position: 'absolute',
    bottom: 10,
    left: 8,
    width: 18,
    height: 18,
    borderRadius: 9,
    backgroundColor: colors.peach,
    opacity: 0.85,
  },
  pearHighlight: {
    position: 'absolute',
    top: 28,
    right: 14,
    width: 12,
    height: 18,
    borderRadius: 9,
    backgroundColor: 'rgba(255,254,252,0.7)',
  },
});
