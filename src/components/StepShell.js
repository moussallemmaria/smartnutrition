import {
  Keyboard,
  KeyboardAvoidingView,
  Platform,
  Pressable,
  ScrollView,
  Text,
  View,
} from 'react-native';
import Animated, { SlideInLeft, SlideInRight } from 'react-native-reanimated';
import { SafeAreaView } from 'react-native-safe-area-context';
import { calmColors as colors, calmRadius as radius } from '../theme';
import { CalmContext, calmSheet } from './calm';

// Calm tiles look (only used inside the app, by Edit profile).
// One question per screen. The body scrolls when the keyboard is open so fields
// and the footer stay reachable; footer stays outside the scroll area.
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
  showProgress = true,
  children,
}) {
  const Entering = (direction < 0 ? SlideInLeft : SlideInRight).duration(260);

  return (
    <CalmContext.Provider value>
    <View style={styles.root}>
      <SafeAreaView style={styles.safe} edges={['top', 'bottom']}>
        <KeyboardAvoidingView
          style={styles.safe}
          behavior={Platform.OS === 'ios' ? 'padding' : undefined}
          keyboardVerticalOffset={Platform.OS === 'ios' ? 8 : 0}
        >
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
              {showProgress ? (
                <Text style={styles.counter} accessibilityLabel={`Step ${step + 1} of ${total}`}>
                  {step + 1} / {total}
                </Text>
              ) : null}
              {topAction ?? <View style={styles.iconSpacer} />}
            </View>

            {showProgress ? (
            <View style={styles.progress} accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
              {Array.from({ length: total }, (_, index) => (
                <View key={index} style={[styles.segment, index <= step && styles.segmentDone]} />
              ))}
            </View>
            ) : (
              <View style={styles.progressSpacer} />
            )}

            <Animated.View key={step} entering={Entering} style={styles.card}>
              <ScrollView
                style={styles.bodyScroll}
                contentContainerStyle={styles.bodyContent}
                keyboardShouldPersistTaps="handled"
                keyboardDismissMode={Platform.OS === 'ios' ? 'interactive' : 'on-drag'}
                showsVerticalScrollIndicator={false}
                onScrollBeginDrag={Keyboard.dismiss}
              >
                <Pressable onPress={Keyboard.dismiss} accessible={false}>
                  <View style={[styles.tile, { backgroundColor: tint }]}>
                    <Text style={styles.tileEmoji}>{icon}</Text>
                  </View>
                  <Text style={styles.title} accessibilityRole="header">
                    {title}
                  </Text>
                  {description ? <Text style={styles.description}>{description}</Text> : null}
                </Pressable>
                <View style={styles.body}>{children}</View>
              </ScrollView>
            </Animated.View>

            <View style={styles.footer}>{footer}</View>
          </View>
        </KeyboardAvoidingView>
      </SafeAreaView>
    </View>
    </CalmContext.Provider>
  );
}

const styles = calmSheet({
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
    borderRadius: 999,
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
    backgroundColor: colors.border,
  },
  progressSpacer: {
    height: 14,
  },
  segmentDone: {
    backgroundColor: colors.focus,
  },
  card: {
    flex: 1,
    backgroundColor: colors.white,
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
  bodyScroll: {
    flex: 1,
  },
  bodyContent: {
    flexGrow: 1,
    paddingBottom: 8,
  },
  body: {
    marginTop: 18,
    gap: 12,
  },
  footer: {
    paddingTop: 12,
  },
});
