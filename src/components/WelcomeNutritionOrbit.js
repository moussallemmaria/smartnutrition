import { useEffect, useState } from 'react';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import Animated, {
  Easing,
  interpolate,
  useAnimatedStyle,
  useSharedValue,
  withDelay,
  withRepeat,
  withSequence,
  withSpring,
  withTiming,
} from 'react-native-reanimated';
import { WELCOME_ORBIT_MOMENTS, WELCOME_TOKENS } from '../lib/welcomeUi';

const AnimatedPressable = Animated.createAnimatedComponent(Pressable);

/**
 * Signature SmartNutrition Welcome hero:
 * living multi-layer glass day-plate + orbiting meal-plan moments.
 * Tap chips or the plate to light your day — interactive glass, no photography.
 */
export function WelcomeNutritionOrbit({ compact = false, onActivationChange }) {
  const [active, setActive] = useState(() => new Set());
  const spin = useSharedValue(0);
  const breath = useSharedValue(0);
  const press = useSharedValue(0);
  const shine = useSharedValue(0);

  useEffect(() => {
    spin.value = withRepeat(withTiming(1, { duration: 24000, easing: Easing.linear }), -1, false);
    breath.value = withRepeat(
      withSequence(
        withTiming(1, { duration: 2800, easing: Easing.inOut(Easing.sin) }),
        withTiming(0, { duration: 2800, easing: Easing.inOut(Easing.sin) }),
      ),
      -1,
      false,
    );
    shine.value = withDelay(
      400,
      withRepeat(
        withSequence(
          withTiming(1, { duration: 2400, easing: Easing.inOut(Easing.quad) }),
          withTiming(0, { duration: 2400, easing: Easing.inOut(Easing.quad) }),
        ),
        -1,
        false,
      ),
    );
  }, [breath, shine, spin]);

  useEffect(() => {
    onActivationChange?.(active.size, WELCOME_ORBIT_MOMENTS.length);
  }, [active, onActivationChange]);

  const plateStyle = useAnimatedStyle(() => ({
    transform: [
      {
        scale: interpolate(breath.value, [0, 1], [1, 1.035]) * interpolate(press.value, [0, 1], [1, 0.96]),
      },
    ],
  }));

  const shineStyle = useAnimatedStyle(() => ({
    opacity: interpolate(shine.value, [0, 1], [0.12, 0.5]),
    transform: [{ translateX: interpolate(shine.value, [0, 1], [-36, 36]) }],
  }));

  const toggle = (id) => {
    setActive((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  };

  const size = compact ? 200 : 236;
  const orbitSize = size + 72;

  return (
    <View
      style={[styles.wrap, { width: orbitSize, height: orbitSize }]}
      accessibilityLabel="Interactive meal plan glass orbit"
    >
      {WELCOME_ORBIT_MOMENTS.map((moment, index) => (
        <OrbitChip
          key={moment.id}
          label={moment.label}
          lit={active.has(moment.id)}
          compact={compact}
          index={index}
          total={WELCOME_ORBIT_MOMENTS.length}
          orbitSize={orbitSize}
          spin={spin}
          onPress={() => toggle(moment.id)}
        />
      ))}

      <AnimatedPressable
        onPressIn={() => {
          press.value = withSpring(1, { damping: 14, stiffness: 220 });
        }}
        onPressOut={() => {
          press.value = withSpring(0, { damping: 12, stiffness: 180 });
        }}
        onPress={() => {
          const next = WELCOME_ORBIT_MOMENTS.find((m) => !active.has(m.id));
          if (next) toggle(next.id);
          else setActive(new Set());
        }}
        accessibilityRole="button"
        accessibilityLabel="Glass day plate. Tap to explore meal moments."
        style={[styles.plateHit, { width: size, height: size }]}
      >
        <Animated.View
          style={[styles.plateOuter, { width: size, height: size, borderRadius: size / 2 }, plateStyle]}
        >
          <View style={[styles.plateMid, { width: size * 0.78, height: size * 0.78, borderRadius: size * 0.39 }]} />
          <View style={[styles.plateInner, { width: size * 0.56, height: size * 0.56, borderRadius: size * 0.28 }]} />
          <Animated.View style={[styles.specular, shineStyle]} />
          <View style={styles.plateCopy}>
            <Text style={[styles.plateEyebrow, compact && styles.plateEyebrowCompact]}>Today's plan</Text>
            <Text style={[styles.plateTitle, compact && styles.plateTitleCompact]}>
              {active.size === 0
                ? 'Tap to begin'
                : active.size === WELCOME_ORBIT_MOMENTS.length
                  ? 'Day complete'
                  : `${active.size} of ${WELCOME_ORBIT_MOMENTS.length} lit`}
            </Text>
            <Text style={styles.plateHint}>Breakfast · Lunch · Dinner · Snack</Text>
          </View>
        </Animated.View>
      </AnimatedPressable>
    </View>
  );
}

function OrbitChip({ label, lit, onPress, index, total, orbitSize, spin, compact }) {
  const bounce = useSharedValue(1);

  const anim = useAnimatedStyle(() => {
    const base = (index / total) * Math.PI * 2 - Math.PI / 2;
    const angle = base + spin.value * Math.PI * 2;
    const radius = orbitSize / 2 - (compact ? 28 : 32);
    const x = Math.cos(angle) * radius;
    const y = Math.sin(angle) * radius;
    const chipW = compact ? 68 : 76;
    const chipH = compact ? 36 : 40;
    return {
      transform: [{ scale: bounce.value }],
      left: orbitSize / 2 + x - chipW / 2,
      top: orbitSize / 2 + y - chipH / 2,
    };
  });

  return (
    <AnimatedPressable
      onPress={() => {
        bounce.value = withSequence(withSpring(1.14), withSpring(1));
        onPress();
      }}
      accessibilityRole="button"
      accessibilityState={{ selected: lit }}
      accessibilityLabel={`${label}${lit ? ', selected' : ''}`}
      style={[styles.chip, compact && styles.chipCompact, lit && styles.chipLit, anim]}
    >
      <Text style={styles.chipText}>{label}</Text>
    </AnimatedPressable>
  );
}

const styles = StyleSheet.create({
  wrap: {
    alignSelf: 'center',
    alignItems: 'center',
    justifyContent: 'center',
  },
  chip: {
    position: 'absolute',
    zIndex: 4,
    minWidth: 76,
    height: 40,
    borderRadius: 20,
    paddingHorizontal: 12,
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: 'rgba(255,254,252,0.62)',
    borderWidth: 1.5,
    borderColor: 'rgba(255,255,255,0.95)',
    shadowColor: '#C9B57A',
    shadowOpacity: 0.2,
    shadowRadius: 12,
    shadowOffset: { width: 0, height: 6 },
    elevation: 4,
  },
  chipCompact: {
    minWidth: 68,
    height: 36,
    borderRadius: 18,
    paddingHorizontal: 10,
  },
  chipLit: {
    backgroundColor: 'rgba(255,244,199,0.95)',
    borderColor: '#FFF4C7',
  },
  chipText: {
    fontSize: 12,
    fontWeight: '700',
    color: WELCOME_TOKENS.charcoal,
  },
  plateHit: {
    alignItems: 'center',
    justifyContent: 'center',
    zIndex: 2,
  },
  plateOuter: {
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: 'rgba(255,254,252,0.4)',
    borderWidth: 1.5,
    borderColor: 'rgba(255,255,255,0.98)',
    overflow: 'hidden',
    shadowColor: '#B89F5A',
    shadowOpacity: 0.3,
    shadowRadius: 32,
    shadowOffset: { width: 0, height: 18 },
    elevation: 8,
  },
  plateMid: {
    position: 'absolute',
    backgroundColor: 'rgba(255,254,252,0.58)',
    borderWidth: 1,
    borderColor: 'rgba(255,255,255,0.8)',
  },
  plateInner: {
    position: 'absolute',
    backgroundColor: 'rgba(255,244,199,0.58)',
    borderWidth: 1,
    borderColor: 'rgba(255,255,255,0.7)',
  },
  specular: {
    position: 'absolute',
    top: '10%',
    width: 64,
    height: '68%',
    borderRadius: 40,
    backgroundColor: 'rgba(255,255,255,0.55)',
  },
  plateCopy: {
    alignItems: 'center',
    paddingHorizontal: 14,
    zIndex: 2,
  },
  plateEyebrow: {
    fontSize: 11,
    fontWeight: '700',
    letterSpacing: 1.2,
    textTransform: 'uppercase',
    color: WELCOME_TOKENS.muted,
  },
  plateEyebrowCompact: {
    fontSize: 10,
  },
  plateTitle: {
    marginTop: 6,
    fontSize: 21,
    fontWeight: '800',
    color: WELCOME_TOKENS.charcoal,
    letterSpacing: -0.5,
    textAlign: 'center',
  },
  plateTitleCompact: {
    fontSize: 17,
  },
  plateHint: {
    marginTop: 6,
    fontSize: 11,
    fontWeight: '600',
    color: WELCOME_TOKENS.muted,
    textAlign: 'center',
  },
});
