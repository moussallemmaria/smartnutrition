import { Stack, usePathname } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { useEffect } from 'react';
import { AppState, View } from 'react-native';
import { BottomNav, BottomNavContext } from '../components/BottomNav';
import { activeTabFor } from '../lib/bottomNav';
import { refreshWaterReminderScheduleForSession } from '../lib/waterReminderBootstrap';
import { loadSession } from '../session';
import { colors } from '../theme';

export default function RootLayout() {
  const showBottomNav = activeTabFor(usePathname()) !== null;

  // FR-046. Keep local water reminder DATE triggers fresh beyond the settings screen.
  useEffect(() => {
    let active = true;
    const sync = async () => {
      const session = await loadSession();
      if (!active || !session) return;
      try {
        await refreshWaterReminderScheduleForSession(session);
      } catch {
        // Scheduling failures must not block navigation.
      }
    };
    sync();
    const sub = AppState.addEventListener('change', (state) => {
      if (state === 'active') sync();
    });
    return () => {
      active = false;
      sub.remove();
    };
  }, []);

  return (
    <BottomNavContext.Provider value={showBottomNav}>
      <StatusBar style="dark" />
      <View style={{ flex: 1, overflow: 'hidden', backgroundColor: colors.background }}>
        <Stack
          screenOptions={{
            headerShown: false,
            contentStyle: { backgroundColor: colors.background },
          }}
        />
        <BottomNav />
      </View>
    </BottomNavContext.Provider>
  );
}
