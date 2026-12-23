import { KeyboardAvoidingView, Platform, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { useOuterScrollView } from '../lib/screenShellLayout';
import { colors, font, ui } from '../theme';
import { useBottomNavVisible } from './BottomNav';
import { CalmContext } from './calm';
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
  // 2026-12-23: every signed-in page uses the calm look (Maria: "over all the application").
  // 'classic' (pastel backdrop + brand) is kept only for a page that asks for it.
  variant = 'modern',
  // Modern only: a short title shown in the top bar, between back and the right button.
  topTitle,
  children,
}) {
  // The bottom tab bar pads for the home indicator itself.
  const bottomNavVisible = useBottomNavVisible();
  const scrollOuter = useOuterScrollView(disableContentScroll);
  // 'modern' = calm tiles: plain light page, no pastel backdrop; the top bar only when needed.
  const modern = variant === 'modern';
  const showTop = !modern || Boolean(onBack || right);
  const body = (
    <View style={[styles.inner, !scrollOuter && styles.innerFill]}>
      {showTop ? (
      <View style={styles.top}>
        {onBack ? (
          <Pressable
            onPress={onBack}
            accessibilityRole="button"
            accessibilityLabel="Back"
            hitSlop={8}
            style={({ pressed }) => [styles.iconButton, modern && styles.iconButtonModern, pressed && { opacity: 0.7 }]}
          >
            <Text style={[styles.iconButtonText, modern && styles.iconButtonTextModern]}>←</Text>
          </Pressable>
        ) : modern && topTitle ? null : (
          <View style={styles.iconSpacer} />
        )}
        {modern ? (
          topTitle ? <View style={styles.topTitle}>{topTitle}</View> : <View />
        ) : (
          <Brand />
        )}
        {right ?? <View style={styles.iconSpacer} />}
      </View>
      ) : null}

      {title ? (
        <Text style={[styles.title, modern && styles.titleModern]} accessibilityRole="header">
          {title}
        </Text>
      ) : null}
      {subtitle ? <Text style={[styles.subtitle, modern && styles.subtitleModern]}>{subtitle}</Text> : null}

      {children}
    </View>
  );

  return (
    <CalmContext.Provider value={modern}>
    <View style={[styles.root, modern && styles.rootModern]}>
      {modern ? null : <PastelBackdrop />}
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
    </CalmContext.Provider>
  );
}

const styles = StyleSheet.create({
  root: {
    flex: 1,
    backgroundColor: colors.background,
  },
  rootModern: {
    backgroundColor: ui.page,
  },
  topTitle: {
    flex: 1,
    paddingHorizontal: 10,
  },
  iconButtonModern: {
    borderRadius: 999,
    borderColor: ui.line,
    backgroundColor: ui.card,
  },
  iconButtonTextModern: {
    color: ui.ink,
  },
  titleModern: {
    fontFamily: font.heavy,
    fontWeight: undefined,
    fontSize: 28,
    color: ui.ink,
    letterSpacing: -0.6,
  },
  subtitleModern: {
    fontFamily: font.regular,
    color: ui.muted,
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
