import {
  Poppins_400Regular,
  Poppins_500Medium,
  Poppins_600SemiBold,
  Poppins_700Bold,
  Poppins_800ExtraBold,
  useFonts,
} from '@expo-google-fonts/poppins';
import * as Notifications from 'expo-notifications';
import { Stack, router, usePathname } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { useEffect, useRef } from 'react';
import { AppState, Platform, View } from 'react-native';
import { BottomNav, BottomNavContext } from '../components/BottomNav';
import { activeTabFor } from '../lib/bottomNav';
import { SUSPENDED_ROUTE, onAccountSuspended, shouldOpenSuspendedScreen } from '../lib/accountSuspension';
import { refreshActivityTrackingForSession } from '../lib/activityTrackingBootstrap';
import {
  cancelAppointmentReminders,
  syncAppointmentRemindersForSession,
} from '../lib/appointmentReminderScheduler';
import { appointmentRouteFromNotificationResponse } from '../lib/appointmentReminders';
import { refreshWaterReminderScheduleForSession } from '../lib/waterReminderBootstrap';
import { cancelPlanNotifications, syncPlanNotificationsForSession } from '../lib/planNotificationScheduler';
import { routeFromNotificationResponse as planNotificationRoute } from '../lib/planNotifications';
import { loadSession } from '../session';
import { colors } from '../theme';

// expo-notifications has no last-response API on web and throws there, so the web
// build uses a stand-in that never reports a tap. Chosen once per platform, so the
// hook order stays the same on every render.
const useLastNotificationResponse =
  Platform.OS === 'web' ? () => null : Notifications.useLastNotificationResponse;

export default function RootLayout() {
  // Modern UI typography, loaded once for every screen (see theme.js font).
  const [fontsLoaded, fontError] = useFonts({
    Poppins_400Regular,
    Poppins_500Medium,
    Poppins_600SemiBold,
    Poppins_700Bold,
    Poppins_800ExtraBold,
  });
  const pathname = usePathname();
  const showBottomNav = activeTabFor(pathname) !== null;

  // FR-054 (changed 2026-12-08 at the user's request): an ended planning period no longer
  // redirects the app. Home shows a renew-plan reminder instead; Plan still opens the review.

  // FR-077 Part 6C2A: when the server refuses a request because the account is suspended, open the
  // suspended-account screen (once). That screen asks the server for the account's own status itself.
  const pathnameRef = useRef(pathname);
  pathnameRef.current = pathname;
  useEffect(
    () =>
      onAccountSuspended(() => {
        if (shouldOpenSuspendedScreen(pathnameRef.current)) router.replace(SUSPENDED_ROUTE);
      }),
    [],
  );

  // FR-066: the account whose appointment reminders this device last synced (null = none).
  const reminderUserRef = useRef(undefined);

  // FR-046 / FR-047 / FR-066. Refresh water reminder schedules, connected activity step sync,
  // and appointment reminders on launch and on resume.
  useEffect(() => {
    let active = true;
    const sync = async ({ resumed = false } = {}) => {
      const session = await loadSession();
      if (!active) return;
      if (!session) {
        // Signed out or session ended: appointment reminders must not stay on this device.
        reminderUserRef.current = null;
        await cancelAppointmentReminders().catch(() => 0);
        await cancelPlanNotifications().catch(() => 0);
        return;
      }
      // Launch is covered by the account effect below; on resume refresh from the server.
      if (resumed) {
        reminderUserRef.current = session.user?.id ?? session.user?.userId ?? null;
        syncAppointmentRemindersForSession(session);
      }
      try {
        await refreshWaterReminderScheduleForSession(session);
      } catch {
        // Scheduling failures must not block navigation.
      }
      try {
        // FR-079. Meal and drink reminders, and the weekly progress notice.
        await syncPlanNotificationsForSession(session);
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
      if (state === 'active') sync({ resumed: true });
    });
    return () => {
      active = false;
      sub.remove();
    };
  }, []);

  // FR-066. Sign-in, sign-out, or account switch inside the app: resync (or clear) appointment
  // reminders when the signed-in account differs from the one last synced.
  useEffect(() => {
    let active = true;
    (async () => {
      const session = await loadSession();
      if (!active) return;
      const userId = session ? session.user?.id ?? session.user?.userId ?? null : null;
      if (userId === reminderUserRef.current) return;
      reminderUserRef.current = userId;
      if (session) {
        syncAppointmentRemindersForSession(session);
      } else {
        await cancelAppointmentReminders().catch(() => 0);
      }
      // FR-079. The same account change resyncs (or clears) meal and drink reminders.
      if (session) syncPlanNotificationsForSession(session).catch(() => null);
      else await cancelPlanNotifications().catch(() => 0);
    })();
    return () => {
      active = false;
    };
  }, [pathname]);

  // FR-066. Tapping an appointment reminder opens that appointment (also from a cold start).
  // Other notifications, and missing or malformed appointment ids, are ignored.
  const lastResponse = useLastNotificationResponse();
  const handledResponseRef = useRef(null);
  const navigatorReady = fontsLoaded || Boolean(fontError);
  useEffect(() => {
    if (!navigatorReady || !lastResponse) return;
    const key = `${lastResponse.notification?.request?.identifier}|${lastResponse.notification?.date}`;
    if (handledResponseRef.current === key) return;
    handledResponseRef.current = key;
    // FR-079: meal, drink and new-plan notices open the plan; progress notices open the weekly report.
    const route = appointmentRouteFromNotificationResponse(lastResponse) || planNotificationRoute(lastResponse);
    if (route) router.push(route);
  }, [lastResponse, navigatorReady]);

  // Wait for the fonts (or a font error) so text never renders in the wrong face first.
  if (!fontsLoaded && !fontError) return null;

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
