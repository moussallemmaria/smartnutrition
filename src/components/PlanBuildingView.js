import { useEffect, useRef, useState } from 'react';
import Ionicons from '@expo/vector-icons/Ionicons';
import { AccessibilityInfo, Animated, Easing, Platform, StyleSheet, Text, View } from 'react-native';
import { font, ui, uiRadius } from '../theme';

// Friendly hints that rotate while the plan is built. They describe what the planner works on;
// none is shown as "done", because the server only reports the finished plan.
const STEPS = [
  { icon: 'analytics-outline', text: 'Understanding your nutrition targets' },
  { icon: 'heart-outline', text: 'Matching meals to your preferences' },
  { icon: 'restaurant-outline', text: 'Preparing your meal plan' },
];

const SPOKEN = 'Building your plan. This can take a little while. Please keep the app open.';

/**
 * FR-051–055 "Building your plan" screen. Purely visual: it never calls the API, shows no
 * percentage and no completed stages. The screen keeps its own request, error and navigation flow.
 */
export function PlanBuildingView() {
  const pulse = useRef(new Animated.Value(0)).current;
  const sweep = useRef(new Animated.Value(0)).current;
  const [step, setStep] = useState(0);

  useEffect(() => {
    // NFR-010: said once. The rotating hints are not read out, or a screen reader would talk every few seconds.
    if (Platform.OS === 'ios') AccessibilityInfo.announceForAccessibility(SPOKEN);
  }, []);

  useEffect(() => {
    const pulseLoop = Animated.loop(
      Animated.sequence([
        Animated.timing(pulse, { toValue: 1, duration: 1100, easing: Easing.inOut(Easing.quad), useNativeDriver: true }),
        Animated.timing(pulse, { toValue: 0, duration: 1100, easing: Easing.inOut(Easing.quad), useNativeDriver: true }),
      ]),
    );
    const sweepLoop = Animated.loop(
      Animated.timing(sweep, { toValue: 1, duration: 1600, easing: Easing.inOut(Easing.cubic), useNativeDriver: true }),
    );
    pulseLoop.start();
    sweepLoop.start();
    const timer = setInterval(() => setStep((current) => (current + 1) % STEPS.length), 2600);
    return () => {
      pulseLoop.stop();
      sweepLoop.stop();
      clearInterval(timer);
    };
  }, [pulse, sweep]);

  const ringScale = pulse.interpolate({ inputRange: [0, 1], outputRange: [1, 1.12] });
  const ringOpacity = pulse.interpolate({ inputRange: [0, 1], outputRange: [0.55, 0.15] });
  const sweepX = sweep.interpolate({ inputRange: [0, 1], outputRange: [-90, 230] });

  return (
    <View style={styles.root} accessible accessibilityRole="progressbar" accessibilityLiveRegion="polite" accessibilityLabel={SPOKEN}>
      <View style={styles.card}>
        <View style={styles.markWrap}>
          <Animated.View style={[styles.ring, { opacity: ringOpacity, transform: [{ scale: ringScale }] }]} />
          <View style={styles.mark}>
            <Ionicons name="nutrition" size={38} color={ui.sageInk} />
          </View>
          <View style={[styles.badge, styles.badgeLeft]}>
            <Ionicons name="leaf" size={13} color={ui.sageInk} />
          </View>
          <View style={[styles.badge, styles.badgeRight]}>
            <Ionicons name="water" size={13} color={ui.sageInk} />
          </View>
        </View>

        <Text style={styles.title}>Building your plan…</Text>
        <Text style={styles.body}>Choosing meals that fit your targets, preferences and answers.</Text>

        {/* Indeterminate bar: it moves to show work is happening, not how much is done. */}
        <View style={styles.track}>
          <Animated.View style={[styles.sweep, { transform: [{ translateX: sweepX }] }]} />
        </View>

        <View style={styles.steps}>
          {STEPS.map((item, index) => {
            const active = index === step;
            return (
              <View key={item.text} style={[styles.step, active && styles.stepActive]}>
                <View style={[styles.stepIcon, active && styles.stepIconActive]}>
                  <Ionicons name={item.icon} size={15} color={active ? ui.card : ui.sageInk} />
                </View>
                <Text style={[styles.stepText, active && styles.stepTextActive]}>{item.text}</Text>
              </View>
            );
          })}
        </View>
      </View>
      <Text style={styles.foot}>This can take a little while. Please keep the app open.</Text>
    </View>
  );
}

const styles = StyleSheet.create({
  root: { flex: 1, justifyContent: 'center', gap: 14, paddingVertical: 12 },
  card: {
    alignItems: 'center',
    gap: 10,
    padding: 22,
    borderRadius: uiRadius.tile,
    backgroundColor: ui.sage,
  },
  markWrap: { width: 116, height: 116, alignItems: 'center', justifyContent: 'center', marginBottom: 4 },
  ring: { position: 'absolute', width: 116, height: 116, borderRadius: 58, backgroundColor: ui.card },
  mark: {
    width: 84,
    height: 84,
    borderRadius: 42,
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: ui.card,
  },
  badge: {
    position: 'absolute',
    width: 26,
    height: 26,
    borderRadius: 13,
    alignItems: 'center',
    justifyContent: 'center',
    backgroundColor: ui.card,
    borderWidth: 2,
    borderColor: ui.sage,
  },
  badgeLeft: { left: 6, bottom: 14 },
  badgeRight: { right: 6, top: 14 },
  title: { fontFamily: font.bold, fontSize: 21, color: ui.ink, letterSpacing: -0.3 },
  body: { fontFamily: font.regular, fontSize: 13, lineHeight: 19, color: ui.ink, opacity: 0.8, textAlign: 'center' },
  track: { alignSelf: 'stretch', height: 6, borderRadius: 3, backgroundColor: ui.card, overflow: 'hidden', marginVertical: 6 },
  sweep: { width: 90, height: 6, borderRadius: 3, backgroundColor: ui.sageInk },
  steps: { alignSelf: 'stretch', gap: 8 },
  step: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 10,
    paddingVertical: 9,
    paddingHorizontal: 12,
    borderRadius: 16,
    backgroundColor: 'rgba(255,255,255,0.55)',
  },
  stepActive: { backgroundColor: ui.card },
  stepIcon: { width: 28, height: 28, borderRadius: 14, alignItems: 'center', justifyContent: 'center', backgroundColor: ui.card },
  stepIconActive: { backgroundColor: ui.sageInk },
  stepText: { flex: 1, fontFamily: font.medium, fontSize: 13, color: ui.inkSoft },
  stepTextActive: { fontFamily: font.semibold, color: ui.ink },
  foot: { fontFamily: font.regular, fontSize: 12, color: ui.muted, textAlign: 'center' },
});
