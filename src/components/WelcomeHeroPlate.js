import { useEffect } from 'react';
import { StyleSheet, View } from 'react-native';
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
import { ONBOARDING_TOKENS } from '../lib/onboardingTheme';

/**
 * Get Started hero: a cream plate filled with a balanced pastel meal.
 * Pieces fall into place with staggered springs, then rest with a whisper of motion.
 * Distinct from IntroSplash (no orbital ring of foods around the brand).
 */

/** Positions are fractions of plate size, centered at plate mid. */
const MEAL_PIECES = Object.freeze([
  Object.freeze({
    id: 'greens',
    delay: 220,
    fromY: -56,
    x: 0,
    y: 0.02,
    render: (s) => <GreensBed size={s} />,
  }),
  Object.freeze({
    id: 'grain',
    delay: 340,
    fromY: -70,
    x: -0.16,
    y: 0.04,
    render: (s) => <GrainScoop size={s * 0.42} />,
  }),
  Object.freeze({
    id: 'protein',
    delay: 440,
    fromY: -64,
    x: 0.14,
    y: -0.02,
    render: (s) => <ProteinFillet size={s * 0.38} />,
  }),
  Object.freeze({
    id: 'broccoli',
    delay: 520,
    fromY: -78,
    x: -0.22,
    y: -0.16,
    render: (s) => <BroccoliBit size={s * 0.22} />,
  }),
  Object.freeze({
    id: 'tomato',
    delay: 580,
    fromY: -72,
    x: 0.22,
    y: 0.16,
    render: (s) => <CherryTomato size={s * 0.14} />,
  }),
  Object.freeze({
    id: 'avocado',
    delay: 640,
    fromY: -68,
    x: 0.08,
    y: 0.18,
    render: (s) => <AvocadoSlice size={s * 0.2} />,
  }),
  Object.freeze({
    id: 'cucumber',
    delay: 700,
    fromY: -60,
    x: -0.08,
    y: 0.2,
    render: (s) => <CucumberRounds size={s * 0.18} />,
  }),
  Object.freeze({
    id: 'lemon',
    delay: 760,
    fromY: -74,
    x: 0.24,
    y: -0.14,
    render: (s) => <LemonWedge size={s * 0.16} />,
  }),
]);

export function WelcomeHeroPlate({ compact = false, reduceMotion = false }) {
  const size = compact ? 196 : 228;
  const breath = useSharedValue(0);
  const plate = useSharedValue(reduceMotion ? 1 : 0);

  useEffect(() => {
    if (reduceMotion) {
      plate.value = 1;
      return;
    }
    plate.value = withSpring(1, { damping: 16, stiffness: 108, mass: 0.9 });
    breath.value = withDelay(
      1400,
      withRepeat(
        withSequence(
          withTiming(1, { duration: 4200, easing: Easing.inOut(Easing.sin) }),
          withTiming(0, { duration: 4200, easing: Easing.inOut(Easing.sin) }),
        ),
        -1,
        false,
      ),
    );
    return () => {
      cancelAnimation(plate);
      cancelAnimation(breath);
    };
  }, [breath, plate, reduceMotion]);

  const plateStyle = useAnimatedStyle(() => ({
    opacity: plate.value,
    transform: [
      { scale: (0.92 + plate.value * 0.08) * (1 + breath.value * 0.012) },
      { translateY: (1 - plate.value) * 14 },
    ],
  }));

  return (
    <View style={[styles.wrap, { width: size + 24, height: size + 24 }]} accessibilityLabel="Balanced nutrition plate">
      <Animated.View
        style={[
          styles.plate,
          {
            width: size,
            height: size,
            borderRadius: size / 2,
          },
          plateStyle,
        ]}
      >
        <View style={[styles.rim, { width: size * 0.92, height: size * 0.92, borderRadius: size * 0.46 }]} />
        <View style={[styles.well, { width: size * 0.78, height: size * 0.78, borderRadius: size * 0.39 }]}>
          {MEAL_PIECES.map((piece) => (
            <MealPiece key={piece.id} piece={piece} plateSize={size * 0.78} reduceMotion={reduceMotion} />
          ))}
        </View>
      </Animated.View>
    </View>
  );
}

