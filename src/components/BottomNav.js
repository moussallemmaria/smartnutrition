import { router, usePathname } from 'expo-router';
import { createContext, useContext } from 'react';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { colors, radius } from '../theme';
import { ASSISTANT_SHORTCUT, activeTabFor, BOTTOM_NAV_TABS, showAssistantShortcut } from '../lib/bottomNav';

// Lets ScreenShell skip its own bottom safe-area padding while the bar handles it.
export const BottomNavContext = createContext(false);
export const useBottomNavVisible = () => useContext(BottomNavContext);

export function BottomNav() {
  const pathname = usePathname();
  const insets = useSafeAreaInsets();
  const active = activeTabFor(pathname);
  if (!active) return null;

  return (
    <View
      accessibilityRole="tablist"
      style={[styles.bar, { paddingBottom: Math.max(insets.bottom, 8) }]}
    >
      {showAssistantShortcut(pathname) ? (
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={ASSISTANT_SHORTCUT.accessibilityLabel}
          onPress={() => router.push(ASSISTANT_SHORTCUT.href)}
          hitSlop={6}
          style={({ pressed }) => [styles.assistant, pressed && { opacity: 0.8 }]}
        >
          <Text style={styles.assistantText}>
            {ASSISTANT_SHORTCUT.icon} {ASSISTANT_SHORTCUT.label}
          </Text>
        </Pressable>
      ) : null}
      <View style={styles.inner}>
        {BOTTOM_NAV_TABS.map((tab) => {
          const selected = tab.key === active.key;
          return (
            <Pressable
              key={tab.key}
              accessibilityRole="tab"
              accessibilityLabel={tab.label}
              accessibilityState={{ selected }}
              onPress={() => {
                if (!selected) router.navigate(tab.href);
              }}
              style={({ pressed }) => [styles.tab, pressed && { opacity: 0.7 }]}
            >
              <View style={[styles.iconWrap, selected && { backgroundColor: tab.tint }]}>
                <Text style={styles.icon}>{tab.icon}</Text>
              </View>
              <Text
                style={[styles.label, selected && styles.labelSelected]}
                numberOfLines={2}
              >
                {tab.label}
              </Text>
            </Pressable>
          );
        })}
      </View>
    </View>
  );
}

const styles = StyleSheet.create({
  bar: {
    backgroundColor: 'rgba(255,254,252,0.97)',
    borderTopWidth: 1,
    borderTopColor: colors.border,
    paddingTop: 8,
    paddingHorizontal: 8,
  },
  // FR-058. Floats just above the bar, on the right, like a small pastel chip.
  assistant: {
    position: 'absolute',
    top: -44,
    right: 14,
    backgroundColor: colors.lavender,
    borderColor: colors.border,
    borderWidth: 1,
    borderRadius: radius.pill,
    paddingHorizontal: 14,
    paddingVertical: 8,
    shadowColor: '#000',
    shadowOpacity: 0.08,
    shadowRadius: 6,
    shadowOffset: { width: 0, height: 2 },
    elevation: 3,
  },
  assistantText: {
    color: colors.text,
    fontSize: 13,
    fontWeight: '700',
  },
  inner: {
    flexDirection: 'row',
    width: '100%',
    maxWidth: 520,
    alignSelf: 'center',
  },
  tab: {
    flex: 1,
    alignItems: 'center',
    gap: 3,
    minHeight: 48,
  },
  iconWrap: {
    width: 44,
    height: 30,
    borderRadius: radius.pill,
    alignItems: 'center',
    justifyContent: 'center',
  },
  icon: {
    fontSize: 17,
  },
  label: {
    fontSize: 11,
    lineHeight: 13,
    fontWeight: '600',
    color: colors.muted,
    textAlign: 'center',
  },
  labelSelected: {
    color: colors.text,
    fontWeight: '700',
  },
});
