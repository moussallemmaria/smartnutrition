import { KeyboardAvoidingView, Platform, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { useOuterScrollView } from '../lib/screenShellLayout';
import { colors } from '../theme';
import { useBottomNavVisible } from './BottomNav';
import { Brand, PastelBackdrop } from './ui';

// Signed-in screens: the same backdrop and brand as AuthShell, with room for several cards.
// Set disableContentScroll when children host a VirtualizedList (e.g. chat FlatList).
export function ScreenShell({
  title,
  subtitle,
  onBack,
  right,
  footer,
  disableContentScroll = false,
  children,
}) {
  // The bottom tab bar pads for the home indicator itself.
  const bottomNavVisible = useBottomNavVisible();
  const scrollOuter = useOuterScrollView(disableContentScroll);
  const body = (
    <View style={[styles.inner, !scrollOuter && styles.innerFill]}>
      <View style={styles.top}>
        {onBack ? (
          <Pressable
            onPress={onBack}
            accessibilityRole="button"
            accessibilityLabel="Back"
            hitSlop={8}
            style={({ pressed }) => [styles.iconButton, pressed && { opacity: 0.7 }]}
          >
            <Text style={styles.iconButtonText}>←</Text>
          </Pressable>
        ) : (
          <View style={styles.iconSpacer} />
        )}
        <Brand />
        {right ?? <View style={styles.iconSpacer} />}
      </View>

      {title ? (
        <Text style={styles.title} accessibilityRole="header">
          {title}
        </Text>
      ) : null}
      {subtitle ? <Text style={styles.subtitle}>{subtitle}</Text> : null}

      {children}
    </View>
  );

  return (
    <View style={styles.root}>
      <PastelBackdrop />
      <SafeAreaView style={styles.safe} edges={bottomNavVisible ? ['top'] : ['top', 'bottom']}>
        <KeyboardAvoidingView style={styles.safe} behavior={Platform.OS === 'ios' ? 'padding' : undefined}>
          {scrollOuter ? (
            <ScrollView
              contentContainerStyle={[styles.content, bottomNavVisible && styles.contentAboveShortcut]}
              keyboardShouldPersistTaps="handled"
            >
              {body}
            </ScrollView>
          ) : (
            <View style={[styles.content, styles.contentFill, bottomNavVisible && styles.contentAboveShortcut]}>{body}</View>
          )}
          {footer ? <View style={styles.footer}>{footer}</View> : null}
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
  content: {
    flexGrow: 1,
    padding: 16,
    paddingBottom: 32,
  },
  // FR-058. Leaves room under the last item for the Ask AI shortcut above the tab bar.
  contentAboveShortcut: {
    paddingBottom: 64,
  },
  contentFill: {
    flex: 1,
    paddingBottom: 16,
  },
  inner: {
    width: '100%',
    maxWidth: 520,
    alignSelf: 'center',
    gap: 14,
  },
  innerFill: {
    flex: 1,
  },
  top: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    marginBottom: 6,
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
    fontSize: 18,
    color: colors.text,
  },
  iconSpacer: {
    width: 42,
  },
  title: {
    fontSize: 26,
    fontWeight: '800',
    color: colors.text,
    letterSpacing: -0.5,
  },
  subtitle: {
    fontSize: 14,
    color: colors.muted,
    marginTop: -8,
  },
  footer: {
    paddingHorizontal: 16,
    paddingTop: 10,
    paddingBottom: 6,
    backgroundColor: 'rgba(255,254,252,0.96)',
    borderTopWidth: 1,
    borderTopColor: colors.border,
  },
});
