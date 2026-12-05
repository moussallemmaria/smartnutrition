import { Stack, router, usePathname } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { useEffect } from 'react';
import { AppState, View } from 'react-native';
import { BottomNav, BottomNavContext } from '../components/BottomNav';
import { getPlanningReviewStatus } from '../api/adaptivePlan';
import { activeTabFor } from '../lib/bottomNav';
import { isMainAppLocked, isOpenWhileLocked } from '../lib/mainAppLock';
import { refreshActivityTrackingForSession } from '../lib/activityTrackingBootstrap';
import { refreshWaterReminderScheduleForSession } from '../lib/waterReminderBootstrap';
import { loadSession } from '../session';
import { colors } from '../theme';

export default function RootLayout() {
  const pathname = usePathname();
  const showBottomNav = activeTabFor(pathname) !== null;

  // FR-054. Every main screen sends the user to the planning review while the
  // planning period has ended; profile, settings and the assessment stay open.
  useEffect(() => {
    if (isOpenWhileLocked(pathname)) return undefined;
    let active = true;
    (async () => {
      const session = await loadSession();
      if (!active || !session?.accessToken) return;
      if (await isMainAppLocked(session.accessToken, getPlanningReviewStatus)) {
        if (active) router.replace('/planning-review');
      }
    })();
    return () => {
      active = false;
    };
  }, [pathname]);

  // FR-046 / FR-047. Refresh water reminder schedules and connected activity step sync on resume.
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
      try {
        await refreshActivityTrackingForSession(session);
      } catch {
        // Activity sync failures must not block navigation or invent data.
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
