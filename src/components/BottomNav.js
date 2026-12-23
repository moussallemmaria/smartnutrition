import Ionicons from '@expo/vector-icons/Ionicons';
import { router, usePathname } from 'expo-router';
import { createContext, useContext, useSyncExternalStore } from 'react';
import { Pressable, Text, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { calmColors as colors, calmRadius as radius, ui } from '../theme';
import { calmSheet } from './calm';
import {
  ASSISTANT_SHORTCUT,
  activeTabFor,
  getAccountKind,
  navTabsFor,
  showAssistantShortcut,
  subscribeAccountKind,
} from '../lib/bottomNav';

// Lets ScreenShell skip its own bottom safe-area padding while the bar handles it.
export const BottomNavContext = createContext(false);
export const useBottomNavVisible = () => useContext(BottomNavContext);

export function BottomNav() {
  const pathname = usePathname();
  const insets = useSafeAreaInsets();
  // Regular User or dietitian tabs; re-renders when Home finds out which account this is.
  const kind = useSyncExternalStore(subscribeAccountKind, getAccountKind, getAccountKind);
  const active = activeTabFor(pathname, kind);
  if (!active) return null;

  return (
    <View
      accessibilityRole="tablist"
      style={[styles.bar, { paddingBottom: Math.max(insets.bottom, 8) }]}
    >
      {showAssistantShortcut(pathname, kind) ? (
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={ASSISTANT_SHORTCUT.accessibilityLabel}
          onPress={() => router.push(ASSISTANT_SHORTCUT.href)}
          hitSlop={6}
          style={({ pressed }) => [styles.assistant, pressed && { opacity: 0.8 }]}
        >
          <Ionicons name={ASSISTANT_SHORTCUT.iconName} size={22} color={ui.card} />
        </Pressable>
      ) : null}
      <View style={styles.inner}>
        {navTabsFor(kind).map((tab) => {
          const selected = tab.key === active.key;
          return (
            <Pressable
              key={tab.key}
              accessibilityRole="tab"
              accessibilityLabel={tab.accessibilityLabel ?? tab.label}
              accessibilityState={{ selected }}
              onPress={() => {
                if (!selected) router.navigate(tab.href);
              }}
              style={({ pressed }) => [styles.tab, pressed && { opacity: 0.7 }]}
            >
              <View style={[styles.iconWrap, selected && styles.iconWrapSelected]}>
                <Ionicons
                  name={selected ? tab.iconNameActive : tab.iconName}
                  size={21}
                  color={selected ? ui.sageInk : ui.muted}
                />
              </View>
              <Text
                style={[styles.label, selected && styles.labelSelected]}
                numberOfLines={1}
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

// Only shown inside the app, so it uses the calm tiles look.
const styles = calmSheet({
  bar: {
    backgroundColor: ui.card,
    borderTopWidth: 1,
    borderTopColor: colors.border,
    paddingTop: 8,
    paddingHorizontal: 8,
  },
  // FR-058. A small round button just above the bar, on the right, so it covers little content.
  assistant: {
    position: 'absolute',
    top: -58,
    right: 16,
    width: 48,
    height: 48,
    borderRadius: 24,
    backgroundColor: ui.ink,
    alignItems: 'center',
    justifyContent: 'center',
    shadowColor: '#000',
    shadowOpacity: 0.15,
    shadowRadius: 8,
    shadowOffset: { width: 0, height: 3 },
    elevation: 4,
  },
  assistantText: {
    color: ui.lavenderInk,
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
  iconWrapSelected: {
    backgroundColor: ui.sage,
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