function MealPiece({ piece, plateSize, reduceMotion }) {
  const progress = useSharedValue(reduceMotion ? 1 : 0);
  const rest = useSharedValue(0);

  useEffect(() => {
    if (reduceMotion) {
      progress.value = 1;
      return;
    }
    progress.value = withDelay(
      piece.delay,
      withSpring(1, { damping: 13, stiffness: 126, mass: 0.82 }),
    );
    // Extremely subtle rest motion — only a couple of pieces drift a little.
    if (piece.id === 'greens' || piece.id === 'lemon') {
      rest.value = withDelay(
        piece.delay + 900,
        withRepeat(
          withSequence(
            withTiming(1, { duration: 3800, easing: Easing.inOut(Easing.sin) }),
            withTiming(0, { duration: 3800, easing: Easing.inOut(Easing.sin) }),
          ),
          -1,
          false,
        ),
      );
    }
    return () => {
      cancelAnimation(progress);
      cancelAnimation(rest);
    };
  }, [piece.delay, piece.id, progress, reduceMotion, rest]);

  const style = useAnimatedStyle(() => {
    const p = progress.value;
    const drift = (rest.value - 0.5) * 2.4;
    return {
      opacity: Math.min(1, p * 1.25),
      transform: [
        { translateX: piece.x * plateSize },
        { translateY: piece.y * plateSize + piece.fromY * (1 - p) + drift },
        { scale: 0.7 + p * 0.3 },
        { rotate: `${(1 - p) * 10}deg` },
      ],
    };
  });

  return (
    <Animated.View pointerEvents="none" style={[styles.piece, style]}>
      {piece.render(plateSize)}
    </Animated.View>
  );
}

function GreensBed({ size }) {
  const w = size * 0.72;
  const [a, b, c] = ONBOARDING_TOKENS.mealGreens;
  return (
    <View style={{ width: w, height: w * 0.7, alignItems: 'center', justifyContent: 'center' }}>
      <View style={[styles.leafFan, { width: w * 0.55, height: w * 0.34, backgroundColor: a, transform: [{ rotate: '-18deg' }] }]} />
      <View style={[styles.leafFan, { width: w * 0.6, height: w * 0.36, backgroundColor: b, marginTop: -w * 0.16 }]} />
      <View style={[styles.leafFan, { width: w * 0.5, height: w * 0.3, backgroundColor: c, marginTop: -w * 0.14, transform: [{ rotate: '16deg' }] }]} />
    </View>
  );
}

function GrainScoop({ size }) {
  return (
    <View
      style={{
        width: size,
        height: size * 0.72,
        borderRadius: size * 0.36,
        backgroundColor: ONBOARDING_TOKENS.mealGrain,
        borderWidth: 1,
        borderColor: ONBOARDING_TOKENS.mealGrainEdge,
        overflow: 'hidden',
      }}
    >
      <View style={{ position: 'absolute', top: size * 0.18, left: size * 0.16, width: 4, height: 4, borderRadius: 2, backgroundColor: ONBOARDING_TOKENS.mealGrainSpeck }} />
      <View style={{ position: 'absolute', top: size * 0.34, left: size * 0.4, width: 3, height: 3, borderRadius: 2, backgroundColor: ONBOARDING_TOKENS.mealGrainSpeck }} />
      <View style={{ position: 'absolute', top: size * 0.42, left: size * 0.24, width: 3, height: 3, borderRadius: 2, backgroundColor: ONBOARDING_TOKENS.cream }} />
    </View>
  );
}

function ProteinFillet({ size }) {
  return (
    <View
      style={{
        width: size,
        height: size * 0.55,
        borderRadius: size * 0.28,
        backgroundColor: ONBOARDING_TOKENS.mealProtein,
        borderWidth: 1.5,
        borderColor: ONBOARDING_TOKENS.mealProteinEdge,
        transform: [{ rotate: '18deg' }],
      }}
    >
      <View
        style={{
          position: 'absolute',
          top: '28%',
          left: '18%',
          right: '18%',
          height: 2,
          borderRadius: 2,
          backgroundColor: 'rgba(255,254,252,0.55)',
        }}
      />
    </View>
  );
}

