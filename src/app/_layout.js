import { Stack, usePathname } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { View } from 'react-native';
import { BottomNav, BottomNavContext } from '../components/BottomNav';
import { activeTabFor } from '../lib/bottomNav';
import { colors } from '../theme';

export default function RootLayout() {
  const showBottomNav = activeTabFor(usePathname()) !== null;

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
