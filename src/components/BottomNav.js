import { router, usePathname } from 'expo-router';
import { createContext, useContext } from 'react';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { colors, radius } from '../theme';
import { activeTabFor, BOTTOM_NAV_TABS } from '../lib/bottomNav';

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