function BroccoliBit({ size }) {
  const [a, b, c] = ONBOARDING_TOKENS.mealBroccoli;
  return (
    <View style={{ width: size, height: size, alignItems: 'center', justifyContent: 'flex-end' }}>
      <View style={{ flexDirection: 'row', marginBottom: -size * 0.08, zIndex: 1 }}>
        <View style={{ width: size * 0.42, height: size * 0.42, borderRadius: 99, backgroundColor: a, marginRight: -size * 0.08 }} />
        <View style={{ width: size * 0.5, height: size * 0.5, borderRadius: 99, backgroundColor: b }} />
        <View style={{ width: size * 0.4, height: size * 0.4, borderRadius: 99, backgroundColor: c, marginLeft: -size * 0.08 }} />
      </View>
      <View style={{ width: size * 0.18, height: size * 0.28, borderRadius: 4, backgroundColor: ONBOARDING_TOKENS.mealStem }} />
    </View>
  );
}

function CherryTomato({ size }) {
  return (
    <View
      style={{
        width: size,
        height: size,
        borderRadius: size / 2,
        backgroundColor: ONBOARDING_TOKENS.mealTomato,
        borderWidth: 1,
        borderColor: ONBOARDING_TOKENS.mealTomatoEdge,
        alignItems: 'center',
      }}
    >
      <View
        style={{
          marginTop: size * 0.12,
          width: size * 0.22,
          height: size * 0.14,
          borderRadius: 3,
          backgroundColor: ONBOARDING_TOKENS.mealStem,
        }}
      />
    </View>
  );
}

function AvocadoSlice({ size }) {
  return (
    <View
      style={{
        width: size,
        height: size * 1.15,
        borderRadius: size * 0.5,
        backgroundColor: ONBOARDING_TOKENS.mealAvocado,
        borderWidth: 1.5,
        borderColor: ONBOARDING_TOKENS.mealAvocadoEdge,
        alignItems: 'center',
        justifyContent: 'center',
        transform: [{ rotate: '-22deg' }],
      }}
    >
      <View
        style={{
          width: size * 0.42,
          height: size * 0.42,
          borderRadius: size * 0.21,
          backgroundColor: ONBOARDING_TOKENS.mealPit,
        }}
      />
    </View>
  );
}

function CucumberRounds({ size }) {
  const [a, b] = ONBOARDING_TOKENS.mealCucumber;
  return (
    <View style={{ width: size * 1.4, height: size, flexDirection: 'row', alignItems: 'center' }}>
      <View
        style={{
          width: size * 0.55,
          height: size * 0.55,
          borderRadius: 99,
          backgroundColor: a,
          borderWidth: 1,
          borderColor: ONBOARDING_TOKENS.mealAvocadoEdge,
        }}
      />
      <View
        style={{
          width: size * 0.62,
          height: size * 0.62,
          borderRadius: 99,
          backgroundColor: b,
          borderWidth: 1,
          borderColor: a,
          marginLeft: -size * 0.12,
        }}
      />
    </View>
  );
}

function LemonWedge({ size }) {
  return (
    <View
      style={{
        width: size,
        height: size,
        borderTopLeftRadius: size,
        borderTopRightRadius: 4,
        borderBottomRightRadius: size,
        backgroundColor: ONBOARDING_TOKENS.mealLemon,
        borderWidth: 1,
        borderColor: ONBOARDING_TOKENS.mealLemonEdge,
        transform: [{ rotate: '35deg' }],
      }}
    />
  );
}

const styles = StyleSheet.create({
  wrap: {
    alignSelf: 'center',
    alignItems: 'center',
    justifyContent: 'center',
  },
  plate: {
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: ONBOARDING_TOKENS.cream,
    borderWidth: 1.5,
    borderColor: 'rgba(255,255,255,0.98)',
    shadowColor: ONBOARDING_TOKENS.shadow,
    shadowOpacity: 0.2,
    shadowRadius: 22,
    shadowOffset: { width: 0, height: 12 },
    elevation: 4,
  },
  rim: {
    position: 'absolute',
    borderWidth: 1,
    borderColor: ONBOARDING_TOKENS.plateRim,
    backgroundColor: ONBOARDING_TOKENS.plateRimFill,
  },
  well: {
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: ONBOARDING_TOKENS.plateWell,
    overflow: 'hidden',
  },
  piece: {
    position: 'absolute',
    alignItems: 'center',
    justifyContent: 'center',
  },
  leafFan: {
    borderRadius: 999,
  },
});
