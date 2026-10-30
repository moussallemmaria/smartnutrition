import { KeyboardAvoidingView, Platform, Pressable, StyleSheet, Text, View } from 'react-native';
import Animated, { SlideInLeft, SlideInRight } from 'react-native-reanimated';
import { SafeAreaView } from 'react-native-safe-area-context';
import { colors, radius } from '../theme';
import { PastelBackdrop } from './ui';

// One question per screen. The page does not scroll; each step is sized to fit.
export function StepShell({
  step,
  total,
  direction,
  icon,
  tint,
  title,
  description,
  onClose,
  topAction,
  footer,
  children,
}) {
  const Entering = (direction < 0 ? SlideInLeft : SlideInRight).duration(260);

  return (
    <View style={styles.root}>
      <PastelBackdrop />
      <SafeAreaView style={styles.safe} edges={['top', 'bottom']}>
        <KeyboardAvoidingView style={styles.safe} behavior={Platform.OS === 'ios' ? 'padding' : undefined}>
          <View style={styles.inner}>
            <View style={styles.top}>
              <Pressable
                onPress={onClose}
                accessibilityRole="button"
                accessibilityLabel="Close"
                hitSlop={8}
                style={({ pressed }) => [styles.iconButton, pressed && { opacity: 0.7 }]}
              >
                <Text style={styles.iconButtonText}>✕</Text>
              </Pressable>
              <Text style={styles.counter} accessibilityLabel={`Step ${step + 1} of ${total}`}>
                {step + 1} / {total}
              </Text>
              {topAction ?? <View style={styles.iconSpacer} />}
            </View>

            <View style={styles.progress} accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
              {Array.from({ length: total }, (_, index) => (
                <View key={index} style={[styles.segment, index <= step && styles.segmentDone]} />
              ))}
            </View>

            <Animated.View key={step} entering={Entering} style={styles.card}>
              <View style={[styles.tile, { backgroundColor: tint }]}>
                <Text style={styles.tileEmoji}>{icon}</Text>
              </View>
              <Text style={styles.title} accessibilityRole="header">
                {title}
              </Text>
              {description ? <Text style={styles.description}>{description}</Text> : null}
              <View style={styles.body}>{children}</View>
            </Animated.View>

            <View style={styles.footer}>{footer}</View>
          </View>
        </KeyboardAvoidingView>
      </SafeAreaView>
    </View>
  );
}

const styles = StyleSheet.create({
  root: {
    flex: 1,
    backgroundColor: colors.background,
  },
  safe: {
    flex: 1,
  },
  inner: {
    flex: 1,
    width: '100%',
    maxWidth: 520,
    alignSelf: 'center',
    paddingHorizontal: 16,
    paddingTop: 8,
    paddingBottom: 8,
  },
  top: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
  },
  iconButton: {
    width: 42,
    height: 42,
    borderRadius: 14,
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.white,
    alignItems: 'center',
    justifyContent: 'center',
  },
  iconButtonText: {
    fontSize: 16,
    color: colors.text,
  },
  iconSpacer: {
    width: 42,
  },
  counter: {
    fontSize: 13,
    fontWeight: '700',
    color: colors.muted,
  },
  progress: {
    flexDirection: 'row',
    gap: 4,
    marginTop: 14,
    marginBottom: 14,
  },
  segment: {
    flex: 1,
    height: 6,
    borderRadius: 3,
    backgroundColor: 'rgba(37,37,37,0.08)',
  },
  segmentDone: {
    backgroundColor: colors.focus,
  },
  card: {
    flex: 1,
    backgroundColor: 'rgba(255,255,255,0.92)',
    borderRadius: radius.card,
    borderWidth: 1,
    borderColor: colors.border,
    padding: 20,
    overflow: 'hidden',
  },
  tile: {
    width: 52,
    height: 52,
    borderRadius: 16,
    alignItems: 'center',
    justifyContent: 'center',
    marginBottom: 14,
  },
  tileEmoji: {
    fontSize: 24,
  },
  title: {
    fontSize: 24,
    fontWeight: '800',
    color: colors.text,
    letterSpacing: -0.5,
  },
  description: {
    fontSize: 14,
    lineHeight: 20,
    color: colors.muted,
    marginTop: 6,
  },
  body: {
    flex: 1,
    marginTop: 18,
  },
  footer: {
    paddingTop: 12,
  },
});
